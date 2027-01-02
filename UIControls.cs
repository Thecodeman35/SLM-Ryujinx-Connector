using System.Drawing.Drawing2D;
using System.Text;

namespace SLMDesktopConnector;

static class UiMetrics
{
    public static int FieldCornerRadius(int dpi) => (int)Math.Round(8 * dpi / 96.0);
    public static int ControlHeight(int dpi) => (int)Math.Round(38 * dpi / 96.0);
}

sealed class RoundedButton : Button
{
    public RoundedButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Padding = new Padding(12, 6, 12, 6);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width < 2 || Height < 2) return;
        using var path = RoundedShape.Create(ClientRectangle, UiMetrics.FieldCornerRadius(DeviceDpi));
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    protected override void OnPaintBackground(PaintEventArgs e) =>
        e.Graphics.Clear(Parent?.BackColor ?? BackColor);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var preferred = base.GetPreferredSize(proposedSize);
        return new Size(Math.Max(70, preferred.Width), UiMetrics.ControlHeight(DeviceDpi));
    }

    bool hovering, pressed;
    protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovering = pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = ClientRectangle;
        if (rect.Width < 2 || rect.Height < 2) return;
        using var path = RoundedShape.Create(rect, UiMetrics.FieldCornerRadius(DeviceDpi));
        var color = !Enabled ? BackColor : pressed ? ControlPaint.Dark(BackColor, .10f)
            : hovering ? ControlPaint.Light(BackColor, .10f) : BackColor;
        using var fill = new SolidBrush(color);
        e.Graphics.FillPath(fill, path);
        TextRenderer.DrawText(e.Graphics, Text, Font, rect, Enabled ? ForeColor : Color.FromArgb(165, 171, 178),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(Color.FromArgb(155, 186, 205)) { DashStyle = DashStyle.Dot };
            e.Graphics.DrawRectangle(pen, 3, 3, Math.Max(1, rect.Width - 7), Math.Max(1, rect.Height - 7));
        }
    }
}

sealed class ScreenshotGallery : Control
{
    readonly List<(Bitmap Image, byte[] Bytes)> images = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 50 };
    int offset, direction = 1, pause;
    bool hovering;
    const int TileWidth = 225, TileHeight = 126, Gap = 8;
    public event Action<byte[]>? OpenImage;

    public ScreenshotGallery()
    {
        Height = 144;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        timer.Tick += (_, _) => {
            int max = Math.Max(0, images.Count * (TileWidth + Gap) - Gap - ClientSize.Width);
            if (hovering || max == 0) return;
            if (pause > 0) { pause--; return; }
            offset += direction;
            if (offset >= max) { offset = max; direction = -1; pause = 50; }
            if (offset <= 0) { offset = 0; direction = 1; pause = 50; }
            Invalidate();
        };
        timer.Start();
    }

    public void AddImage(Bitmap image, byte[] bytes)
    {
        if (IsDisposed) { image.Dispose(); return; }
        images.Add((image, bytes));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        for (int i = 0; i < images.Count; i++)
        {
            var rect = new Rectangle(i * (TileWidth + Gap) - offset, 8, TileWidth, TileHeight);
            if (rect.Right >= 0 && rect.Left < ClientSize.Width)
                e.Graphics.DrawImage(images[i].Image, rect);
        }
        if (images.Count == 0)
            TextRenderer.DrawText(e.Graphics, "Loading screenshots…", Font, ClientRectangle, ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }

    protected override void OnMouseEnter(EventArgs e) { hovering = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovering = false; base.OnMouseLeave(e); }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int max = Math.Max(0, images.Count * (TileWidth + Gap) - Gap - ClientSize.Width);
        offset = Math.Clamp(offset - Math.Sign(e.Delta) * 70, 0, max);
        Invalidate(); base.OnMouseWheel(e);
    }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        int x = e.X + offset, index = x / (TileWidth + Gap);
        if (index >= 0 && index < images.Count && x % (TileWidth + Gap) < TileWidth && e.Y >= 8 && e.Y < 8 + TileHeight)
            OpenImage?.Invoke(images[index].Bytes);
        base.OnMouseClick(e);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            foreach (var image in images) image.Image.Dispose();
            images.Clear();
        }
        base.Dispose(disposing);
    }
}

