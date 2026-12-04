using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingText = System.Drawing.Text;

namespace MiniRec.Services;

internal sealed class InputOverlayRenderer : IDisposable
{
    private readonly Drawing.Font _keyFontNormal = new("Segoe UI", 12.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _keyFontCompact = new("Segoe UI", 11f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _plusFontNormal = new("Segoe UI", 11.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _plusFontCompact = new("Segoe UI", 10f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.Font _badgeFont = new("Segoe UI", 10.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
    private readonly Drawing.StringFormat _centerFormat = new(Drawing.StringFormat.GenericTypographic)
    {
        Alignment = Drawing.StringAlignment.Center,
        LineAlignment = Drawing.StringAlignment.Center,
        FormatFlags = Drawing.StringFormatFlags.NoWrap
    };
    private readonly Drawing.SolidBrush _haloBrush = new(Drawing.Color.FromArgb(68, 250, 204, 21));
    private readonly Drawing.Pen _haloPen = new(Drawing.Color.FromArgb(135, 253, 224, 71), 1.4f);
    private bool _disposed;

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

        float localCursorX = cursorScreenX - captureX;
        float localCursorY = cursorScreenY - captureY;
        bool cursorInBounds = cursorVisible &&
                              localCursorX >= -40 && localCursorX <= captureW + 40 &&
                              localCursorY >= -40 && localCursorY <= captureH + 40;

        if (snapshot.ShowMouseHighlight && cursorInBounds)
        {
            const float haloRadius = 18f;
            g.FillEllipse(_haloBrush, localCursorX - haloRadius, localCursorY - haloRadius, haloRadius * 2f, haloRadius * 2f);
            g.DrawEllipse(_haloPen, localCursorX - haloRadius, localCursorY - haloRadius, haloRadius * 2f, haloRadius * 2f);
        }

        if (snapshot.HeldButton is { } held && cursorInBounds)
        {
            Drawing.Color c = GetButtonColor(held.Button);
            const float holdRadius = 13f;
            using var holdBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(40, c.R, c.G, c.B));
            g.FillEllipse(holdBrush, localCursorX - holdRadius, localCursorY - holdRadius, holdRadius * 2f, holdRadius * 2f);

            using var holdPen = new Drawing.Pen(Drawing.Color.FromArgb(215, c.R, c.G, c.B), 2.4f);
            g.DrawEllipse(holdPen, localCursorX - holdRadius, localCursorY - holdRadius, holdRadius * 2f, holdRadius * 2f);
        }

        foreach (MouseRipple r in snapshot.Ripples)
        {
            float lx = r.ScreenX - captureX;
            float ly = r.ScreenY - captureY;
            if (lx < -50 || lx > captureW + 50 || ly < -50 || ly > captureH + 50)
            {
                continue;
            }

            double t = Math.Clamp((snapshot.NowMs - r.StartMs) / (double)r.DurationMs, 0.0, 1.0);
            if (t >= 1.0) continue;

            double inv = 1.0 - t;
            double ease = 1.0 - inv * inv * inv;
            float alphaFactor = (float)inv;
            Drawing.Color c = GetButtonColor(r.Button);

            float outerRadius = (float)(8.0 + 22.0 * ease);
            float outerWidth = (float)(2.8 - 1.5 * t);
            int outerAlpha = (int)Math.Round(230 * alphaFactor);
            if (outerAlpha > 2)
            {
                using var ringPen = new Drawing.Pen(Drawing.Color.FromArgb(outerAlpha, c.R, c.G, c.B), outerWidth);
                g.DrawEllipse(ringPen, lx - outerRadius, ly - outerRadius, outerRadius * 2f, outerRadius * 2f);
            }

            float innerRadius = (float)(5.0 + 13.0 * ease);
            int fillAlpha = (int)Math.Round(65 * alphaFactor);
            if (fillAlpha > 2)
            {
                using var fillBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(fillAlpha, c.R, c.G, c.B));
                g.FillEllipse(fillBrush, lx - innerRadius, ly - innerRadius, innerRadius * 2f, innerRadius * 2f);
            }

            if (r.Button == MouseClickButton.Right && !r.IsRelease)
            {
                float secondRadius = (float)(5.0 + 16.0 * ease);
                int secondAlpha = (int)Math.Round(180 * alphaFactor);
                if (secondAlpha > 2)
                {
                    using var secondPen = new Drawing.Pen(Drawing.Color.FromArgb(secondAlpha, c.R, c.G, c.B), 1.5f);
                    g.DrawEllipse(secondPen, lx - secondRadius, ly - secondRadius, secondRadius * 2f, secondRadius * 2f);
                }

                DrawMicroBadge(g, lx + 16f, ly - 24f, "右键", c, alphaFactor, captureW, captureH);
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

        bool compact = captureH < 520 || captureW < 720;
        Drawing.Font keyFont = compact ? _keyFontCompact : _keyFontNormal;
        Drawing.Font plusFont = compact ? _plusFontCompact : _plusFontNormal;

        float capPadX = compact ? 7f : 9f;
        float capHeight = compact ? 22f : 26f;
        float capsulePadX = compact ? 8f : 10f;
        float capsulePadY = compact ? 5f : 6f;
        float capsuleHeight = capHeight + capsulePadY * 2f;
        float plusWidth = compact ? 12f : 14f;
        float capsuleGap = 8f;

        var layouts = new List<CapsuleLayout>(snapshot.Keystrokes.Count);
        float totalRowWidth = 0f;

        foreach (KeystrokeHudItem item in snapshot.Keystrokes)
        {
            CapsuleLayout layout = MeasureCapsule(g, item, keyFont, plusFont, capPadX, capHeight, capsulePadX, capsuleHeight, plusWidth);
            if (layouts.Count > 0)
            {
                totalRowWidth += capsuleGap;
            }
            totalRowWidth += layout.Width;
            layouts.Add(layout);
        }

        float maxRowW = Math.Max(40f, captureW - 24f);
        while (layouts.Count > 1 && totalRowWidth > maxRowW)
        {
            totalRowWidth -= layouts[0].Width + capsuleGap;
            layouts.RemoveAt(0);
        }

        float marginBottom = Math.Clamp(captureH / 18f, 18f, 44f);
        float y = Math.Max(8f, captureH - marginBottom - capsuleHeight);
        float startX = Math.Max(12f, (captureW - totalRowWidth) / 2f);

        float curX = startX;
        foreach (CapsuleLayout layout in layouts)
        {
            DrawCapsule(g, layout, curX, y, capsulePadX, capsulePadY, capHeight, keyFont, plusFont);
            curX += layout.Width + capsuleGap;
        }
    }

    private sealed record CapsuleLayout(
        KeystrokeHudItem Item,
        float Width,
        float Height,
        float[] CapWidths,
        float RepeatWidth);

    private CapsuleLayout MeasureCapsule(
        Drawing.Graphics g,
        KeystrokeHudItem item,
        Drawing.Font keyFont,
        Drawing.Font plusFont,
        float capPadX,
        float capHeight,
        float capsulePadX,
        float capsuleHeight,
        float plusWidth)
    {
        float[] capWidths = new float[item.KeyCaps.Length];
        float contentW = 0f;

        if (item.IsTextRun)
        {
            Drawing.SizeF sz = g.MeasureString(item.KeyCaps[0], keyFont, 600, _centerFormat);
            capWidths[0] = Math.Max(22f, sz.Width + capPadX * 1.4f);
            contentW = capWidths[0];
        }
        else
        {
            for (int i = 0; i < item.KeyCaps.Length; i++)
            {
                Drawing.SizeF sz = g.MeasureString(item.KeyCaps[i], keyFont, 240, _centerFormat);
                float w = Math.Max(capHeight, sz.Width + capPadX * 2f);
                capWidths[i] = w;
                contentW += w;
                if (i < item.KeyCaps.Length - 1)
                {
                    contentW += plusWidth;
                }
            }
        }

        float repeatWidth = 0f;
        if (item.RepeatCount > 1)
        {
            Drawing.SizeF repSz = g.MeasureString($"×{item.RepeatCount}", plusFont, 120, _centerFormat);
            repeatWidth = repSz.Width + 8f;
            contentW += repeatWidth;
        }

        return new CapsuleLayout(item, contentW + capsulePadX * 2f, capsuleHeight, capWidths, repeatWidth);
    }

    private void DrawCapsule(
        Drawing.Graphics g,
        CapsuleLayout layout,
        float x,
        float y,
        float capsulePadX,
        float capsulePadY,
        float capHeight,
        Drawing.Font keyFont,
        Drawing.Font plusFont)
    {
        float alpha = layout.Item.Opacity;
        int bgAlpha = (int)Math.Round(212 * alpha);
        int borderAlpha = (int)Math.Round(180 * alpha);
        int textAlpha = (int)Math.Round(248 * alpha);

        using Drawing2D.GraphicsPath outerPath = CreateRoundedRectPath(x, y, layout.Width, layout.Height, 10f);
        using var outerBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(bgAlpha, 15, 23, 42));
        using var outerPen = new Drawing.Pen(Drawing.Color.FromArgb(borderAlpha, 71, 85, 105), 1f);
        g.FillPath(outerBrush, outerPath);
        g.DrawPath(outerPen, outerPath);

        float cx = x + capsulePadX;
        float cy = y + capsulePadY;

        if (layout.Item.IsTextRun)
        {
            using var textBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(textAlpha, 248, 250, 252));
            var rect = new Drawing.RectangleF(cx, cy, layout.CapWidths[0], capHeight);
            g.DrawString(layout.Item.KeyCaps[0], keyFont, textBrush, rect, _centerFormat);
            return;
        }

        int capFillAlpha = (int)Math.Round(235 * alpha);
        int capBorderAlpha = (int)Math.Round(175 * alpha);
        int plusAlpha = (int)Math.Round(190 * alpha);

        using var capBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(capFillAlpha, 30, 41, 59));
        using var capPen = new Drawing.Pen(Drawing.Color.FromArgb(capBorderAlpha, 100, 116, 139), 1f);
        using var capTextBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(textAlpha, 248, 250, 252));
        using var plusBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(plusAlpha, 148, 163, 184));

