using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace SLMDesktopConnector;

sealed class ConsoleInventory : UserControl
{
    readonly string server;
    readonly string consoleKey;
    readonly string folder;
    readonly TextBox preview = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None };
    readonly RoundedButton report = new() { Text = "Update SLM inventory", AutoSize = false, Enabled = false };
    readonly RoundedButton scan = new() { Text = "Scan local games", AutoSize = false };
    readonly RoundedButton closePanel = new() { Text = "Close panel", AutoSize = false };
    readonly Label status = new() { AutoSize = true };
    readonly List<InventoryItem> items = new();
    record InventoryItem(string titleId, string type, int version);
    public event EventHandler? CloseRequested;

    public ConsoleInventory(string serverAddress, string initialFolder, bool dark, string key)
    {
        server = serverAddress.Trim().TrimEnd('/');
        consoleKey = key.Trim();
        folder = initialFolder.Trim();
        Dock = DockStyle.Fill;
        BackColor = dark ? Color.FromArgb(48, 53, 59) : SystemColors.Control;
        ForeColor = dark ? Color.FromArgb(211, 215, 220) : SystemColors.ControlText;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "Review local games before updating the SLM inventory for this console.", AutoSize = true }, 0, 0);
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
        items.Clear();
        report.Enabled = false;
        try
        {
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Select an existing game folder.");
            var lines = new List<string>();
            var skippedFiles = new List<string>();
            var seen = new HashSet<(string, string, int)>();
            int skipped = 0;
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false };
            foreach (var path in Directory.EnumerateFiles(folder, "*", options))
            {
                if (!new[] { ".nsp", ".nsz", ".xci", ".xcz" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileName(path);
                var idMatch = Regex.Match(name, @"\[([0-9a-fA-F]{16})\]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                var versionMatch = Regex.Match(name, @"\[v(\d+)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                if (!idMatch.Success) { skipped++; skippedFiles.Add($"{name} — missing bracketed 16-digit title ID"); continue; }
                string id = idMatch.Groups[1].Value.ToUpperInvariant();
                string type;
                if (id.EndsWith("000", StringComparison.Ordinal)) type = "game";
                else if (id.EndsWith("800", StringComparison.Ordinal)) type = "update";
                else type = "dlc";
                int version = 0;
                if (versionMatch.Success && !int.TryParse(versionMatch.Groups[1].Value, out version)) { skipped++; skippedFiles.Add($"{name} — invalid version number"); continue; }
                if (type != "game" && !versionMatch.Success) { skipped++; skippedFiles.Add($"{name} — missing bracketed numeric version"); continue; }
                if (!seen.Add((id, type, version))) continue;
                items.Add(new InventoryItem(id, type, version));
                lines.Add($"{id}  {type}  v{version}  {name}");
                if (items.Count > 5000) throw new InvalidOperationException("SLM accepts at most 5,000 inventory entries per report.");
            }
            if (skippedFiles.Count > 0)
            {
                lines.Add("");
                lines.Add("SKIPPED FILES");
                lines.AddRange(skippedFiles);
            }
            preview.Text = string.Join(Environment.NewLine, lines);
            status.Text = $"{items.Count:N0} entries recognized; {skipped:N0} files skipped. Review before reporting.";
            report.Enabled = items.Count > 0 && skipped == 0;
            if (skipped > 0) status.Text += " Reporting blocked until unrecognized files are resolved.";
        }
        catch (Exception ex) { items.Clear(); preview.Clear(); status.Text = ex.Message; }
    }

    async Task Report()
    {
        if (items.Count == 0 || string.IsNullOrWhiteSpace(consoleKey)) { status.Text = "Enter the console key and scan first."; return; }
        if (!Uri.TryCreate(server, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") || uri.UserInfo.Length != 0)
        { status.Text = "Invalid SLM server address."; return; }
        if (MessageBox.Show(this, "Replace this console's SLM inventory with the games, updates, and DLC found in the configured game folder?\n\nTitles are identified from file names. Verify the list is complete. Your local files will remain unchanged.",
            "Update SLM inventory", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        report.Enabled = scan.Enabled = false;
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(uri, "/install/inventory"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", consoleKey);
            request.Content = JsonContent.Create(new { items });
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode) { status.Text = $"SLM rejected the report (HTTP {(int)response.StatusCode})."; return; }
            status.Text = "SLM accepted the inventory report.";

        }
        catch (Exception ex) { status.Text = "Report failed: " + ex.Message; }
        finally { scan.Enabled = true; report.Enabled = items.Count > 0; }
    }
}
