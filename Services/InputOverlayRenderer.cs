using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingImaging = System.Drawing.Imaging;
using DrawingText = System.Drawing.Text;

namespace MiniRec.Services;

internal sealed class InputOverlayRenderer : IDisposable
{
    private const float LogicalCapsuleHeight = 46f;
    private const float LogicalCapHeight = 31f;
    private const float LogicalCapExtrusion = 2.5f;
    private const float LogicalCapsulePadX = 14f;
    private const float LogicalCapPadX = 10f;
    private const float LogicalPlusWidth = 15f;
    private const float LogicalStackGap = 10f;

    private readonly Drawing.Font _keyFont = new("Segoe UI", 16.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _plusFont = new("Segoe UI", 14f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _repeatFont = new("Segoe UI", 13f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _orbFont = new("Segoe UI", 11.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.StringFormat _centerFormat = new(Drawing.StringFormat.GenericTypographic)
    {
        Alignment = Drawing.StringAlignment.Center,
        LineAlignment = Drawing.StringAlignment.Center,
        FormatFlags = Drawing.StringFormatFlags.NoWrap
    };
    private readonly Drawing.Bitmap _haloSprite = CreateHaloSprite();
    private bool _disposed;

    private static Drawing.Bitmap CreateHaloSprite()
    {
        const int size = 96;
        var bmp = new Drawing.Bitmap(size, size, DrawingImaging.PixelFormat.Format32bppArgb);
        using var g = Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Drawing.Color.Transparent);

        using var path = new Drawing2D.GraphicsPath();
        path.AddEllipse(0, 0, size, size);
        using var pgb = new Drawing2D.PathGradientBrush(path)
        {
            CenterPoint = new Drawing.PointF(size / 2f, size / 2f),
            CenterColor = Drawing.Color.FromArgb(94, 250, 204, 21),
            SurroundColors = [Drawing.Color.FromArgb(0, 253, 224, 71)],
            InterpolationColors = new Drawing2D.ColorBlend
            {
                Positions = [0f, 0.48f, 1f],
                Colors =
                [
                    Drawing.Color.FromArgb(94, 250, 204, 21),
                    Drawing.Color.FromArgb(40, 253, 224, 71),
                    Drawing.Color.FromArgb(0, 253, 224, 71)
                ]
            }
        };
        g.FillEllipse(pgb, 0, 0, size, size);
        return bmp;
    }

    public void DrawMouseEffects(
        IntPtr memDc,
        int captureX,
        int captureY,
        int captureW,
        int captureH,
        InputOverlaySnapshot snapshot,
        int cursorScreenX,
        int cursorScreenY,
        bool cursorVisible)
    {
        if (_disposed) return;
        if (!snapshot.ShowMouseHighlight && snapshot.HeldButton is null && snapshot.Ripples.Count == 0)
        {
            return;
        }

        using var g = Drawing.Graphics.FromHdc(memDc);
        DrawMouseEffectsOnGraphics(g, captureX, captureY, captureW, captureH, snapshot, cursorScreenX, cursorScreenY, cursorVisible);
    }

    internal void DrawMouseEffectsOnGraphics(
        Drawing.Graphics g,
        int captureX,
        int captureY,
        int captureW,
        int captureH,
        InputOverlaySnapshot snapshot,
        int cursorScreenX,
        int cursorScreenY,
        bool cursorVisible)
    {
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = DrawingText.TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;

        float scale = Math.Clamp(captureH / 1080f, 0.78f, 1.85f);
        float localCursorX = cursorScreenX - captureX;
        float localCursorY = cursorScreenY - captureY;
        float boundPad = 52f * scale;
        bool cursorInBounds = cursorVisible &&
                              localCursorX >= -boundPad && localCursorX <= captureW + boundPad &&
                              localCursorY >= -boundPad && localCursorY <= captureH + boundPad;

        // 1. 径向柔光聚光灯（无硬边，自然羽化）
        if (snapshot.ShowMouseHighlight && cursorInBounds)
        {
            float haloR = 26f * scale;
            g.DrawImage(_haloSprite, localCursorX - haloR, localCursorY - haloR, haloR * 2f, haloR * 2f);
        }

        // 2. 长按拖拽呼吸光环
        if (snapshot.HeldButton is { } held && cursorInBounds)
        {
            Drawing.Color c = GetButtonColor(held.Button);
            double pulse = Math.Sin((snapshot.NowMs - held.StartMs) / 140.0) * 1.8 * scale;
            float holdR = (float)(14.5 * scale + pulse);

            using var innerFill = new Drawing.SolidBrush(Drawing.Color.FromArgb(26, c.R, c.G, c.B));
            g.FillEllipse(innerFill, localCursorX - holdR, localCursorY - holdR, holdR * 2f, holdR * 2f);

            using var outerGlow = new Drawing.Pen(Drawing.Color.FromArgb(55, c.R, c.G, c.B), 5.5f * scale);
            g.DrawEllipse(outerGlow, localCursorX - holdR, localCursorY - holdR, holdR * 2f, holdR * 2f);

            using var coreRing = new Drawing.Pen(Drawing.Color.FromArgb(220, c.R, c.G, c.B), 2.2f * scale);
            g.DrawEllipse(coreRing, localCursorX - holdR, localCursorY - holdR, holdR * 2f, holdR * 2f);
        }

        // 3. 三层错相点击冲击波 + 右键浮起微气泡 R
        foreach (MouseRipple r in snapshot.Ripples)
        {
            float lx = r.ScreenX - captureX;
            float ly = r.ScreenY - captureY;
            if (lx < -boundPad || lx > captureW + boundPad || ly < -boundPad || ly > captureH + boundPad)
            {
                continue;
            }

            long elapsed = snapshot.NowMs - r.StartMs;
            if (elapsed < 0 || elapsed >= r.DurationMs) continue;

            double t = Math.Clamp(elapsed / (double)r.DurationMs, 0.0, 1.0);
            double ease = t >= 1.0 ? 1.0 : 1.0 - Math.Pow(2.0, -8.0 * t);
            float inv = (float)(1.0 - t);
            Drawing.Color c = GetButtonColor(r.Button);

            // 3.1 按下瞬间高光闪点（0..145ms）
            if (!r.IsRelease && elapsed < 145)
            {
                double ft = elapsed / 145.0;
                double fEase = 1.0 - Math.Pow(1.0 - ft, 3.0);
                float fRadius = (float)((5.0 + 12.0 * fEase) * scale);
                int fAlpha = (int)Math.Round(150 * (1.0 - ft));
                if (fAlpha > 3 && fRadius > 2f)
                {
                    using var flashPath = new Drawing2D.GraphicsPath();
                    flashPath.AddEllipse(lx - fRadius, ly - fRadius, fRadius * 2f, fRadius * 2f);
                    using var flashBrush = new Drawing2D.PathGradientBrush(flashPath)
                    {
                        CenterPoint = new Drawing.PointF(lx, ly),
                        CenterColor = Drawing.Color.FromArgb(fAlpha, c.R, c.G, c.B),
                        SurroundColors = [Drawing.Color.FromArgb(0, c.R, c.G, c.B)]
                    };
                    g.FillEllipse(flashBrush, lx - fRadius, ly - fRadius, fRadius * 2f, fRadius * 2f);
                }
            }

            // 3.2 主波纹（外发光柔边 + 亮芯）
            float r1 = (float)((7.0 + 30.0 * ease) * scale);
            int glowAlpha = (int)Math.Round(68 * inv);
            int coreAlpha = (int)Math.Round(235 * inv);
            if (glowAlpha > 2)
            {
                using var glowPen = new Drawing.Pen(Drawing.Color.FromArgb(glowAlpha, c.R, c.G, c.B), (float)((6.5 - 3.5 * t) * scale));
                g.DrawEllipse(glowPen, lx - r1, ly - r1, r1 * 2f, r1 * 2f);
            }
            if (coreAlpha > 2)
            {
                using var corePen = new Drawing.Pen(Drawing.Color.FromArgb(coreAlpha, c.R, c.G, c.B), (float)((2.6 - 1.4 * t) * scale));
                g.DrawEllipse(corePen, lx - r1, ly - r1, r1 * 2f, r1 * 2f);
            }

            // 3.3 错相第二道水波纹（延迟 65ms 追出）
            if (!r.IsRelease && elapsed > 65 && r.DurationMs > 65)
            {
                double t2 = Math.Clamp((elapsed - 65.0) / (r.DurationMs - 65.0), 0.0, 1.0);
                double ease2 = t2 >= 1.0 ? 1.0 : 1.0 - Math.Pow(2.0, -7.0 * t2);
                float inv2 = (float)(1.0 - t2);
                float r2 = (float)((6.0 + 22.0 * ease2) * scale);
                int alpha2 = (int)Math.Round(185 * inv2);
                if (alpha2 > 2)
                {
                    using var wave2Pen = new Drawing.Pen(Drawing.Color.FromArgb(alpha2, c.R, c.G, c.B), (float)((1.7 - 0.8 * t2) * scale));
                    g.DrawEllipse(wave2Pen, lx - r2, ly - r2, r2 * 2f, r2 * 2f);
                }
            }

            // 3.4 右键专属浮起圆形微气泡 "R"
            if (r.Button == MouseClickButton.Right && !r.IsRelease)
            {
                DrawRightClickOrb(g, lx, ly, (float)ease, inv, scale, captureW, captureH);
            }
        }
    }

    private void DrawRightClickOrb(
        Drawing.Graphics g,
        float lx,
        float ly,
        float ease,
        float inv,
        float scale,
        int captureW,
        int captureH)
    {
        const float logicalOrb = 20f;
        float orbPx = logicalOrb * scale;
        float centerX = Math.Clamp(lx + 18f * scale, orbPx * 0.6f + 4f, Math.Max(orbPx * 0.6f + 4f, captureW - orbPx * 0.6f - 4f));
        float centerY = Math.Clamp(ly - (16f + 14f * ease) * scale, orbPx * 0.6f + 4f, Math.Max(orbPx * 0.6f + 4f, captureH - orbPx * 0.6f - 4f));

        int shadowAlpha = (int)Math.Round(85 * inv);
        int topAlpha = (int)Math.Round(242 * inv);
        int rimAlpha = (int)Math.Round(195 * inv);
        int textAlpha = (int)Math.Round(250 * inv);
        if (topAlpha <= 4) return;

        Drawing2D.GraphicsState saved = g.Save();
        g.TranslateTransform(centerX, centerY);
        g.ScaleTransform(scale, scale);

        const float r = logicalOrb / 2f;
        using var shadowBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(shadowAlpha, 15, 23, 42));
        g.FillEllipse(shadowBrush, -r + 1f, -r + 2f, logicalOrb, logicalOrb);

        var rect = new Drawing.RectangleF(-r, -r, logicalOrb, logicalOrb);
        using var orbBrush = new Drawing2D.LinearGradientBrush(
            rect,
            Drawing.Color.FromArgb(topAlpha, 251, 146, 60),
            Drawing.Color.FromArgb(topAlpha, 234, 88, 12),
            Drawing2D.LinearGradientMode.Vertical);
        g.FillEllipse(orbBrush, rect);

        using var rimPen = new Drawing.Pen(Drawing.Color.FromArgb(rimAlpha, 255, 247, 237), 1.1f);
        g.DrawEllipse(rimPen, rect);

        using var textBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(textAlpha, 255, 255, 255));
        g.DrawString("R", _orbFont, textBrush, rect, _centerFormat);

        g.Restore(saved);
    }

    public void DrawKeystrokeHud(IntPtr memDc, int captureW, int captureH, InputOverlaySnapshot snapshot)
    {
        if (_disposed || snapshot.Keystrokes.Count == 0) return;

        using var g = Drawing.Graphics.FromHdc(memDc);
        DrawKeystrokeHudOnGraphics(g, captureW, captureH, snapshot);
    }

    internal void DrawKeystrokeHudOnGraphics(Drawing.Graphics g, int captureW, int captureH, InputOverlaySnapshot snapshot)
    {
        if (snapshot.Keystrokes.Count == 0 || captureW < 120 || captureH < 80) return;

        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = DrawingText.TextRenderingHint.AntiAliasGridFit;

        float baseScale = Math.Clamp(captureH / 1080f, 0.72f, 1.75f);
        float edgeX = Math.Clamp(28f * baseScale, 12f, captureW * 0.12f);
        float edgeBottom = Math.Clamp(30f * baseScale, 14f, captureH * 0.12f);
        float maxAvailLogicalW = Math.Max(90f, (captureW - edgeX * 2f) / baseScale);

        int count = snapshot.Keystrokes.Count;
        var layouts = new List<CapsuleLayout>(count);
        for (int i = 0; i < count; i++)
        {
            layouts.Add(MeasureCapsule(g, snapshot.Keystrokes[i]));
        }

        // 从下（最新）往上（较旧）垂直堆叠气泡
        float curBottomPhys = captureH - edgeBottom;
        for (int i = count - 1; i >= 0; i--)
        {
            CapsuleLayout layout = layouts[i];
            int depthFromNewest = count - 1 - i;
            float depthDim = depthFromNewest switch
            {
                0 => 1.0f,
                1 => 0.82f,
                _ => 0.62f
            };

            KeystrokeHudItem item = layout.Item;
            long ageIn = Math.Max(0, snapshot.NowMs - item.CreatedMs);
            long sinceUpdate = Math.Max(0, snapshot.NowMs - item.LastUpdatedMs);

            // 弹簧弹入 + 连按脉冲 + 轻飘淡出
            float springScale = 1f;
            float slideOffsetLogical = 0f;
            if (ageIn < 180)
            {
                double p = Math.Clamp(ageIn / 180.0, 0.0, 1.0);
                const double c1 = 1.70158;
                const double c3 = c1 + 1.0;
                double back = 1.0 + c3 * Math.Pow(p - 1.0, 3.0) + c1 * Math.Pow(p - 1.0, 2.0);
                springScale = (float)(0.86 + 0.14 * back);
                slideOffsetLogical = (float)(14.0 * (1.0 - Math.Min(1.0, back)));
            }
            if (item.RepeatCount > 1 && sinceUpdate < 130)
            {
                double rp = sinceUpdate / 130.0;
                springScale += (float)(0.065 * Math.Sin(rp * Math.PI));
            }
            if (sinceUpdate > InputOverlayState.KeyHoldMs)
            {
                float exitT = Math.Clamp((sinceUpdate - InputOverlayState.KeyHoldMs) / (float)InputOverlayState.KeyFadeMs, 0f, 1f);
                springScale *= 1f - 0.05f * exitT;
                slideOffsetLogical -= 10f * exitT;
            }

            float fitScale = layout.Width > maxAvailLogicalW
                ? maxAvailLogicalW / layout.Width
                : 1f;
            float effScale = baseScale * fitScale;
            float drawWPhys = layout.Width * effScale;
            float drawHPhys = LogicalCapsuleHeight * effScale;

            float topPhys = curBottomPhys - drawHPhys;
            if (topPhys < 10f)
            {
                break;
            }

            float leftPhys = snapshot.KeystrokePosition == KeystrokeHudPosition.BottomLeft
                ? edgeX
                : captureW - edgeX - drawWPhys;

            float centerXPhys = leftPhys + drawWPhys / 2f;
            float centerYPhys = topPhys + drawHPhys / 2f + slideOffsetLogical * effScale;

            float finalAlpha = Math.Clamp(item.Opacity * depthDim, 0f, 1f);
            if (finalAlpha > 0.02f)
            {
                Drawing2D.GraphicsState saved = g.Save();
                g.TranslateTransform(centerXPhys, centerYPhys);
                g.ScaleTransform(effScale * springScale, effScale * springScale);

                DrawArtisticBubble(g, layout, -layout.Width / 2f, -LogicalCapsuleHeight / 2f, finalAlpha);

                g.Restore(saved);
            }

            curBottomPhys = topPhys - LogicalStackGap * baseScale;
        }
    }

    private sealed record CapsuleLayout(
        KeystrokeHudItem Item,
        float Width,
        float[] CapWidths,
        bool[] IsModifierCap,
        float RepeatWidth);

    private CapsuleLayout MeasureCapsule(Drawing.Graphics g, KeystrokeHudItem item)
    {
        float[] capWidths = new float[item.KeyCaps.Length];
        bool[] isModifier = new bool[item.KeyCaps.Length];
        float contentW = 0f;

        if (item.IsTextRun)
        {
            Drawing.SizeF sz = g.MeasureString(item.KeyCaps[0], _keyFont, 640, _centerFormat);
            float dotReserve = 16f;
            capWidths[0] = Math.Max(34f, sz.Width + 14f);
            contentW = dotReserve + capWidths[0];
        }
        else
        {
            for (int i = 0; i < item.KeyCaps.Length; i++)
            {
                string cap = item.KeyCaps[i];
                isModifier[i] = cap is "Ctrl" or "Alt" or "Shift" or "Win";
                Drawing.SizeF sz = g.MeasureString(cap, _keyFont, 260, _centerFormat);
                float w = Math.Max(LogicalCapHeight + 2f, sz.Width + LogicalCapPadX * 2f);
                capWidths[i] = w;
                contentW += w;
                if (i < item.KeyCaps.Length - 1)
                {
                    contentW += LogicalPlusWidth;
                }
            }
        }

        float repeatWidth = 0f;
        if (item.RepeatCount > 1)
        {
            Drawing.SizeF repSz = g.MeasureString($"×{item.RepeatCount}", _repeatFont, 120, _centerFormat);
            repeatWidth = Math.Max(26f, repSz.Width + 14f);
            contentW += 8f + repeatWidth;
        }

        return new CapsuleLayout(
            item,
            Math.Max(LogicalCapsuleHeight, contentW + LogicalCapsulePadX * 2f),
            capWidths,
            isModifier,
            repeatWidth);
    }

    private void DrawArtisticBubble(
        Drawing.Graphics g,
        CapsuleLayout layout,
        float x,
        float y,
        float alpha)
    {
        float w = Math.Max(2f, layout.Width);
        const float h = LogicalCapsuleHeight;
        const float radius = h / 2f;

        // 1. 三层柔和投影
        for (int s = 3; s >= 1; s--)
        {
            float spread = s * 1.8f;
            float offsetY = s * 1.6f;
            int shAlpha = (int)Math.Round((s == 1 ? 42 : s == 2 ? 26 : 14) * alpha);
            if (shAlpha <= 2) continue;

            using Drawing2D.GraphicsPath shPath = CreateRoundedRectPath(
                x - spread * 0.5f,
                y + offsetY,
                w + spread,
                h + spread * 0.4f,
                radius + spread * 0.3f);
            using var shBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(shAlpha, 2, 6, 23));
            g.FillPath(shBrush, shPath);
        }

        // 2. 磨砂深空渐变全圆角气泡壳 + 顶部微高光玻璃边
        var bubbleRect = new Drawing.RectangleF(x, y, w, h);
        using Drawing2D.GraphicsPath outerPath = CreateRoundedRectPath(x, y, w, h, radius);
        using var bgBrush = new Drawing2D.LinearGradientBrush(
            bubbleRect,
            Drawing.Color.FromArgb((int)Math.Round(226 * alpha), 34, 46, 68),
            Drawing.Color.FromArgb((int)Math.Round(238 * alpha), 15, 23, 42),
            Drawing2D.LinearGradientMode.Vertical);
        g.FillPath(bgBrush, outerPath);

        using var glassBorderPen = new Drawing.Pen(Drawing.Color.FromArgb((int)Math.Round(66 * alpha), 255, 255, 255), 1.1f);
        g.DrawPath(glassBorderPen, outerPath);

        float cx = x + LogicalCapsulePadX;
        float capY = y + (h - LogicalCapHeight) / 2f - 1f;

        // 3. 连续打字气泡模式
        if (layout.Item.IsTextRun)
        {
            float dotY = y + h / 2f - 3.5f;
            using var dotGlow = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(70 * alpha), 56, 189, 248));
            g.FillEllipse(dotGlow, cx - 2f, dotY - 2f, 11f, 11f);
            using var dotBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(240 * alpha), 56, 189, 248));
            g.FillEllipse(dotBrush, cx, dotY, 7f, 7f);

            cx += 16f;
            using var textBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(248 * alpha), 248, 250, 252));
            var textRect = new Drawing.RectangleF(cx, y, layout.CapWidths[0], h);
            g.DrawString(layout.Item.KeyCaps[0], _keyFont, textBrush, textRect, _centerFormat);
            return;
        }

        // 4. 3D 立体键帽（修饰键电光蓝渐变，主键深空石板渐变）
        using var plusBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(195 * alpha), 148, 163, 184));
        using var keyTextBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(250 * alpha), 248, 250, 252));

        for (int i = 0; i < layout.Item.KeyCaps.Length; i++)
        {
            float cw = Math.Max(2f, layout.CapWidths[i]);
            bool isMod = layout.IsModifierCap[i];

            // 3D 键帽底部立体厚度基座
            using Drawing2D.GraphicsPath basePath = CreateRoundedRectPath(cx, capY + LogicalCapExtrusion, cw, LogicalCapHeight, 8f);
            using var baseBrush = new Drawing.SolidBrush(isMod
                ? Drawing.Color.FromArgb((int)Math.Round(242 * alpha), 29, 78, 216)
                : Drawing.Color.FromArgb((int)Math.Round(245 * alpha), 10, 15, 28));
            g.FillPath(baseBrush, basePath);

            // 3D 键帽顶面渐变
            var capRect = new Drawing.RectangleF(cx, capY, cw, LogicalCapHeight);
            using Drawing2D.GraphicsPath capPath = CreateRoundedRectPath(cx, capY, cw, LogicalCapHeight, 8f);
            using var capBrush = new Drawing2D.LinearGradientBrush(
                capRect,
                isMod
                    ? Drawing.Color.FromArgb((int)Math.Round(244 * alpha), 59, 130, 246)
                    : Drawing.Color.FromArgb((int)Math.Round(244 * alpha), 59, 76, 102),
                isMod
                    ? Drawing.Color.FromArgb((int)Math.Round(244 * alpha), 37, 99, 235)
                    : Drawing.Color.FromArgb((int)Math.Round(244 * alpha), 30, 41, 59),
                Drawing2D.LinearGradientMode.Vertical);
            g.FillPath(capBrush, capPath);

            using var rimPen = new Drawing.Pen(isMod
                ? Drawing.Color.FromArgb((int)Math.Round(120 * alpha), 191, 219, 254)
                : Drawing.Color.FromArgb((int)Math.Round(78 * alpha), 255, 255, 255), 1f);
            g.DrawPath(rimPen, capPath);

            g.DrawString(layout.Item.KeyCaps[i], _keyFont, keyTextBrush, capRect, _centerFormat);
            cx += cw;

            if (i < layout.Item.KeyCaps.Length - 1)
            {
                var plusRect = new Drawing.RectangleF(cx, capY, LogicalPlusWidth, LogicalCapHeight);
                g.DrawString("+", _plusFont, plusBrush, plusRect, _centerFormat);
                cx += LogicalPlusWidth;
            }
        }

        // 5. 连按计数胶囊徽章 ×N
        if (layout.Item.RepeatCount > 1)
        {
            cx += 8f;
            const float repH = 22f;
            float repY = y + (h - repH) / 2f;
            float repW = Math.Max(2f, layout.RepeatWidth);
            using Drawing2D.GraphicsPath repPath = CreateRoundedRectPath(cx, repY, repW, repH, repH / 2f);
            using var repBg = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(55 * alpha), 56, 189, 248));
            using var repBorder = new Drawing.Pen(Drawing.Color.FromArgb((int)Math.Round(150 * alpha), 56, 189, 248), 1f);
            using var repText = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(250 * alpha), 125, 211, 252));
            g.FillPath(repBg, repPath);
            g.DrawPath(repBorder, repPath);
            g.DrawString($"×{layout.Item.RepeatCount}", _repeatFont, repText, new Drawing.RectangleF(cx, repY, repW, repH), _centerFormat);
        }
    }

    private static Drawing.Color GetButtonColor(MouseClickButton button) => button switch
    {
        MouseClickButton.Right => Drawing.Color.FromArgb(251, 146, 60),
        MouseClickButton.Middle => Drawing.Color.FromArgb(52, 211, 153),
        _ => Drawing.Color.FromArgb(56, 189, 248)
    };

    private static Drawing2D.GraphicsPath CreateRoundedRectPath(float x, float y, float w, float h, float r)
    {
        float d = Math.Min(r * 2f, Math.Min(w, h));
        var path = new Drawing2D.GraphicsPath();
        if (d <= 0.5f)
        {
            path.AddRectangle(new Drawing.RectangleF(x, y, w, h));
            return path;
        }

        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _keyFont.Dispose();
        _plusFont.Dispose();
        _repeatFont.Dispose();
        _orbFont.Dispose();
        _centerFormat.Dispose();
        _haloSprite.Dispose();
    }
}