static class ScreenshotViewer
{
    public static void Open(byte[] bytes)
    {
        // A local HTML page keeps the image on this PC and supports browser fullscreen.
        string directory = Path.Combine(Path.GetTempPath(), "SLMDesktopConnectorViewer");
        Directory.CreateDirectory(directory);
        using var stream = new MemoryStream(bytes);
        using var image = Image.FromStream(stream);
        using var png = new MemoryStream();
        image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        string data = Convert.ToBase64String(png.ToArray());
        string html = """
            <!doctype html><html><head><meta charset="utf-8"><title>SLM screenshot viewer</title>
            <style>html,body{margin:0;width:100%;height:100%;background:#30363c;color:#d6dbe0;font:16px system-ui}
            img{width:100%;height:100%;object-fit:contain}button{position:fixed;right:20px;top:20px;padding:10px 16px;
            background:#506575;color:#e0e5e9;border:0;border-radius:10px;cursor:pointer}</style></head>
            <body><img alt="Game screenshot" src="data:image/png;base64,IMAGE_DATA">
            <button onclick="document.documentElement.requestFullscreen?.()">Fullscreen</button>
            <script>document.documentElement.requestFullscreen?.().catch(()=>{});</script></body></html>
            """.Replace("IMAGE_DATA", data);
        string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".html");
        File.WriteAllText(path, html, Encoding.UTF8);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }
}

sealed class SoftProgress : Control
{
    int value;
    bool working, dark;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => value;
        set
        {
            this.value = Math.Clamp(value, 0, 100);
            working = false;
            AccessibleDescription = $"{this.value}%";
            Invalidate();
        }
    }
    public SoftProgress()
    {
        Height = 20;
        AccessibleName = "Transfer progress";
        AccessibleDescription = "0%";
        AccessibleRole = AccessibleRole.ProgressBar;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    internal void SetTheme(bool dark) { this.dark = dark; Invalidate(); }
    internal void ShowWorking()
    {
        working = true;
        AccessibleDescription = "Working, percentage unavailable";
        Invalidate();
    }
    protected override void OnPaintBackground(PaintEventArgs e) =>
        e.Graphics.Clear(Parent?.BackColor ?? BackColor);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 3 || Height < 3) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int radius = Math.Max(2, Math.Min(Height / 2, (int)Math.Round(8 * DeviceDpi / 96.0)));
        using var trackPath = RoundedShape.Create(ClientRectangle, radius);
        using var track = new SolidBrush(dark ? Color.FromArgb(66, 76, 85) : Color.FromArgb(214, 223, 230));
        using var fill = new SolidBrush(dark ? Color.FromArgb(48, 116, 146) : Color.FromArgb(41, 113, 150));
        e.Graphics.FillPath(track, trackPath);

        int filled = working ? 0 : (int)Math.Round(Width * value / 100.0);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var font = new Font(Font, FontStyle.Bold);
        using var text = new SolidBrush(dark ? Color.FromArgb(236, 242, 246) : Color.FromArgb(36, 56, 71));
        string label = working ? "Working…" : $"{value}%";
        var bounds = new RectangleF(0, 0, Width, Height);
        e.Graphics.DrawString(label, font, text, bounds, format);

        if (filled > 0)
        {
            var saved = e.Graphics.Save();
            e.Graphics.SetClip(trackPath, CombineMode.Intersect);
            if (filled >= 3)
            {
                using var fillPath = RoundedShape.Create(new Rectangle(0, 0, filled, Height), radius);
                e.Graphics.FillPath(fill, fillPath);
                e.Graphics.SetClip(fillPath, CombineMode.Intersect);
            }
            else
            {
                e.Graphics.FillRectangle(fill, 0, 0, filled, Height);
                e.Graphics.SetClip(new Rectangle(0, 0, filled, Height), CombineMode.Intersect);
            }
            // Redraw the centered label over the filled portion for contrast.
            e.Graphics.DrawString(label, font, Brushes.White, bounds, format);
            e.Graphics.Restore(saved);
        }
    }
}