        for (int i = 0; i < layout.Item.KeyCaps.Length; i++)
        {
            float cw = layout.CapWidths[i];
            using Drawing2D.GraphicsPath capPath = CreateRoundedRectPath(cx, cy, cw, capHeight, 6f);
            g.FillPath(capBrush, capPath);
            g.DrawPath(capPen, capPath);

            var capRect = new Drawing.RectangleF(cx, cy, cw, capHeight);
            g.DrawString(layout.Item.KeyCaps[i], keyFont, capTextBrush, capRect, _centerFormat);
            cx += cw;

            if (i < layout.Item.KeyCaps.Length - 1)
            {
                float plusW = keyFont == _keyFontCompact ? 12f : 14f;
                var plusRect = new Drawing.RectangleF(cx, cy, plusW, capHeight);
                g.DrawString("+", plusFont, plusBrush, plusRect, _centerFormat);
                cx += plusW;
            }
        }

        if (layout.Item.RepeatCount > 1)
        {
            int repAlpha = (int)Math.Round(245 * alpha);
            using var repBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(repAlpha, 56, 189, 248));
            var repRect = new Drawing.RectangleF(cx + 2f, cy, layout.RepeatWidth - 2f, capHeight);
            g.DrawString($"×{layout.Item.RepeatCount}", plusFont, repBrush, repRect, _centerFormat);
        }
    }

    private void DrawMicroBadge(
        Drawing.Graphics g,
        float x,
        float y,
        string text,
        Drawing.Color accent,
        float alphaFactor,
        int captureW,
        int captureH)
    {
        const float w = 32f;
        const float h = 18f;
        float bx = Math.Clamp(x, 4f, Math.Max(4f, captureW - w - 4f));
        float by = Math.Clamp(y, 4f, Math.Max(4f, captureH - h - 4f));

        int bgAlpha = (int)Math.Round(215 * alphaFactor);
        int borderAlpha = (int)Math.Round(220 * alphaFactor);
        int textAlpha = (int)Math.Round(245 * alphaFactor);
        if (bgAlpha <= 4) return;

        using Drawing2D.GraphicsPath path = CreateRoundedRectPath(bx, by, w, h, 5f);
        using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(bgAlpha, 15, 23, 42));
        using var borderPen = new Drawing.Pen(Drawing.Color.FromArgb(borderAlpha, accent.R, accent.G, accent.B), 1f);
        using var textBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(textAlpha, 254, 243, 199));
        g.FillPath(bgBrush, path);
        g.DrawPath(borderPen, path);
        g.DrawString(text, _badgeFont, textBrush, new Drawing.RectangleF(bx, by, w, h), _centerFormat);
    }

    private static Drawing.Color GetButtonColor(MouseClickButton button) => button switch
    {
        MouseClickButton.Right => Drawing.Color.FromArgb(245, 158, 11),
        MouseClickButton.Middle => Drawing.Color.FromArgb(16, 185, 129),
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
        _keyFontNormal.Dispose();
        _keyFontCompact.Dispose();
        _plusFontNormal.Dispose();
        _plusFontCompact.Dispose();
        _badgeFont.Dispose();
        _centerFormat.Dispose();
        _haloBrush.Dispose();
        _haloPen.Dispose();
    }
}
