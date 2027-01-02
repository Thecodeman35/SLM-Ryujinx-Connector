using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace SLMDesktopConnector;

sealed class ConsoleInventory : UserControl
{
    readonly string server;
    readonly string inventoryKey;
    readonly string switch2Folder, switch1Folder;
    readonly TextBox preview = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None };
    readonly RoundedButton report = new() { Text = "Update SLM inventory", AutoSize = false, Enabled = false };
    readonly RoundedButton scan = new() { Text = "Scan local games", AutoSize = false };
    readonly RoundedButton closePanel = new() { Text = "Close panel", AutoSize = false };
    readonly Label status = new() { AutoSize = true };
    InventorySnapshot? snapshot;
    public bool IsReporting { get; private set; }
    public event EventHandler? CloseRequested;

    public ConsoleInventory(string serverAddress, string switch2Folder, string switch1Folder, bool dark, string key)
    {
        server = serverAddress.Trim().TrimEnd('/');
        inventoryKey = key.Trim();
        this.switch2Folder = switch2Folder.Trim();
        this.switch1Folder = switch1Folder.Trim();
        Dock = DockStyle.Fill;
        BackColor = dark ? Color.FromArgb(48, 53, 59) : SystemColors.Control;
        ForeColor = dark ? Color.FromArgb(211, 215, 220) : SystemColors.ControlText;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        var header = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        header.Controls.Add(new Label { Text = "PC inventory — Switch 2 + Switch 1 (one console key)", AutoSize = true });
        layout.Controls.Add(header, 0, 0);
        preview.BackColor = dark ? Color.FromArgb(25, 29, 34) : Color.White;
        preview.ForeColor = ForeColor;
        layout.Controls.Add(preview, 0, 1);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        foreach (var button in new[] { scan, report, closePanel })
        {
            button.Size = new Size((int)Math.Round(190 * DeviceDpi / 96.0), UiMetrics.ControlHeight(DeviceDpi));
            button.BackColor = dark ? Color.FromArgb(76, 89, 101) : Color.FromArgb(216, 226, 234);
            button.ForeColor = ForeColor;
            actions.Controls.Add(button);
        }
        layout.Controls.Add(actions, 0, 2);
        layout.Controls.Add(status, 0, 3);
        scan.Click += (_, _) => Scan();
        report.Click += async (_, _) => await Report();
        closePanel.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        Scan();
    }

    void Scan()
    {
        snapshot = null;
        report.Enabled = false;
        try
        {
            snapshot = InventoryScanner.Scan(switch2Folder, switch1Folder);
            preview.Text = string.Join(Environment.NewLine, snapshot.Lines);
            status.Text = Summary(snapshot) + ". Review before reporting.";
            if (snapshot.Skipped > 0) status.Text += " Reporting blocked until unrecognized files are resolved.";
            if (snapshot.Items.Count == 0) status.Text += " Empty inventory will not be submitted.";
            report.Enabled = snapshot.CanReport && !string.IsNullOrWhiteSpace(inventoryKey);
        }
        catch (Exception ex) { snapshot = null; preview.Clear(); status.Text = ex.Message; }
    }

    static string Summary(InventorySnapshot value) =>
        $"Switch 2: {value.Switch2Count:N0} | Switch 1: {value.Switch1Count:N0} | Total: {value.Items.Count:N0} | Skipped: {value.Skipped:N0}";

    async Task Report()
    {
        var current = snapshot;
        if (IsReporting || current == null || !current.CanReport || string.IsNullOrWhiteSpace(inventoryKey))
        { status.Text = "Scan both libraries and use the existing PC console key first."; return; }
        if (!Uri.TryCreate(server, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") || uri.UserInfo.Length != 0)
        { status.Text = "Invalid SLM server address."; return; }
        // Refuse a partial/stale scan if either root changed between review and submission.
        try
        {
            var fresh = InventoryScanner.Scan(switch2Folder, switch1Folder);
            if (!fresh.CanReport || fresh.Switch2Count != current.Switch2Count || fresh.Switch1Count != current.Switch1Count ||
                !fresh.Items.ToHashSet().SetEquals(current.Items))
            { Scan(); status.Text += " Inventory changed; review again before updating."; return; }
        }
        catch (Exception ex) { snapshot = null; report.Enabled = false; status.Text = ex.Message; return; }
        string emptyWarning = current.Switch2Count == 0 || current.Switch1Count == 0 ? "\n\nWARNING: one platform has zero recognized entries. Its previously reported entries will be removed." : "";
        if (MessageBox.Show(this, $"Replace the entire inventory for this PC console key with the reviewed Switch 2 AND Switch 1 entries?\n\n{Summary(current)}{emptyWarning}\n\nEnsure this is the PC connector's own key, not a physical console key. Both configured game folders were scanned. Local files are not changed.",
            "Update PC inventory in SLM", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        IsReporting = true;
        report.Enabled = scan.Enabled = closePanel.Enabled = false;
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(uri, "/install/inventory"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", inventoryKey);
            request.Content = JsonContent.Create(new { items = current.Items });
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode) { status.Text = $"SLM rejected the report (HTTP {(int)response.StatusCode})."; return; }
            status.Text = "SLM accepted the combined PC inventory. " + Summary(current);

        }
        catch (Exception ex) { status.Text = "Report failed: " + ex.Message; }
        finally { IsReporting = false; scan.Enabled = closePanel.Enabled = true; report.Enabled = snapshot?.CanReport == true; }
    }
}
