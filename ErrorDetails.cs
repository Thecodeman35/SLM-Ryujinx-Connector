namespace SLMDesktopConnector;

static class ErrorDetails
{
    public static void Show(IWin32Window owner, string message)
    {
        using var dialog = new Form
        {
            Text = "Download error details",
            StartPosition = FormStartPosition.CenterParent,
            Size = new Size(680, 310),
            MinimumSize = new Size(420, 220),
            MinimizeBox = false,
            MaximizeBox = true,
            ShowInTaskbar = false
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        dialog.Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "Select the text to copy it, or use Copy error.", AutoSize = true }, 0, 0);
        var details = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Both, WordWrap = false, Text = message,
            Margin = new Padding(0, 8, 0, 8)
        };
        layout.Controls.Add(details, 0, 1);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.OK };
        var copy = new Button { Text = "Copy error", AutoSize = true };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(details.Text); copy.Text = "Copied"; }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Text = "Copy failed — retry"; }
        };
        buttons.Controls.Add(close);
        buttons.Controls.Add(copy);
        layout.Controls.Add(buttons, 0, 2);
        dialog.AcceptButton = close;
        dialog.CancelButton = close;
        dialog.ShowDialog(owner);
    }
}
