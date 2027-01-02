using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace SLMDesktopConnector;

sealed class PushReceiver : UserControl
{
    record PushItem(string Id, string FileId, string Url, string Game, string TitleId,
        string Kind, int Version, long Size, string Format, string Name, string From, string? Action, string? Console = null);
    record PushBatch(PushItem[] Items);

    readonly Uri origin;
    readonly string key;
    readonly string? emulatorPath, switch2EmulatorPath;
    readonly Func<string, bool?>? catalogPlatform;
    readonly string switchFolder, switch2Folder;
    readonly ComboBox route = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None };
    readonly ProgressBar transferProgress = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 1000, Height = 20 };
    readonly Label transferStatus = new() { AutoSize = true, Text = "Waiting to start" };
    readonly RoundedButton start = new() { Text = "Start receiving", AutoSize = true };
    readonly RoundedButton stop = new() { Text = "Stop transfer", AutoSize = true, Enabled = false };
    readonly RoundedButton closeButton = new() { Text = "Close", AutoSize = true };
    public event EventHandler? CloseRequested;
    public bool IsTransferring => transferCancellation != null;
    public event EventHandler? FileSaved;
    readonly Color windowColor, textColor, inputColor, buttonColor, panelColor;
    CancellationTokenSource? running;
    CancellationTokenSource? transferCancellation;
    bool closing;

    public PushReceiver(string server, string consoleKey, string initialFolder, bool dark, string? emulatorPath = null, string? switch2Folder = null, string? switch2EmulatorPath = null, Func<string, bool?>? catalogPlatform = null)
    {
        if (!Uri.TryCreate(server, UriKind.Absolute, out var address) ||
            (address.Scheme != "http" && address.Scheme != "https") || address.UserInfo.Length != 0)
            throw new ArgumentException("Enter a valid SLM server address.");
        origin = new Uri(address.GetLeftPart(UriPartial.Authority) + "/");
        key = consoleKey.Trim();
        this.emulatorPath = emulatorPath;
        this.switch2EmulatorPath = switch2EmulatorPath;
        this.catalogPlatform = catalogPlatform;
        switchFolder = initialFolder.Trim();
        this.switch2Folder = (switch2Folder ?? "").Trim();
        windowColor = dark ? Color.FromArgb(48, 53, 59) : SystemColors.Control;
        textColor = dark ? Color.FromArgb(211, 215, 220) : SystemColors.ControlText;
        inputColor = dark ? Color.FromArgb(89, 100, 109) : Color.White;
        buttonColor = dark ? Color.FromArgb(76, 89, 101) : Color.FromArgb(216, 226, 234);
        panelColor = dark ? Color.FromArgb(25, 29, 34) : Color.FromArgb(239, 241, 244);
        Dock = DockStyle.Fill;
        BackColor = windowColor;
        ForeColor = textColor;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        var routePanel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        routePanel.Controls.Add(new Label { Text = "SLM receiver · Destination", AutoSize = true });
        route.Items.AddRange(new object[] { "Auto platform", "Switch 2 fallback", "Switch 1 fallback" });
        route.SelectedIndex = 0;
        routePanel.Controls.Add(route);
        layout.Controls.Add(routePanel, 0, 0);
        var surface = new RoundedSurface { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = panelColor, Margin = new Padding(3, 8, 3, 8) };
        log.BackColor = panelColor;
        log.ForeColor = textColor;
        surface.Controls.Add(log);
        layout.Controls.Add(surface, 0, 1);
        var progressPanel = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 2 };
        progressPanel.Controls.Add(transferStatus, 0, 0);
        progressPanel.Controls.Add(transferProgress, 0, 1);
        layout.Controls.Add(progressPanel, 0, 2);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        actions.Controls.AddRange(new Control[] { start, stop, closeButton });
        layout.Controls.Add(actions, 0, 3);
        void Style(Control c)
        {
            c.ForeColor = textColor;
            if (Equals(c.Tag, "inputSurface"))
            {
                c.BackColor = inputColor;
                foreach (Control child in c.Controls) { child.BackColor = inputColor; child.ForeColor = dark ? Color.FromArgb(235, 238, 241) : SystemColors.WindowText; }
                return;
            }
            if (c is RoundedButton) { c.BackColor = buttonColor; return; }
            if (c == surface || c == log) return;
            c.BackColor = windowColor;
            foreach (Control child in c.Controls) Style(child);
        }
        Style(layout);
        foreach (var button in new[] { start, stop, closeButton })
        {
            button.AutoSize = false;
            button.Size = new Size((int)Math.Round(146 * DeviceDpi / 96.0), UiMetrics.ControlHeight(DeviceDpi));
        }
        start.Click += async (_, _) => await RunReceiver();
        stop.Click += (_, _) => {
            if (transferCancellation == null) return;
            stop.Enabled = false;
            transferStatus.Text = "Cancelling transfer...";
            transferCancellation.Cancel();
        };
        closeButton.Click += (_, _) => {
            if (IsTransferring) return;
            closing = true;
            running?.Cancel();
            CloseRequested?.Invoke(this, EventArgs.Empty);
        };
        Log("Listening uses the game folder configured in the main window.");
    }

    public Task StartListening() => RunReceiver();

    protected override void Dispose(bool disposing)
    {
        if (disposing) { closing = true; running?.Cancel(); }
        base.Dispose(disposing);
    }

    void Log(string message)
    {
        if (!closing && !IsDisposed) log.AppendText($"{DateTime.Now:HH:mm:ss}  {message}{Environment.NewLine}");
    }

    static Uri FileUri(Uri origin, PushItem item)
    {
        if (!Regex.IsMatch(item.Id ?? "", "^[0-9a-f]{32}$") ||
            !Regex.IsMatch(item.FileId ?? "", "^[0-9a-f]{16}$") ||
            item.Kind is not ("game" or "update" or "dlc") ||
            !ConnectorRules.SupportedFormat(item.Format?.ToLowerInvariant() ?? "") || item.Size <= 0 ||
            !Uri.TryCreate(origin, item.Url, out var uri) || uri.Scheme != origin.Scheme ||
            uri.Authority != origin.Authority || uri.UserInfo.Length != 0 ||
            !(uri.AbsolutePath.StartsWith("/install/f/", StringComparison.Ordinal) ||
              uri.AbsolutePath.StartsWith("/install/c/", StringComparison.Ordinal)))
            throw new InvalidDataException("Unsupported or invalid file request.");
        return uri;
    }

    static string FileName(Uri uri, PushItem item)
    {
        // DLC display names may omit the extension. The URL carries the server's filename.
        string name = Uri.UnescapeDataString(uri.Segments.Last());
        if (name.Length == 0 || name != Path.GetFileName(name) || name.Contains('/') || name.Contains('\\') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name.EndsWith(' ') ||
            !string.Equals(Path.GetExtension(name), "." + item.Format, StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase))
            throw new InvalidDataException("Unsafe or unsupported destination filename.");
        return name;
    }

    static string GameFolder(string? game, string? titleId)
    {
        string fallback = Regex.IsMatch(titleId ?? "", "^[0-9a-fA-F]{16}$") ? titleId! : "Unknown game";
        string name = Regex.Replace(game ?? "", @"[<>:""/\\|?*\x00-\x1F]", "_").Trim().TrimEnd('.', ' ');
        if (name.Length == 0 || name == "." || name == "..") name = fallback;
        if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase)) name = "_" + name;
        if (name.Length > 120) name = name[..120].TrimEnd('.', ' ');
        return name;
    }

    void SetProgress(string name, long total, long expected, double seconds)
    {
        double rate = total / Math.Max(seconds, 0.001);
        transferProgress.Value = (int)Math.Clamp(total * 1000.0 / expected, 0, 1000);
        transferStatus.Text = $"{name}  |  {total / 1048576.0:N1} / {expected / 1048576.0:N1} MiB  |  {transferProgress.Value / 10.0:N1}%  |  {rate / 1048576:N1} MiB/s";
    }

    async Task RunReceiver()
    {
        if (running != null) return;
        if (!Directory.Exists(switchFolder) && !Directory.Exists(switch2Folder))
        { Log("Configure at least one existing game folder first."); return; }
        var cancellation = new CancellationTokenSource();
        running = cancellation;
        var ct = cancellation.Token;
        start.Enabled = false;
        stop.Enabled = false;
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
            Log("Listening for SLM requests.");
            transferStatus.Text = "Listening for SLM requests";
            while (!ct.IsCancellationRequested)
            {
                using var pollTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                pollTimeout.CancelAfter(TimeSpan.FromSeconds(45));
                using var response = await client.GetAsync(new Uri(origin, "/install/push/wait?timeout=25"), pollTimeout.Token);
                if (response.StatusCode == HttpStatusCode.NoContent) continue;
                if (!response.IsSuccessStatusCode)
                {
                    // SLM returns a plain-text reason for a denied console request.
                    using var errorStream = await response.Content.ReadAsStreamAsync(ct);
                    byte[] buffer = new byte[512];
                    int count = await errorStream.ReadAsync(buffer.AsMemory(), ct);
                    string reason = System.Text.Encoding.UTF8.GetString(buffer, 0, count).Trim().Replace(key, "[redacted]");
                    string hint = reason.Contains("only the key of a console", StringComparison.OrdinalIgnoreCase)
                        ? " Enter the Console-role key in Console setup, then reopen the receiver."
                        : reason.Contains("local network", StringComparison.OrdinalIgnoreCase)
                            ? " Check SLM network-install access and the server address."
                            : "";
                    throw new HttpRequestException($"SLM HTTP {(int)response.StatusCode}: {reason}.{hint}");
                }
                var batch = await response.Content.ReadFromJsonAsync<PushBatch>(cancellationToken: ct);
                foreach (var item in batch?.Items ?? Array.Empty<PushItem>())
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(item.Id) || !Regex.IsMatch(item.Id, "^[0-9a-f]{32}$")) continue;
                    bool? platform = ConnectorRules.ResolvePlatform(item.Console, null)
                        ?? catalogPlatform?.Invoke(item.TitleId ?? "")
                        ?? ConnectorRules.ResolvePlatform(null, item.TitleId)
                        ?? (route.SelectedIndex switch { 1 => (bool?)true, 2 => false, _ => null });
                    string folder = "";
                    Uri? fileUri = null;
                    string? name = null;
                    bool accept = false;
                    if (string.IsNullOrEmpty(item.Action))
                    {
                        try
                        {
                            folder = ConnectorRules.GameDestination(platform, switchFolder, switch2Folder);
                            fileUri = FileUri(origin, item);
                            name = FileName(fileUri, item);
                            string gameDirectory = Path.Combine(folder, GameFolder(item.Game, item.TitleId));
                            if (File.Exists(Path.Combine(gameDirectory, Path.ChangeExtension(name, PlayableFiles.NativeFormat(item.Format))))) Log("Already exists, skipping: " + name);
                            else
                                accept = MessageBox.Show(this, $"Receive {name}?\n\n{item.Size:N0} bytes\nDestination: {gameDirectory}",
                                    "SLM file request", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                        }
                        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException) { Log(ex.Message); }
                    }
                    else Log("Unsupported action declined: " + item.Action);
                    using var answer = await client.PostAsJsonAsync(new Uri(origin, "/install/push/answer"),
                        new { id = item.Id, accepted = accept }, ct);
                    answer.EnsureSuccessStatusCode();
                    if (!accept || fileUri == null || name == null) { Log("Request declined."); continue; }
                    string gameFolder = Path.Combine(folder, GameFolder(item.Game, item.TitleId));
                    string target = Path.Combine(gameFolder, Path.ChangeExtension(name, PlayableFiles.NativeFormat(item.Format)));
                    string temp = Path.Combine(gameFolder, "." + Guid.NewGuid().ToString("N") + ".partial");
                    using var copyCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    transferCancellation = copyCancellation;
                    stop.Enabled = true;
                    closeButton.Enabled = false;
                    var copyToken = copyCancellation.Token;
                    try
                    {
                        Directory.CreateDirectory(gameFolder);
                        transferProgress.Value = 0;
                        transferStatus.Text = "Starting " + name;
                        Log("Receiving " + name + " → " + gameFolder);
                        using var download = await client.GetAsync(fileUri, HttpCompletionOption.ResponseHeadersRead, copyToken);
                        download.EnsureSuccessStatusCode();
                        using var input = await download.Content.ReadAsStreamAsync(copyToken);
                        long total = 0;
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        long lastUpdate = 0;
                        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                        {
                            byte[] buffer = new byte[81920];
                            int count;
                            while ((count = await input.ReadAsync(buffer.AsMemory(), copyToken)) > 0)
                            {
                                total += count;
                                if (total > item.Size) throw new InvalidDataException("Received more bytes than expected.");
                                await output.WriteAsync(buffer.AsMemory(0, count), copyToken);
                                if (watch.ElapsedMilliseconds - lastUpdate >= 200)
                                { SetProgress(name, total, item.Size, watch.Elapsed.TotalSeconds); lastUpdate = watch.ElapsedMilliseconds; }
                            }
                        }
                        if (total != item.Size) throw new InvalidDataException($"Size mismatch: received {total:N0} of {item.Size:N0} bytes.");
                        copyToken.ThrowIfCancellationRequested();
                        await PlayableFiles.SaveAsync(temp, target, item.Format,
                            message => { transferStatus.Text = message; transferProgress.Value = 0; }, copyToken, platform == true ? switch2EmulatorPath : emulatorPath);
                        transferProgress.Value = 1000;
                        transferStatus.Text = "Copy complete: " + target;
                        Log("Saved " + target);
                        FileSaved?.Invoke(this, EventArgs.Empty);
                    }
                    catch (OperationCanceledException) when (copyCancellation.IsCancellationRequested)
                    {
                        transferProgress.Value = 0;
                        transferStatus.Text = "Transfer cancelled: " + name;
                        Log("Transfer cancelled: " + name);
                    }
                    catch (Exception ex)
                    { transferStatus.Text = "Transfer failed: " + name; Log("Transfer failed: " + ex.Message); }
                    finally
                    {
                        try { if (File.Exists(temp)) File.Delete(temp); }
                        catch (Exception ex) { Log("Could not remove partial file: " + ex.Message); }
                        transferCancellation = null;
                        stop.Enabled = false;
                        closeButton.Enabled = true;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (OperationCanceledException) { transferStatus.Text = "SLM polling timed out. Start receiving to reconnect."; Log("SLM polling timed out."); }
        catch (Exception ex) { transferStatus.Text = "Connection stopped: " + ex.Message; Log("Connection stopped: " + ex.Message); }
        finally
        {
            running = null;
            cancellation.Dispose();
            if (!closing && !IsDisposed)
            { start.Enabled = true; stop.Enabled = false; }
        }
    }
}
