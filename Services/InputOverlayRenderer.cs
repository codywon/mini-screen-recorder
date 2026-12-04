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
    private const float LogicalPlusWidth = 15f;
    private const float LogicalStackGap = 10f;

    private readonly record struct RipplePalette(Drawing.Color Primary, Drawing.Color Secondary, Drawing.Color Spark);

    private readonly Drawing.Font _keyFont = new("Segoe UI", 16.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _typingFont = CreateTypingFont();
    private readonly Drawing.Font _plusFont = new("Segoe UI", 13.5f, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _repeatFont = new("Segoe UI", 13f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _orbFont = new("Segoe UI", 11.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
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
        float boundPad = 60f * scale;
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

        // 2. 极简柔光水滴点击波纹（平滑羽化光晕面 + 极细低透水波 + 右键浮起 R 徽章）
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
            double ease = 1.0 - Math.Pow(1.0 - t, 4.0);
            double softFade = Math.Pow(1.0 - t, 2.1);
            double intensity = r.IsRelease ? 0.65 : 1.0;
            RipplePalette palette = GetButtonPalette(r.Button);

            // 2.1 平滑羽化径向水光晕（中心微亮 → 边缘全透明）
            float glowR = (float)(((r.IsRelease ? 8.0 : 10.0) + (r.IsRelease ? 18.0 : 26.0) * ease) * scale);
            int centerAlpha = (int)Math.Round(128 * Math.Pow(1.0 - t, 3.0) * intensity);
            int midAlpha = (int)Math.Round(90 * softFade * intensity);
            int skirtAlpha = (int)Math.Round(36 * softFade * intensity);
            if (glowR > 2.5f && (centerAlpha > 2 || midAlpha > 2 || skirtAlpha > 2))
            {
                using var glowPath = new Drawing2D.GraphicsPath();
                glowPath.AddEllipse(lx - glowR, ly - glowR, glowR * 2f, glowR * 2f);
                using var glowBrush = new Drawing2D.PathGradientBrush(glowPath)
                {
                    CenterPoint = new Drawing.PointF(lx, ly),
                    InterpolationColors = new Drawing2D.ColorBlend
                    {
                        Positions = [0f, 0.36f, 0.72f, 1f],
                        Colors =
                        [
                            Drawing.Color.FromArgb(0, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                            Drawing.Color.FromArgb(skirtAlpha, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                            Drawing.Color.FromArgb(midAlpha, palette.Primary.R, palette.Primary.G, palette.Primary.B),
                            Drawing.Color.FromArgb(centerAlpha, palette.Spark.R, palette.Spark.G, palette.Spark.B)
                        ]
                    }
                };
                g.FillEllipse(glowBrush, lx - glowR, ly - glowR, glowR * 2f, glowR * 2f);
            }

            // 2.2 极细低透柔水波（峰值 ~46% 透明，1.45px -> 0.85px）
            float ringR = (float)(((r.IsRelease ? 6.0 : 7.0) + (r.IsRelease ? 15.0 : 23.0) * ease) * scale);
            int ringAlpha = (int)Math.Round(118 * softFade * intensity);
            float ringW = Math.Max(0.8f, (float)((1.45 - 0.6 * t) * scale));
            if (ringAlpha > 2 && ringR > 1.5f)
            {
                using var ringPen = new Drawing.Pen(Drawing.Color.FromArgb(ringAlpha, palette.Primary.R, palette.Primary.G, palette.Primary.B), ringW);
                g.DrawEllipse(ringPen, lx - ringR, ly - ringR, ringR * 2f, ringR * 2f);
            }

            // 2.3 右键专属浮起圆形微气泡 "R"
            if (r.Button == MouseClickButton.Right && !r.IsRelease)
            {
                float orbFade = (float)Math.Pow(1.0 - t, 1.4);
                DrawRightClickOrb(g, lx, ly, (float)ease, orbFade, palette, scale, captureW, captureH);
            }
        }
    }

    private void DrawRightClickOrb(
        Drawing.Graphics g,
        float lx,
        float ly,
        float ease,
        float inv,
        RipplePalette palette,
        float scale,
        int captureW,
        int captureH)
    {
        const float logicalOrb = 20f;
        float orbPx = logicalOrb * scale;
        float centerX = Math.Clamp(lx + 18f * scale, orbPx * 0.6f + 4f, Math.Max(orbPx * 0.6f + 4f, captureW - orbPx * 0.6f - 4f));
        float centerY = Math.Clamp(ly - (16f + 14f * ease) * scale, orbPx * 0.6f + 4f, Math.Max(orbPx * 0.6f + 4f, captureH - orbPx * 0.6f - 4f));

        int shadowAlpha = (int)Math.Round(85 * inv);
        int topAlpha = (int)Math.Round(244 * inv);
        int rimAlpha = (int)Math.Round(205 * inv);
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
            Drawing.Color.FromArgb(topAlpha, palette.Primary.R, palette.Primary.G, palette.Primary.B),
            Drawing.Color.FromArgb(topAlpha, palette.Secondary.R, palette.Secondary.G, palette.Secondary.B),
            45f);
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
            Drawing.SizeF sz = g.MeasureString(cap, _keyFont, 260, _centerFormat);
            float w = Math.Max(LogicalCapHeight + 2f, sz.Width + LogicalCapPadX * 2f);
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

    private static RipplePalette GetButtonPalette(MouseClickButton button) => button switch
    {
        MouseClickButton.Right => new RipplePalette(
            Drawing.Color.FromArgb(251, 146, 60),
            Drawing.Color.FromArgb(244, 63, 94),
            Drawing.Color.FromArgb(254, 215, 170)),
        MouseClickButton.Middle => new RipplePalette(
            Drawing.Color.FromArgb(52, 211, 153),
            Drawing.Color.FromArgb(20, 184, 166),
            Drawing.Color.FromArgb(167, 243, 208)),
        _ => new RipplePalette(
            Drawing.Color.FromArgb(56, 189, 248),
            Drawing.Color.FromArgb(59, 130, 246),
            Drawing.Color.FromArgb(186, 230, 253))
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
        _orbFont.Dispose();
        _centerFormat.Dispose();
        _typingFormat.Dispose();
    }
}
