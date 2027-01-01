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
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => value;
        set { this.value = Math.Clamp(value, 0, 100); Invalidate(); }
    }
    public SoftProgress() { Height = 9; DoubleBuffered = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var track = new SolidBrush(Color.FromArgb(77, 86, 94));
        using var fill = new SolidBrush(Color.FromArgb(118, 160, 183));
        e.Graphics.FillRectangle(track, ClientRectangle);
        if (value > 0) e.Graphics.FillRectangle(fill, 0, 0, ClientSize.Width * value / 100, ClientSize.Height);
    }
}

sealed class RoundedSurface : Panel
{
    public RoundedSurface() { DoubleBuffered = true; }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width < 2 || Height < 2) return;
        using var path = RoundedShape.Create(ClientRectangle, Equals(Tag, "inputSurface") ? UiMetrics.FieldCornerRadius(DeviceDpi) : 14);
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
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

sealed class RoundedListBox : ListBox
{
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width < 2 || Height < 2) return;
        using var path = RoundedShape.Create(ClientRectangle, 14);
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }
}