sealed class RoundedSurface : Panel
{
    public RoundedSurface() { DoubleBuffered = true; }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width < 2 || Height < 2) return;
        using var path = RoundedShape.Create(ClientRectangle, Equals(Tag, "inputSurface") || Equals(Tag, "workspaceSurface") ? UiMetrics.FieldCornerRadius(DeviceDpi) : 14);
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }
}

// Compact, responsive desktop metadata cards. The accent stripe, raised
// slate surface and typography are specific to the connector's own theme.
sealed class GameFactCard : Control
{
    readonly string caption, value;
    readonly bool dark, description;
    readonly string[] tags;
    readonly Color accent;

    internal GameFactCard(string caption, string value, bool dark, bool description = false)
    {
        this.caption = caption;
        this.value = value;
        this.dark = dark;
        this.description = description;
        tags = ParseTags(caption, value);
        accent = caption.Equals("Local library", StringComparison.OrdinalIgnoreCase)
            ? (dark ? Color.FromArgb(111, 211, 164) : Color.FromArgb(23, 116, 78))
            : caption.Contains("version", StringComparison.OrdinalIgnoreCase) ||
              caption.Contains("update", StringComparison.OrdinalIgnoreCase)
                ? (dark ? Color.FromArgb(182, 170, 241) : Color.FromArgb(89, 70, 158))
                : (dark ? Color.FromArgb(110, 192, 223) : Color.FromArgb(23, 108, 144));
        AccessibleName = caption;
        AccessibleDescription = value;
        TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    internal int ColumnSpan(int columns) =>
        description || caption.Equals("Local base file", StringComparison.OrdinalIgnoreCase) ? columns :
        caption.Equals("Title ID", StringComparison.OrdinalIgnoreCase) ||
        caption.Equals("Languages", StringComparison.OrdinalIgnoreCase) ? Math.Min(2, columns) : 1;

    static string[] ParseTags(string caption, string value)
    {
        if (!caption.Equals("Languages", StringComparison.OrdinalIgnoreCase) &&
            !caption.Equals("Genre", StringComparison.OrdinalIgnoreCase)) return Array.Empty<string>();
        var split = value.Split(new[] { ',', ';', '\n', '\r', '·' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (split.Length > 1) return split;
        if (caption.Equals("Languages", StringComparison.OrdinalIgnoreCase))
        {
            // The title page may flatten chips to a space-separated string.
            // Recognize complete names, including multiword names, without
            // silently dropping unrecognized text.
            const string pattern = @"\b(?:Traditional Chinese|Simplified Chinese|Brazilian Portuguese|Latin American Spanish|European Portuguese|European Spanish|Chinese Traditional|Chinese Simplified|German|English|Spanish|French|Italian|Japanese|Korean|Dutch|Portuguese|Russian|Chinese|Polish|Arabic|Czech|Danish|Finnish|Greek|Hungarian|Norwegian|Swedish|Turkish|Thai|Ukrainian|Hebrew|Indonesian|Vietnamese|Romanian)\b";
            var matches = System.Text.RegularExpressions.Regex.Matches(value, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string remainder = System.Text.RegularExpressions.Regex.Replace(value, pattern, "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (matches.Count > 0 && string.IsNullOrWhiteSpace(remainder))
                return matches.Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToArray();
        }
        // Preserve an unrecognized combined value verbatim rather than
        // guessing where one language or genre ends and another starts.
        return Array.Empty<string>();
    }

    int Px(int n) => Math.Max(1, (int)Math.Round(n * DeviceDpi / 96.0));
    Font CaptionFont() => new(Font.FontFamily, Math.Max(8, Font.Size - 0.5f), FontStyle.Bold);
    Font ValueFont() => new(Font.FontFamily, description || tags.Length > 0 ? Font.Size : Font.Size + 1.5f,
        description || tags.Length > 0 ? FontStyle.Regular : FontStyle.Bold);
    const TextFormatFlags WrapFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl |
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    int DrawOrMeasureTags(Graphics? graphics, Font font, int left, int top, int width)
    {
        int x = left, y = top, gap = Px(5), pad = Px(8);
        int rowHeight = 0;
        foreach (string tag in tags)
        {
            int chipWidth = Math.Min(width, TextRenderer.MeasureText(tag, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + pad * 2);
            int chipHeight = TextRenderer.MeasureText(tag, font, new Size(Math.Max(1, chipWidth - pad * 2), int.MaxValue), WrapFlags).Height + Px(8);
            if (x != left && x + chipWidth > left + width)
            { x = left; y += rowHeight + gap; rowHeight = 0; }
            if (graphics != null)
            {
                var rect = new Rectangle(x, y, chipWidth, chipHeight);
                using var path = RoundedShape.Create(rect, Px(7));
                using var fill = new SolidBrush(dark ? Color.FromArgb(31, 39, 47) : Color.FromArgb(222, 231, 238));
                graphics.FillPath(fill, path);
                TextRenderer.DrawText(graphics, tag, font, new Rectangle(x + pad, y + Px(4), Math.Max(1, chipWidth - pad * 2), chipHeight - Px(8)),
                    dark ? Color.FromArgb(218, 230, 239) : Color.FromArgb(45, 69, 86), WrapFlags);
            }
            x += chipWidth + gap;
            rowHeight = Math.Max(rowHeight, chipHeight);
        }
        return y + rowHeight - top;
    }

    internal int FitWidth(int width)
    {
        Width = Math.Max(Px(70), width);
        using var labelFont = CaptionFont();
        using var bodyFont = ValueFont();
        int inner = Math.Max(1, Width - Px(24));
        int captionHeight = TextRenderer.MeasureText(caption.ToUpperInvariant(), labelFont,
            new Size(Math.Max(1, inner - Px(10)), int.MaxValue), WrapFlags).Height;
        int bodyHeight = tags.Length > 0 ? DrawOrMeasureTags(null, bodyFont, 0, 0, inner)
            : TextRenderer.MeasureText(value, bodyFont, new Size(inner, int.MaxValue), WrapFlags).Height;
        Height = Math.Max(Px(description ? 60 : 76), Px(12) + captionHeight + Px(8) + bodyHeight + Px(12));
        return Height;
    }

    protected override void OnPaintBackground(PaintEventArgs e) =>
        e.Graphics.Clear(Parent?.BackColor ?? BackColor);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 3 || Height < 3) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = ClientRectangle;
        using var shape = RoundedShape.Create(rect, Px(9));
        using var fill = new SolidBrush(dark ? Color.FromArgb(43, 51, 60) : Color.FromArgb(250, 252, 254));
        using var edge = new Pen(dark ? Color.FromArgb(61, 73, 84) : Color.FromArgb(210, 221, 230));
        e.Graphics.FillPath(fill, shape);
        e.Graphics.DrawPath(edge, shape);
        int pad = Px(12), inner = Math.Max(1, Width - pad * 2);
        using var labelFont = CaptionFont();
        using var bodyFont = ValueFont();
        var text = caption.ToUpperInvariant();
        int labelWidth = Math.Max(1, inner - Px(10));
        int labelHeight = TextRenderer.MeasureText(text, labelFont, new Size(labelWidth, int.MaxValue), WrapFlags).Height;
        using var marker = new SolidBrush(accent);
        e.Graphics.FillRectangle(marker, pad, pad + Px(2), Px(3), Math.Max(Px(6), labelHeight - Px(4)));
        TextRenderer.DrawText(e.Graphics, text, labelFont, new Rectangle(pad + Px(10), pad, labelWidth, labelHeight),
            dark ? Color.FromArgb(167, 185, 199) : Color.FromArgb(73, 94, 109), WrapFlags);
        int top = pad + labelHeight + Px(8);
        if (tags.Length > 0) DrawOrMeasureTags(e.Graphics, bodyFont, pad, top, inner);
        else
        {
            bool highlight = caption.Equals("Platform", StringComparison.OrdinalIgnoreCase) ||
                caption.Equals("Local library", StringComparison.OrdinalIgnoreCase) ||
                caption.Equals("Installed version", StringComparison.OrdinalIgnoreCase) ||
                caption.Equals("Latest update", StringComparison.OrdinalIgnoreCase);
            TextRenderer.DrawText(e.Graphics, value, bodyFont, new Rectangle(pad, top, inner, Math.Max(1, Height - top - pad)),
                highlight ? accent : dark ? Color.FromArgb(233, 238, 243) : Color.FromArgb(35, 48, 60), WrapFlags);
        }
    }
}

static class RoundedShape
{
    public static GraphicsPath Create(Rectangle rect, int radius)
    {
        int d = Math.Max(2, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height) - 1));
        var path = new GraphicsPath();
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d - 1, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d - 1, rect.Bottom - d - 1, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d - 1, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

// Native SplitContainer resizing, with a visible handle on the joined
// workspace instead of separate cards and gutters.
sealed class WorkspaceSplitter : SplitContainer
{
    public WorkspaceSplitter()
    {
        Orientation = Orientation.Vertical;
        FixedPanel = FixedPanel.None;
        IsSplitterFixed = false;
        BorderStyle = BorderStyle.None;
        SplitterIncrement = 1;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        SplitterMoved += (_, _) => Invalidate();
        Resize += (_, _) => Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Rectangle bar = SplitterRectangle;
        if (bar.Width < 2 || bar.Height < 12) return;
        using var grip = new SolidBrush(ForeColor);
        int dot = Math.Max(2, (int)Math.Round(2 * DeviceDpi / 96.0));
        int x = bar.Left + (bar.Width - dot) / 2;
        int y = bar.Top + (bar.Height - dot) / 2;
        for (int i = -2; i <= 2; i++)
            e.Graphics.FillEllipse(grip, x, y + i * (dot + 3), dot, dot);
    }
}

sealed class RoundedListBox : ListBox
{
    bool joined;
    int wheelRemainder;

    // Retain the native list, selection, keyboard navigation and drag/drop,
    // but never allocate a visible scrollbar gutter.
    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_VSCROLL = 0x00200000;
            const int WS_HSCROLL = 0x00100000;
            var cp = base.CreateParams;
            cp.Style &= ~(WS_VSCROLL | WS_HSCROLL);
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_MOUSEWHEEL = 0x020A;
        if (m.Msg == WM_MOUSEWHEEL)
        {
            // Scroll by native item index without changing selection.
            // Accumulate fractional wheel notches for high-resolution mice.
            int delta = unchecked((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
            wheelRemainder += delta;
            int notches = wheelRemainder / 120;
            wheelRemainder %= 120;
            if (notches != 0 && Items.Count > 0)
            {
                int visible = Math.Max(1, ClientSize.Height / Math.Max(1, ItemHeight));
                int lines = SystemInformation.MouseWheelScrollLines;
                if (lines < 0) lines = visible;
                TopIndex = Math.Clamp(TopIndex - notches * lines, 0, Math.Max(0, Items.Count - visible));
            }
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    internal void JoinWorkspace()
    {
        joined = true;
        UpdateRegion();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateRegion();
    }

    void UpdateRegion()
    {
        if (Width < 2 || Height < 2) return;
        var previous = Region;
        if (joined) Region = null;
        else
        {
            using var path = RoundedShape.Create(ClientRectangle, 14);
            Region = new Region(path);
        }
        previous?.Dispose();
    }
}
