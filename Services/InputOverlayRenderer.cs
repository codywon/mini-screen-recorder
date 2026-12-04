using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingText = System.Drawing.Text;

namespace MiniRec.Services;

internal sealed class InputOverlayRenderer : IDisposable
{
    private const float LogicalCapsuleHeight = 48f;
    private const float LogicalCapHeight = 30f;
    private const float LogicalCapExtrusion = 2.5f;
    private const float LogicalCapsulePadX = 15f;
    private const float LogicalTextPadX = 18f;
    private const float LogicalCaretReserve = 8f;
    private const float LogicalCapPadX = 11f;
    private const float LogicalMouseIconW = 13f;
    private const float LogicalMouseIconGap = 6f;
    private const float LogicalPlusWidth = 15f;
    private const float LogicalStackGap = 10f;

    private readonly record struct RipplePalette(Drawing.Color Primary, Drawing.Color Secondary, Drawing.Color Spark);

    private readonly Drawing.Font _keyFont = new("Segoe UI", 16.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _typingFont = CreateTypingFont();
    private readonly Drawing.Font _plusFont = new("Segoe UI", 13.5f, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _repeatFont = new("Segoe UI", 13f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.StringFormat _centerFormat = new(Drawing.StringFormat.GenericTypographic)
    {
        Alignment = Drawing.StringAlignment.Center,
        LineAlignment = Drawing.StringAlignment.Center,
        FormatFlags = Drawing.StringFormatFlags.NoWrap
    };
    private readonly Drawing.StringFormat _typingFormat = new(Drawing.StringFormat.GenericTypographic)
    {
        Alignment = Drawing.StringAlignment.Near,
        LineAlignment = Drawing.StringAlignment.Center,
        FormatFlags = Drawing.StringFormatFlags.NoWrap | Drawing.StringFormatFlags.MeasureTrailingSpaces
    };
    private bool _disposed;

    private static Drawing.Font CreateTypingFont()
    {
        foreach (string name in new[] { "Cascadia Mono", "Cascadia Code", "Consolas" })
        {
            var font = new Drawing.Font(name, 17.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
            if (string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return font;
            }
            font.Dispose();
        }

        return new Drawing.Font("Segoe UI", 17.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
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
        if (snapshot.HeldButton is null && snapshot.Ripples.Count == 0)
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

        float scale = Math.Clamp(captureH / 1080f, 0.78f, 1.85f);
        float localCursorX = cursorScreenX - captureX;
        float localCursorY = cursorScreenY - captureY;
        float boundPad = 68f * scale;
        bool cursorInBounds = cursorVisible &&
                              localCursorX >= -boundPad && localCursorX <= captureW + boundPad &&
                              localCursorY >= -boundPad && localCursorY <= captureH + boundPad;

        // 1. 长按拖拽呼吸光环（柔和径向羽化光晕 + 细环，无空闲黄圈）
        if (snapshot.HeldButton is { } held && cursorInBounds)
        {
            RipplePalette palette = GetButtonPalette(held.Button);
            double pulse = Math.Sin((snapshot.NowMs - held.StartMs) / 140.0) * 1.5 * scale;
            float holdR = (float)(13.5 * scale + pulse);
            float holdGlowR = holdR + 5f * scale;
            if (holdGlowR > 2.5f)
            {
                using var holdPath = new Drawing2D.GraphicsPath();
                holdPath.AddEllipse(localCursorX - holdGlowR, localCursorY - holdGlowR, holdGlowR * 2f, holdGlowR * 2f);
                using var holdBrush = new Drawing2D.PathGradientBrush(holdPath)
                {
                    CenterPoint = new Drawing.PointF(localCursorX, localCursorY),
                    InterpolationColors = new Drawing2D.ColorBlend
                    {
                        Positions = [0f, 0.45f, 1f],
                        Colors =
                        [
                            Drawing.Color.FromArgb(0, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                            Drawing.Color.FromArgb(32, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                            Drawing.Color.FromArgb(58, palette.Spark.R, palette.Spark.G, palette.Spark.B)
                        ]
                    }
                };
                g.FillEllipse(holdBrush, localCursorX - holdGlowR, localCursorY - holdGlowR, holdGlowR * 2f, holdGlowR * 2f);
            }

            if (holdR > 1.5f)
            {
                using var coreRing = new Drawing.Pen(Drawing.Color.FromArgb(125, palette.Primary.R, palette.Primary.G, palette.Primary.B), 1.3f * scale);
                g.DrawEllipse(coreRing, localCursorX - holdR, localCursorY - holdR, holdR * 2f, holdR * 2f);
            }
        }

        // 2. 商业级中空玻璃感水波纹（瞬时水珠核 + 舒展中空波峰双边环 + 错相回响细环）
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
            double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
            double fade = Math.Pow(1.0 - t, 1.55);
            double intensity = r.IsRelease ? 0.68 : 1.0;
            RipplePalette palette = GetButtonPalette(r.Button);

            // 2.1 触碰瞬间饱满迷你水珠核（0..130ms，体现按下手感）
            if (!r.IsRelease && elapsed < 130)
            {
                double pt = elapsed / 130.0;
                double pEase = 1.0 - Math.Pow(1.0 - pt, 3.0);
                float dotR = (float)((5.5 + 8.5 * pEase) * scale);
                int dotAlpha = (int)Math.Round(135 * Math.Pow(1.0 - pt, 1.8));
                if (dotR > 2.5f && dotAlpha > 3)
                {
                    using var dotPath = new Drawing2D.GraphicsPath();
                    dotPath.AddEllipse(lx - dotR, ly - dotR, dotR * 2f, dotR * 2f);
                    using var dotBrush = new Drawing2D.PathGradientBrush(dotPath)
                    {
                        CenterPoint = new Drawing.PointF(lx, ly),
                        InterpolationColors = new Drawing2D.ColorBlend
                        {
                            Positions = [0f, 1f],
                            Colors =
                            [
                                Drawing.Color.FromArgb(0, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                                Drawing.Color.FromArgb(dotAlpha, palette.Spark.R, palette.Spark.G, palette.Spark.B)
                            ]
                        }
                    };
                    g.FillEllipse(dotBrush, lx - dotR, ly - dotR, dotR * 2f, dotR * 2f);
                }
            }

            // 2.2 主水波（舒展 9->46px：外亮内空波峰环面 + 双色对角亮边 + 左上白色玻璃高光月牙）
            float r1 = (float)(((r.IsRelease ? 7.0 : 9.0) + (r.IsRelease ? 25.0 : 37.0) * ease) * scale);
            if (r1 > 3f)
            {
                int crestAlpha = (int)Math.Round(72 * fade * intensity);
                int innerAlpha = (int)Math.Round(18 * fade * intensity);
                if (crestAlpha > 2)
                {
                    using var crestPath = new Drawing2D.GraphicsPath();
                    crestPath.AddEllipse(lx - r1, ly - r1, r1 * 2f, r1 * 2f);
                    using var crestBrush = new Drawing2D.PathGradientBrush(crestPath)
                    {
                        CenterPoint = new Drawing.PointF(lx, ly),
                        InterpolationColors = new Drawing2D.ColorBlend
                        {
                            Positions = [0f, 0.28f, 0.56f, 1f],
                            Colors =
                            [
                                Drawing.Color.FromArgb(crestAlpha, palette.Secondary.R, palette.Secondary.G, palette.Secondary.B),
                                Drawing.Color.FromArgb(innerAlpha, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                                Drawing.Color.FromArgb(0, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                                Drawing.Color.FromArgb(0, palette.Primary.R, palette.Primary.G, palette.Primary.B)
                            ]
                        }
                    };
                    g.FillEllipse(crestBrush, lx - r1, ly - r1, r1 * 2f, r1 * 2f);
                }

                float diameter = Math.Max(2f, r1 * 2f);
                var rimRect = new Drawing.RectangleF(lx - r1, ly - r1, diameter, diameter);
                float strokeW = Math.Max(0.9f, (float)((2.2 - 1.15 * t) * scale));
                int rimAlpha = (int)Math.Round(195 * fade * intensity);
                if (rimAlpha > 2)
                {
                    using var rimBrush = new Drawing2D.LinearGradientBrush(
                        rimRect,
                        Drawing.Color.FromArgb(rimAlpha, palette.Secondary.R, palette.Secondary.G, palette.Secondary.B),
                        Drawing.Color.FromArgb(rimAlpha, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                        45f);
                    using var rimPen = new Drawing.Pen(rimBrush, strokeW);
                    g.DrawEllipse(rimPen, rimRect);
                }

                if (r1 > 5f)
                {
                    float specR = r1 - strokeW * 0.55f;
                    int specAlpha = (int)Math.Round(145 * fade * intensity);
                    if (specR > 2.5f && specAlpha > 3)
                    {
                        var specRect = new Drawing.RectangleF(lx - specR, ly - specR, specR * 2f, specR * 2f);
                        using var specPen = new Drawing.Pen(
                            Drawing.Color.FromArgb(specAlpha, 255, 255, 255),
                            Math.Max(0.7f, 0.9f * scale))
                        {
                            StartCap = Drawing2D.LineCap.Round,
                            EndCap = Drawing2D.LineCap.Round
                        };
                        g.DrawArc(specPen, specRect, 195f, 110f);
                    }
                }
            }

            // 2.3 错相回响细波（延迟 95ms 跟出，轻盈收尾）
            if (!r.IsRelease && elapsed > 95 && r.DurationMs > 95)
            {
                double t2 = Math.Clamp((elapsed - 95.0) / (r.DurationMs - 95.0), 0.0, 1.0);
                double ease2 = 1.0 - Math.Pow(1.0 - t2, 3.0);
                double fade2 = Math.Pow(1.0 - t2, 1.65);
                float r2 = (float)((7.0 + 30.0 * ease2) * scale);
                int alpha2 = (int)Math.Round(125 * fade2);
                float w2 = Math.Max(0.7f, (float)((1.35 - 0.65 * t2) * scale));
                if (r2 > 1.5f && alpha2 > 2)
                {
                    using var echoPen = new Drawing.Pen(
                        Drawing.Color.FromArgb(alpha2, palette.Secondary.R, palette.Secondary.G, palette.Secondary.B),
                        w2);
                    g.DrawEllipse(echoPen, lx - r2, ly - r2, r2 * 2f, r2 * 2f);
                }
            }
        }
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

            // 弹簧弹入 + 连按/打字微脉冲 + 轻飘淡出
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
            else if (item.IsTextRun && ageIn >= 140 && sinceUpdate < 90)
            {
                double tp = sinceUpdate / 90.0;
                springScale += (float)(0.028 * Math.Sin(tp * Math.PI));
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

                DrawArtisticBubble(g, layout, -layout.Width / 2f, -LogicalCapsuleHeight / 2f, finalAlpha, snapshot.NowMs);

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
            Drawing.SizeF sz = g.MeasureString(item.KeyCaps[0], _typingFont, 640, _typingFormat);
            capWidths[0] = sz.Width;
            contentW = Math.Max(14f, sz.Width) + LogicalCaretReserve;
            return new CapsuleLayout(
                item,
                Math.Max(LogicalCapsuleHeight, contentW + LogicalTextPadX * 2f),
                capWidths,
                isModifier,
                0f);
        }

        for (int i = 0; i < item.KeyCaps.Length; i++)
        {
            string cap = item.KeyCaps[i];
            isModifier[i] = cap is "Ctrl" or "Alt" or "Shift" or "Win";
            bool isMouseCap = item.MouseAction != MouseHudAction.None && i == item.KeyCaps.Length - 1;
            Drawing.SizeF sz = g.MeasureString(cap, _keyFont, 260, _centerFormat);
            float w = isMouseCap
                ? Math.Max(LogicalCapHeight + 2f, LogicalCapPadX + LogicalMouseIconW + LogicalMouseIconGap + sz.Width + LogicalCapPadX)
                : Math.Max(LogicalCapHeight + 2f, sz.Width + LogicalCapPadX * 2f);
            capWidths[i] = w;
            contentW += w;
            if (i < item.KeyCaps.Length - 1)
            {
                contentW += LogicalPlusWidth;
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
        float alpha,
        long nowMs)
    {
        float w = Math.Max(4f, layout.Width);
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

        // 2. 极光磨砂渐变全圆角气泡壳 + 顶部极光内晕 + 双层玻璃边
        var bubbleRect = new Drawing.RectangleF(x, y, w, h);
        using Drawing2D.GraphicsPath outerPath = CreateRoundedRectPath(x, y, w, h, radius);
        using var bgBrush = new Drawing2D.LinearGradientBrush(
            bubbleRect,
            Drawing.Color.FromArgb((int)Math.Round(228 * alpha), 34, 46, 68),
            Drawing.Color.FromArgb((int)Math.Round(240 * alpha), 15, 23, 42),
            Drawing2D.LinearGradientMode.Vertical);
        g.FillPath(bgBrush, outerPath);

        int auroraAlpha = (int)Math.Round((layout.Item.IsTextRun ? 34 : 22) * alpha);
        if (auroraAlpha > 2)
        {
            Drawing2D.GraphicsState clipSaved = g.Save();
            g.SetClip(outerPath, Drawing2D.CombineMode.Intersect);
            var auroraRect = new Drawing.RectangleF(x, y, w, h * 0.54f);
            using var auroraBrush = new Drawing2D.LinearGradientBrush(
                auroraRect,
                Drawing.Color.FromArgb(auroraAlpha, 56, 189, 248),
                Drawing.Color.FromArgb(0, 99, 102, 241),
                Drawing2D.LinearGradientMode.Vertical);
            g.FillRectangle(auroraBrush, auroraRect);
            g.Restore(clipSaved);
        }

        using var outerRimPen = new Drawing.Pen(Drawing.Color.FromArgb((int)Math.Round(152 * alpha), 2, 6, 23), 1.1f);
        g.DrawPath(outerRimPen, outerPath);

        var innerRect = new Drawing.RectangleF(x + 1f, y + 1f, w - 2f, h - 2f);
        using Drawing2D.GraphicsPath innerPath = CreateRoundedRectPath(innerRect.X, innerRect.Y, innerRect.Width, innerRect.Height, Math.Max(2f, radius - 1f));
        using var innerRimBrush = new Drawing2D.LinearGradientBrush(
            innerRect,
            Drawing.Color.FromArgb((int)Math.Round(98 * alpha), 255, 255, 255),
            Drawing.Color.FromArgb((int)Math.Round(18 * alpha), 255, 255, 255),
            Drawing2D.LinearGradientMode.Vertical);
        using var innerRimPen = new Drawing.Pen(innerRimBrush, 1.0f);
        g.DrawPath(innerRimPen, innerPath);

        // 3. 连续打字气泡模式：等宽字体 + 末字符荧光浮现 + 实时呼吸光标
        if (layout.Item.IsTextRun)
        {
            string text = layout.Item.KeyCaps.Length > 0 ? layout.Item.KeyCaps[0] : string.Empty;
            if (text.Length > 0)
            {
                float fullW = layout.CapWidths.Length > 0 ? layout.CapWidths[0] : 0f;
                float totalContentW = fullW + LogicalCaretReserve;
                float textX = x + Math.Max(LogicalTextPadX * 0.5f, (w - totalContentW) / 2f);

                long sinceUpdate = Math.Max(0, nowMs - layout.Item.LastUpdatedMs);
                double popT = Math.Clamp(sinceUpdate / 180.0, 0.0, 1.0);
                float popDy = (float)(3.2 * (1.0 - popT) * (1.0 - popT));

                string prefix = text.Length > 1 ? text[..^1] : string.Empty;
                string lastChar = text[^1..];
                float prefixW = prefix.Length > 0
                    ? g.MeasureString(prefix, _typingFont, 640, _typingFormat).Width
                    : 0f;

                if (prefix.Length > 0)
                {
                    using var shadowBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(138 * alpha), 2, 6, 23));
                    g.DrawString(prefix, _typingFont, shadowBrush, new Drawing.RectangleF(textX, y + 1f, w, h), _typingFormat);

                    using var prefixBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(240 * alpha), 226, 232, 240));
                    g.DrawString(prefix, _typingFont, prefixBrush, new Drawing.RectangleF(textX, y, w, h), _typingFormat);
                }

                float lastX = textX + prefixW;
                if (popT < 1.0)
                {
                    int charGlowAlpha = (int)Math.Round(72 * (1.0 - popT) * alpha);
                    if (charGlowAlpha > 2)
                    {
                        using var charGlowBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(charGlowAlpha, 56, 189, 248));
                        g.DrawString(lastChar, _typingFont, charGlowBrush, new Drawing.RectangleF(lastX, y + popDy - 0.5f, w, h), _typingFormat);
                    }
                }

                int rCol = (int)Math.Round(125 + (248 - 125) * popT);
                int gCol = (int)Math.Round(211 + (250 - 211) * popT);
                int bCol = (int)Math.Round(252 + (252 - 252) * popT);
                using var lastShadow = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(145 * alpha), 2, 6, 23));
                g.DrawString(lastChar, _typingFont, lastShadow, new Drawing.RectangleF(lastX, y + 1f + popDy, w, h), _typingFormat);

                using var lastBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(252 * alpha), rCol, gCol, bCol));
                g.DrawString(lastChar, _typingFont, lastBrush, new Drawing.RectangleF(lastX, y + popDy, w, h), _typingFormat);

                if (sinceUpdate < 800)
                {
                    double breath = 0.58 + 0.42 * Math.Cos(sinceUpdate / 160.0 * Math.PI);
                    double caretFade = sinceUpdate > 520 ? Math.Clamp(1.0 - (sinceUpdate - 520) / 280.0, 0.0, 1.0) : 1.0;
                    int caretAlpha = (int)Math.Round(235 * breath * caretFade * alpha);
                    if (caretAlpha > 4)
                    {
                        const float caretW = 2.2f;
                        const float caretH = 20f;
                        float caretX = textX + fullW + 3f;
                        float caretY = y + (h - caretH) / 2f;
                        using Drawing2D.GraphicsPath caretPath = CreateRoundedRectPath(caretX, caretY, caretW, caretH, caretW / 2f);
                        using var caretBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(caretAlpha, 103, 232, 249));
                        g.FillPath(caretBrush, caretPath);
                    }
                }
            }
            return;
        }

        // 4. 3D 立体键帽（修饰键电光蓝渐变，主键深空石板渐变）
        float cx = x + LogicalCapsulePadX;
        float capY = y + (h - LogicalCapHeight) / 2f - 1f;

        using var plusBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(195 * alpha), 148, 163, 184));
        using var keyTextBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(250 * alpha), 248, 250, 252));

        for (int i = 0; i < layout.Item.KeyCaps.Length; i++)
        {
            float cw = Math.Max(2f, layout.CapWidths[i]);
            bool isMod = layout.IsModifierCap[i];
            bool isMouseCap = layout.Item.MouseAction != MouseHudAction.None && i == layout.Item.KeyCaps.Length - 1;
            Drawing.Color accent = isMouseCap ? GetMouseActionAccent(layout.Item.MouseAction) : Drawing.Color.Empty;

            // 3D 键帽底部立体厚度基座
            using Drawing2D.GraphicsPath basePath = CreateRoundedRectPath(cx, capY + LogicalCapExtrusion, cw, LogicalCapHeight, 9f);
            using var baseBrush = new Drawing.SolidBrush(isMod
                ? Drawing.Color.FromArgb((int)Math.Round(242 * alpha), 29, 78, 216)
                : Drawing.Color.FromArgb((int)Math.Round(245 * alpha), 10, 15, 28));
            g.FillPath(baseBrush, basePath);

            // 3D 键帽顶面渐变
            var capRect = new Drawing.RectangleF(cx, capY, cw, LogicalCapHeight);
            using Drawing2D.GraphicsPath capPath = CreateRoundedRectPath(cx, capY, cw, LogicalCapHeight, 9f);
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

            using var rimPen = new Drawing.Pen(isMouseCap
                ? Drawing.Color.FromArgb((int)Math.Round(155 * alpha), accent.R, accent.G, accent.B)
                : isMod
                    ? Drawing.Color.FromArgb((int)Math.Round(120 * alpha), 191, 219, 254)
                    : Drawing.Color.FromArgb((int)Math.Round(78 * alpha), 255, 255, 255), 1f);
            g.DrawPath(rimPen, capPath);

            if (isMouseCap)
            {
                float iconX = cx + LogicalCapPadX;
                float iconY = capY + (LogicalCapHeight - 19f) / 2f;
                DrawMiniMouseIcon(g, iconX, iconY, layout.Item.MouseAction, accent, alpha);

                float labelX = iconX + LogicalMouseIconW + LogicalMouseIconGap;
                float labelW = Math.Max(8f, cw - LogicalCapPadX * 2f - LogicalMouseIconW - LogicalMouseIconGap);
                g.DrawString(layout.Item.KeyCaps[i], _keyFont, keyTextBrush, new Drawing.RectangleF(labelX, capY, labelW, LogicalCapHeight), _typingFormat);
            }
            else
            {
                g.DrawString(layout.Item.KeyCaps[i], _keyFont, keyTextBrush, capRect, _centerFormat);
            }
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

    private static void DrawMiniMouseIcon(
        Drawing.Graphics g,
        float x,
        float y,
        MouseHudAction action,
        Drawing.Color accent,
        float alpha)
    {
        const float w = LogicalMouseIconW;
        const float h = 19f;
        float midX = x + w / 2f;
        float splitY = y + 8.6f;

        using Drawing2D.GraphicsPath bodyPath = CreateRoundedRectPath(x, y, w, h, 6f);
        Drawing2D.GraphicsState saved = g.Save();
        g.SetClip(bodyPath, Drawing2D.CombineMode.Intersect);

        using var bodyBg = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(235 * alpha), 15, 23, 42));
        g.FillRectangle(bodyBg, x, y, w, h);

        if (action == MouseHudAction.LeftClick)
        {
            using var leftFill = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(240 * alpha), accent.R, accent.G, accent.B));
            g.FillRectangle(leftFill, x, y, w / 2f, splitY - y);
        }
        else if (action == MouseHudAction.RightClick)
        {
            using var rightFill = new Drawing.SolidBrush(Drawing.Color.FromArgb((int)Math.Round(240 * alpha), accent.R, accent.G, accent.B));
            g.FillRectangle(rightFill, midX, y, w / 2f, splitY - y);
        }

        using var seamPen = new Drawing.Pen(Drawing.Color.FromArgb((int)Math.Round(150 * alpha), 148, 163, 184), 0.9f);
        g.DrawLine(seamPen, x, splitY, x + w, splitY);
        g.DrawLine(seamPen, midX, y, midX, splitY);
        g.Restore(saved);

        using var outlinePen = new Drawing.Pen(Drawing.Color.FromArgb((int)Math.Round(215 * alpha), 203, 213, 225), 1.2f);
        g.DrawPath(outlinePen, bodyPath);

        bool wheelActive = action is MouseHudAction.MiddleClick or MouseHudAction.WheelUp or MouseHudAction.WheelDown;
        using Drawing2D.GraphicsPath wheelPath = CreateRoundedRectPath(x + 5.1f, y + 3.0f, 2.8f, 5.4f, 1.4f);
        using var wheelFill = new Drawing.SolidBrush(wheelActive
            ? Drawing.Color.FromArgb((int)Math.Round(248 * alpha), accent.R, accent.G, accent.B)
            : Drawing.Color.FromArgb((int)Math.Round(210 * alpha), 148, 163, 184));
        g.FillPath(wheelFill, wheelPath);
    }

    private static Drawing.Color GetMouseActionAccent(MouseHudAction action) => action switch
    {
        MouseHudAction.RightClick => Drawing.Color.FromArgb(251, 146, 60),
        MouseHudAction.MiddleClick => Drawing.Color.FromArgb(52, 211, 153),
        MouseHudAction.WheelDown => Drawing.Color.FromArgb(129, 140, 248),
        _ => Drawing.Color.FromArgb(56, 189, 248)
    };

    private static RipplePalette GetButtonPalette(MouseClickButton button) => button switch
    {
        MouseClickButton.Right => new RipplePalette(
            Drawing.Color.FromArgb(249, 115, 22),
            Drawing.Color.FromArgb(251, 113, 133),
            Drawing.Color.FromArgb(255, 237, 213)),
        MouseClickButton.Middle => new RipplePalette(
            Drawing.Color.FromArgb(16, 185, 129),
            Drawing.Color.FromArgb(52, 211, 153),
            Drawing.Color.FromArgb(209, 250, 229)),
        _ => new RipplePalette(
            Drawing.Color.FromArgb(14, 165, 233),
            Drawing.Color.FromArgb(56, 189, 248),
            Drawing.Color.FromArgb(224, 242, 254))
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
        _typingFont.Dispose();
        _plusFont.Dispose();
        _repeatFont.Dispose();
        _centerFormat.Dispose();
        _typingFormat.Dispose();
    }
}
