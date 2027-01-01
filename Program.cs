using System.Net.Http.Headers;
using System.Text.Json;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;

namespace SLMDesktopConnector;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

record Game(string Id, string Name, JsonObject Data)
{
    public override string ToString() => string.IsNullOrEmpty(Id) ? Name : $"{Name}  [{Id}]";
}

sealed class ArtworkBox : PictureBox
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Image == null) { base.OnPaint(e); return; }
        float scale = Math.Max((float)ClientSize.Width / Image.Width, (float)ClientSize.Height / Image.Height);
        int w = (int)(Image.Width * scale), h = (int)(Image.Height * scale);
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(Image, (ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
    }
}

sealed class MainForm : Form
{
    readonly RoundedButton themeButton = new() { Text = "Dark mode", AutoSize = true };
    readonly CheckBox showUpdates = new() { Text = "Show updates", Checked = true, AutoSize = true };
    readonly CheckBox showDlc = new() { Text = "Show DLC", Checked = true, AutoSize = true };
    readonly RoundedButton languageButton = new() { Text = "Languages", AutoSize = true };
    readonly ContextMenuStrip languageMenu = new();
    readonly Dictionary<string, ToolStripMenuItem> languageItems = new();
    readonly Dictionary<string, HashSet<string>> languageCache = new();
    HashSet<string>? languageMatches;
    CancellationTokenSource? languageOperation;
    bool changingLanguages;
    readonly System.Windows.Forms.Timer scrollTimer = new() { Interval = 40 };
    Label? descriptionLabel;
    ScreenshotGallery? gallery;
    long scrollStarts;
    bool manualScroll;
    static readonly Color WindowGray = Color.FromArgb(48, 53, 59);
    static readonly Color ListGray = Color.FromArgb(66, 72, 79);
    static readonly Color DetailGray = Color.FromArgb(25, 29, 34);
    static readonly Color CardGray = Color.FromArgb(70, 76, 83);
    static readonly Color SoftText = Color.FromArgb(211, 215, 220);
    bool dark;
    readonly TextBox server = new() { Text = "http://localhost:3000", Width = 520 };
    readonly RoundedButton launchSlm = new() { Text = "Open SLM", AutoSize = true };
    readonly RoundedButton openGamesFolder = new() { Text = "Open games folder", AutoSize = true };
    readonly RoundedButton openRyujinxFolder = new() { Text = "Open Ryujinx folder", AutoSize = true };
    readonly TextBox key = new() { UseSystemPasswordChar = true, Width = 520 };
    readonly CheckBox remember = new() { Text = "Remember API key on this PC", Checked = true, AutoSize = true };
    readonly RoundedButton forget = new() { Text = "Forget API key", AutoSize = true };
    readonly TextBox consoleKey = new() { UseSystemPasswordChar = true, Width = 520 };
    readonly CheckBox rememberConsole = new() { Text = "Remember console key on this PC", Checked = true, AutoSize = true };
    readonly RoundedButton receiveConsole = new() { Text = "Receive from SLM", AutoSize = true };
    readonly RoundedButton inventoryConsole = new() { Text = "Scan local games", AutoSize = true };
    readonly RoundedButton forgetConsole = new() { Text = "Forget SLM key", AutoSize = true };
    readonly TextBox search = new() { Width = 480, PlaceholderText = "Search name or title ID" };
    readonly TextBox folder = new() { Width = 320, Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SLMDesktopConnector", "Downloads") };
    readonly TextBox emulator = new() { Width = 320, Text = "" };
    readonly RoundedListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly RoundedListBox localList = new() { Dock = DockStyle.Fill, IntegralHeight = false, AllowDrop = true };
    readonly RoundedButton playLocal = new() { Text = "Play game", AutoSize = true, Enabled = false };
    readonly RoundedButton deleteLocal = new() { Text = "Delete", AutoSize = true, Enabled = false };
    Dictionary<string, List<string>> localBasePaths = new(StringComparer.OrdinalIgnoreCase);
    bool deletingLocal;
    bool showingLocal;
    bool refreshingLocalSelection;
    Game? lastDisplayed;
    Game? DisplayedGame => showingLocal ? localList.SelectedItem as Game : list.SelectedItem as Game;
    readonly Label localHeading = new() { Text = "Local games", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    CancellationTokenSource? localScan;
    readonly System.Windows.Forms.Timer localScanDelay = new() { Interval = 700 };
    readonly ArtworkBox banner = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(32, 32, 32) };
    readonly PictureBox cover = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(28, 35, 43) };
    readonly RoundedSurface viewport = new() { Dock = DockStyle.Fill, Padding = new Padding(0) };
    readonly FlowLayoutPanel cards = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(8) };
    readonly TreeView metadata = new() { Dock = DockStyle.Fill, HideSelection = false };
    readonly Label gameHeading = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold) };
    CancellationTokenSource? artworkSelection;
    CancellationTokenSource? pageSelection;
    readonly Dictionary<string, GamePage> pageCache = new();
    record GamePage(Dictionary<string, string> Facts, string? Description, List<string> Screenshots, string? Publisher);
    readonly Label details = new() { AutoSize = true, MaximumSize = new Size(820, 0) };
    readonly TextBox status = new() { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        Width = 800, Height = 44, BorderStyle = BorderStyle.None, TabStop = true };
    readonly SoftProgress progress = new() { Width = 500 };
    readonly RoundedButton connect = new() { Text = "Load catalog", AutoSize = true };
    readonly RoundedButton download = new() { Text = "Download game", AutoSize = true };
    readonly ComboBox downloadMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 195 };
    static readonly string[] DownloadModes = { "Base game", "Game + latest update", "Game + DLC", "All files" };
    readonly RoundedButton update = new() { Text = "Download latest update", AutoSize = true };
    readonly RoundedButton bundle = new() { Text = "Download full ZIP", AutoSize = true };
    readonly RoundedButton cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    readonly RoundedButton launch = new() { Text = "Open Ryujinx", AutoSize = true };
    readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    readonly Dictionary<string, Bitmap?> artwork = new();
    readonly HashSet<string> pendingArtwork = new();
    readonly Queue<string> artworkOrder = new();
    readonly SemaphoreSlim imageSlots = new(4);
    List<Game> games = new();
    Uri? origin;
    string token = "";
    string credentialServer = "";
    CancellationTokenSource? operation;

    public MainForm()
    {
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = 82;
        list.DrawItem += DrawGame;
        Text = "SLM Ryujinx Connector — build 43";
        Width = 1200; Height = 820; MinimumSize = new Size(850, 600);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1, Padding = new Padding(12) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);
        var inlinePanel = new Panel { Dock = DockStyle.Fill, Visible = false, Margin = new Padding(0, 4, 0, 4) };
        root.Controls.Add(inlinePanel, 0, 3);
        Control? activePanel = null;
        void HideInline()
        {
            if (activePanel is PushReceiver receiver && receiver.IsTransferring)
            { status.Text = "Stop the active transfer before closing the receiver."; return; }
            var old = activePanel;
            activePanel = null;
            inlinePanel.Controls.Clear();
            old?.Dispose();
            inlinePanel.Visible = false;
            root.RowStyles[3].Height = 0;
        }
        void ShowInline(Control control)
        {
            HideInline();
            if (activePanel != null) { control.Dispose(); return; }
            activePanel = control;
            control.Dock = DockStyle.Fill;
            inlinePanel.Controls.Add(control);
            root.RowStyles[3].Height = (int)Math.Round(225 * DeviceDpi / 96.0);
            inlinePanel.Visible = true;
        }
        FormClosing += (_, e) => {
            if (activePanel is PushReceiver receiver && receiver.IsTransferring)
            { e.Cancel = true; status.Text = "Stop the active transfer before closing the connector."; }
        };
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var settings = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 8, Margin = Padding.Empty };
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 8; i++) settings.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        void AddField(int row, string label, TextBox input, params Control[] buttons)
        {
            var caption = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(5, 0, (int)Math.Round(14 * DeviceDpi / 96.0), 0) };
            settings.Controls.Add(caption, 0, row);
            var surface = InputSurface(input);
            surface.Dock = DockStyle.Fill;
            settings.Controls.Add(surface, 1, row);
            if (buttons.Length > 0)
            {
                var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
                actions.Controls.AddRange(buttons);
                settings.Controls.Add(actions, 2, row);
            }
        }
        AddField(0, "SLM server", server, launchSlm);
        AddField(1, "API Read-only key", key, forget, connect);
        settings.Controls.Add(remember, 1, 2);
        AddField(3, "SLM console key", consoleKey, forgetConsole, receiveConsole);
        settings.Controls.Add(rememberConsole, 1, 4);
        AddField(5, "Game folder", folder, inventoryConsole, openGamesFolder);
        AddField(6, "Ryujinx executable", emulator, launch, openRyujinxFolder);
        AddField(7, "Search", search);
        header.Controls.Add(settings, 0, 0);
        var right = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(12, 0, 0, 0) };
        right.Controls.Add(themeButton);
        header.Controls.Add(right, 1, 0);
        root.Controls.Add(header, 0, 0);
        var filter = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        filter.Controls.AddRange(new Control[] { languageButton, showUpdates, showDlc });
        root.Controls.Add(filter, 0, 1);
        foreach (var (code, name) in new (string, string)[] {
            ("en","English"), ("de","German"), ("es","Spanish"), ("fr","French"), ("it","Italian"),
            ("ja","Japanese"), ("ko","Korean"), ("nl","Dutch"), ("pl","Polish"), ("pt","Portuguese"),
            ("ru","Russian"), ("th","Thai"), ("zh","Chinese"), ("zh-hans","Simplified Chinese"), ("zh-hant","Traditional Chinese") })
        {
            var item = new ToolStripMenuItem(name) { CheckOnClick = true };
            languageItems[code] = item;
            languageMenu.Items.Add(item);
        }
        languageMenu.Items.Insert(0, new ToolStripLabel("Match any checked language"));
        var clearLanguages = new ToolStripMenuItem("Clear language filters");
        clearLanguages.Click += (_, _) => { foreach (var item in languageItems.Values) item.Checked = false; };
        languageMenu.Items.Add(new ToolStripSeparator());
        languageMenu.Items.Add(clearLanguages);
        languageButton.Click += (_, _) => languageMenu.Show(languageButton, new Point(0, languageButton.Height));
        languageMenu.Closing += (_, e) => {
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
        };
        languageMenu.Closed += async (_, _) => {
            if (changingLanguages) return;
            await RefreshLanguageFilter();
        };
        showUpdates.CheckedChanged += (_, _) => ContentFiltersChanged();
        showDlc.CheckedChanged += (_, _) => ContentFiltersChanged();
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1100, 500), SplitterDistance = 700 };
        var browsers = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(700, 500), SplitterDistance = 325 };
        Control BrowserPane(string title, RoundedListBox contents, Label? heading = null, Control? footer = null)
        {
            var pane = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = footer == null ? 2 : 3 };
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            if (footer != null) pane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pane.Controls.Add(heading ?? new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            var surface = new RoundedSurface { Dock = DockStyle.Fill, Padding = Padding.Empty, Tag = "listSurface" };
            surface.Controls.Add(contents);
            pane.Controls.Add(surface, 0, 1);
            if (footer != null) pane.Controls.Add(footer, 0, 2);
            return pane;
        }
        localList.DrawMode = DrawMode.OwnerDrawFixed;
        localList.ItemHeight = list.ItemHeight;
        localList.DrawItem += DrawGame;
        var localActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        localActions.Controls.AddRange(new Control[] { playLocal, deleteLocal });
        browsers.Panel1.Controls.Add(BrowserPane("Local games", localList, localHeading, localActions));
        var localMenu = new ContextMenuStrip();
        var playMenu = new ToolStripMenuItem("Play game");
        var deleteMenu = new ToolStripMenuItem("Delete");
        localMenu.Items.AddRange(new ToolStripItem[] { playMenu, deleteMenu });
        localList.ContextMenuStrip = localMenu;
        void UpdateLocalActions()
        {
            bool selected = localList.SelectedItem is Game;
            playLocal.Enabled = playMenu.Enabled = selected;
            deleteLocal.Enabled = deleteMenu.Enabled = selected && operation == null && !deletingLocal;
        }
        localList.SelectedIndexChanged += (_, _) => {
            UpdateLocalActions();
            if (!refreshingLocalSelection && localList.SelectedItem is Game) SelectDetails(true);
            else if (!refreshingLocalSelection && showingLocal) ShowDetails();
        };
        localList.MouseDown += (_, e) => {
            int clicked = localList.IndexFromPoint(e.Location);
            if (clicked >= 0 && clicked == localList.SelectedIndex) SelectDetails(true);
            if (e.Button != MouseButtons.Right) return;
            localList.SelectedIndex = clicked;
        };
        localMenu.Opening += (_, e) => { UpdateLocalActions(); e.Cancel = localList.SelectedItem is not Game; };
        playLocal.Click += (_, _) => PlayLocalGame();
        playMenu.Click += (_, _) => PlayLocalGame();
        deleteLocal.Click += async (_, _) => await DeleteLocalGame();
        deleteMenu.Click += async (_, _) => await DeleteLocalGame();
        browsers.Panel2.Controls.Add(BrowserPane("SLM catalog", list));
        split.Panel1.Controls.Add(browsers);
        split.Panel1.Padding = new Padding(3);
        split.Panel2.Padding = new Padding(3);
        Point? dragStart = null;
        Game? dragGame = null;
        list.MouseDown += (_, e) => {
            int index = list.IndexFromPoint(e.Location);
            if (index >= 0 && index == list.SelectedIndex) SelectDetails(false);
            dragStart = e.Button == MouseButtons.Left && index >= 0 ? e.Location : null;
            dragGame = index >= 0 ? list.Items[index] as Game : null;
        };
        list.MouseUp += (_, _) => { dragStart = null; dragGame = null; };
        list.MouseMove += (_, e) => {
            if (operation != null || e.Button != MouseButtons.Left || dragStart == null || dragGame == null) return;
            var size = SystemInformation.DragSize;
            var threshold = new Rectangle(dragStart.Value.X - size.Width / 2, dragStart.Value.Y - size.Height / 2, size.Width, size.Height);
            if (threshold.Contains(e.Location)) return;
            var game = dragGame;
            dragStart = null; dragGame = null;
            list.DoDragDrop(new DataObject("SLMDesktopConnector.GameId", game.Id), DragDropEffects.Copy);
        };
        localList.DragEnter += (_, e) => {
            e.Effect = operation == null && e.Data?.GetDataPresent("SLMDesktopConnector.GameId") == true ? DragDropEffects.Copy : DragDropEffects.None;
        };
        localList.DragDrop += (_, e) => {
            if (operation == null && e.Data?.GetData("SLMDesktopConnector.GameId") is string id &&
                games.FirstOrDefault(g => g.Id == id) is Game game)
                BeginInvoke(new Action(() => { _ = DownloadGame(game); }));
        };
        var discoverySurface = new RoundedSurface { Dock = DockStyle.Fill, Padding = new Padding(7), Tag = "detailSurface" };
        var inspector = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(6), Tag = "detailSurface" };
        inspector.RowStyles.Add(new RowStyle(SizeType.Absolute, 245));
        inspector.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        inspector.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var hero = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Tag = "detailSurface" };
        hero.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
        hero.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        hero.Controls.Add(cover, 0, 0);
        hero.Controls.Add(banner, 1, 0);
        inspector.Controls.Add(hero, 0, 0);
        gameHeading.Font = new Font(SystemFonts.DefaultFont.FontFamily, 16, FontStyle.Bold);
        gameHeading.TextAlign = ContentAlignment.MiddleLeft;
        inspector.Controls.Add(gameHeading, 0, 1);
        var pages = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        pages.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        pages.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var pageButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var infoButton = new RoundedButton { Text = "Game information", AutoSize = true };
        var rawButton = new RoundedButton { Text = "All metadata", AutoSize = true };
        pageButtons.Controls.AddRange(new Control[] { infoButton, rawButton });
        var pageArea = new RoundedSurface { Dock = DockStyle.Fill, Padding = new Padding(3), Tag = "detailSurface" };
        pageArea.Controls.Add(metadata);
        viewport.Controls.Add(cards);
        pageArea.Controls.Add(viewport);
        metadata.Visible = false;
        void SwitchPage(bool raw)
        {
            metadata.Visible = raw;
            viewport.Visible = !raw;
            if (raw) StopAutoScroll();
        }
        infoButton.Click += (_, _) => SwitchPage(false);
        rawButton.Click += (_, _) => SwitchPage(true);
        pages.Controls.Add(pageButtons, 0, 0);
        pages.Controls.Add(pageArea, 0, 1);
        inspector.Controls.Add(pages, 0, 2);
        discoverySurface.Controls.Add(inspector);
        split.Panel2.Controls.Add(discoverySurface);
        root.Controls.Add(split, 0, 2);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        actions.Controls.Add(details); actions.SetFlowBreak(details, true);
        actions.Controls.AddRange(new Control[] { downloadMode, download, cancel });
        root.Controls.Add(actions, 0, 4);
        var bottom = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown };
        bottom.Controls.Add(progress); bottom.Controls.Add(status); root.Controls.Add(bottom, 0, 5);
        var saved = Preferences.Load();
        if (saved != null)
        {
            server.Text = saved.Server ?? server.Text;
            folder.Text = saved.Folder ?? folder.Text;
            emulator.Text = saved.Emulator ?? emulator.Text;
        }
        changingLanguages = true;
        showUpdates.Checked = saved?.ShowUpdates ?? true;
        showDlc.Checked = saved?.ShowDlc ?? true;
        downloadMode.Items.AddRange(DownloadModes);
        downloadMode.SelectedIndex = Array.IndexOf(DownloadModes, saved?.DownloadMode ?? "All files");
        if (downloadMode.SelectedIndex < 0) downloadMode.SelectedIndex = 3;
        remember.Checked = saved?.RememberApi ?? true;
        rememberConsole.Checked = saved?.RememberConsole ?? true;
        var savedLanguages = (saved?.Languages ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
        foreach (var pair in languageItems) pair.Value.Checked = savedLanguages.Contains(pair.Key);
        changingLanguages = false;
        languageButton.Text = savedLanguages.Length == 0 ? "Languages" : $"Languages ({savedLanguages.Length})";
        update.Visible = showUpdates.Checked;
        dark = saved?.Dark ?? false;
        void SizeButtons(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (child is RoundedButton button)
                {
                    button.AutoSize = false;
                    button.Size = new Size((int)Math.Round(146 * DeviceDpi / 96.0), UiMetrics.ControlHeight(DeviceDpi));
                }
                SizeButtons(child);
            }
        }
        SizeButtons(root);
        ApplyTheme();
        scrollTimer.Tick += (_, _) => ScrollDescription();
        cards.MouseWheel += (_, _) => StopAutoScroll();
        cards.MouseDown += (_, _) => StopAutoScroll();
        cards.ControlAdded += (_, e) => {
            if (e.Control != null) {
                e.Control.MouseDown += (_, _) => StopAutoScroll();
                e.Control.MouseWheel += (_, _) => StopAutoScroll();
            }
        };
        cards.Resize += (_, _) => ResizeDescription();
        viewport.Resize += (_, _) => ResizeViewport();
        viewport.MouseWheel += (_, e) => { StopAutoScroll(); MoveDetails(-e.Delta / 3); };
        void SavePathSettings()
        {
            try { SavePreferences(); } catch (Exception ex) { status.Text = "Could not save path settings: " + ex.Message; }
        }
        void BrowseGameFolder()
        {
            if (!folder.Enabled) return;
            try
            {
                using var picker = new FolderBrowserDialog
                {
                    Description = "Select your game folder",
                    UseDescriptionForTitle = true,
                    ShowNewFolderButton = true
                };
                string current = folder.Text.Trim();
                if (Directory.Exists(current)) picker.SelectedPath = current;
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                folder.Text = picker.SelectedPath;
                SavePathSettings();
            }
            catch (Exception ex) { status.Text = "Could not select game folder: " + ex.Message; }
        }
        void BrowseRyujinxExecutable()
        {
            if (!emulator.Enabled) return;
            try
            {
                using var picker = new OpenFileDialog
                {
                    Title = "Select the Ryujinx executable",
                    Filter = "Windows executables (*.exe)|*.exe|All files (*.*)|*.*",
                    CheckFileExists = true,
                    Multiselect = false
                };
                string current = emulator.Text.Trim();
                if (File.Exists(current))
                {
                    picker.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(current));
                    picker.FileName = Path.GetFileName(current);
                }
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                emulator.Text = picker.FileName;
                SavePathSettings();
            }
            catch (Exception ex) { status.Text = "Could not select Ryujinx executable: " + ex.Message; }
        }
        folder.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) BrowseGameFolder(); };
        emulator.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) BrowseRyujinxExecutable(); };
        folder.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; BrowseGameFolder(); } };
        emulator.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; BrowseRyujinxExecutable(); } };
        var pathTips = new ToolTip();
        pathTips.SetToolTip(folder, "Click or press Enter to browse for the game folder.");
        pathTips.SetToolTip(emulator, "Click or press Enter to browse for the Ryujinx executable.");
        FormClosed += (_, _) => pathTips.Dispose();
        folder.Leave += (_, _) => SavePathSettings();
        emulator.Leave += (_, _) => SavePathSettings();
        themeButton.Click += (_, _) => {
            dark = !dark;
            ApplyTheme();
            try { SavePreferences(); } catch (Exception ex) { status.Text = "Theme could not be saved: " + ex.Message; }
        };
        credentialServer = server.Text.Trim().TrimEnd('/');
        key.Text = Credentials.Load(server.Text) ?? "";
        consoleKey.Text = Credentials.Load("console:" + server.Text) ?? "";
        server.Leave += (_, _) => {
            string currentServer = server.Text.Trim().TrimEnd('/');
            if (string.Equals(currentServer, credentialServer, StringComparison.OrdinalIgnoreCase)) return;
            credentialServer = currentServer;
            key.Text = Credentials.Load(server.Text) ?? "";
            consoleKey.Text = Credentials.Load("console:" + server.Text) ?? "";
        };
        forget.Click += (_, _) => {
            try { Credentials.Forget(server.Text); key.Clear(); status.Text = "Saved key removed."; }
            catch (Exception ex) { status.Text = "Could not remove saved key: " + ex.Message; }
        };
        void SaveConsoleKey()
        {
            if (!rememberConsole.Checked || string.IsNullOrWhiteSpace(consoleKey.Text)) return;
            try { Credentials.Save("console:" + server.Text, consoleKey.Text.Trim()); }
            catch (Exception ex) { status.Text = "Console key could not be saved: " + ex.Message; }
        }
        consoleKey.Leave += (_, _) => SaveConsoleKey();
        remember.CheckedChanged += (_, _) => {
            try
            {
                if (!remember.Checked) Credentials.Forget(server.Text);
                SavePreferences();
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        rememberConsole.CheckedChanged += (_, _) => {
            try
            {
                if (rememberConsole.Checked) SaveConsoleKey();
                else Credentials.Forget("console:" + server.Text);
                SavePreferences();
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        forgetConsole.Click += (_, _) => {
            try { Credentials.Forget("console:" + server.Text); consoleKey.Clear(); status.Text = "Saved console key removed."; }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        receiveConsole.Click += (_, _) => {
            if (string.IsNullOrWhiteSpace(consoleKey.Text)) { status.Text = "Enter the SLM console key to receive transfers."; return; }
            if (!Directory.Exists(folder.Text.Trim())) { status.Text = "Choose an existing game folder first."; return; }
            try
            {
                SaveConsoleKey();
                var receiver = new PushReceiver(server.Text, consoleKey.Text, folder.Text, dark, emulator.Text);
                receiver.FileSaved += (_, _) => { _ = RefreshLocalInventory(); };
                receiver.CloseRequested += (_, _) => HideInline();
                ShowInline(receiver);
                if (ReferenceEquals(activePanel, receiver)) _ = receiver.StartListening();
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        inventoryConsole.Click += (_, _) => {
            var inventory = new ConsoleInventory(server.Text, folder.Text, dark, consoleKey.Text);
            inventory.CloseRequested += (_, _) => HideInline();
            ShowInline(inventory);
        };
        downloadMode.SelectedIndexChanged += (_, _) => {
            try { SavePreferences(); } catch (Exception ex) { status.Text = ex.Message; }
        };
        connect.Click += async (_, _) => await LoadCatalog();
        search.TextChanged += (_, _) => Filter();
        localScanDelay.Tick += async (_, _) => { localScanDelay.Stop(); await RefreshLocalInventory(); };
        folder.TextChanged += (_, _) => { localScanDelay.Stop(); localScanDelay.Start(); };
        Shown += async (_, _) => await RefreshLocalInventory();
        list.SelectedIndexChanged += (_, _) => {
            if (list.SelectedItem is Game) SelectDetails(false);
            else if (!showingLocal) ShowDetails();
        };
        download.Click += async (_, _) => await DownloadGame();
        update.Click += async (_, _) => await Download("update");
        bundle.Click += async (_, _) => await Download("zip");
        cancel.Click += (_, _) => operation?.Cancel();
        void OpenFolder(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                    throw new DirectoryNotFoundException("The configured folder was not found.");
                Process.Start(new ProcessStartInfo(Path.GetFullPath(path)) { UseShellExecute = true });
                status.Text = "Opened folder in File Explorer.";
            }
            catch (Exception ex) { status.Text = "Could not open folder: " + ex.Message; }
        }
        openGamesFolder.Click += (_, _) => OpenFolder(folder.Text.Trim());
        openRyujinxFolder.Click += (_, _) => {
            try
            {
                if (string.IsNullOrWhiteSpace(emulator.Text)) throw new FileNotFoundException("Select the Ryujinx executable first.");
                OpenFolder(Path.GetDirectoryName(Path.GetFullPath(emulator.Text.Trim())) ?? "");
            }
            catch (Exception ex) { status.Text = "Could not open Ryujinx folder: " + ex.Message; }
        };
        launchSlm.Click += (_, _) => {
            if (!Uri.TryCreate(server.Text.Trim(), UriKind.Absolute, out var address) ||
                (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps) ||
                address.UserInfo.Length != 0)
            {
                status.Text = "Enter a valid HTTP or HTTPS SLM server address.";
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
                status.Text = "Opened SLM in your default browser.";
            }
            catch (Exception ex) { status.Text = "Could not open SLM: " + ex.Message; }
        };
        launch.Click += (_, _) => {
            try { if (!File.Exists(emulator.Text)) throw new FileNotFoundException("Ryujinx executable not found."); Process.Start(new ProcessStartInfo(emulator.Text) { UseShellExecute = true }); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        ShowDetails();
        status.Text = "Enter your API read-only key and load the catalog. The console key is optional for direct downloads.";
    }

    static FlowLayoutPanel ConnectionGroup(params Control[] controls)
    {
        var group = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        group.Controls.AddRange(controls);
        return group;
    }

    static TableLayoutPanel PathRow(string label, TextBox input, params Control[] buttons)
    {
        var row = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2 + buttons.Length,
            RowCount = 1, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var button in buttons) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        row.Controls.Add(FieldLabel(label), 0, 0);
        var surface = InputSurface(input);
        surface.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        row.Controls.Add(surface, 1, 0);
        for (int i = 0; i < buttons.Length; i++) row.Controls.Add(buttons[i], i + 2, 0);
        return row;
    }

    static Label FieldLabel(string text) => new() {
        Text = text, AutoSize = true, Margin = new Padding(5, 11, 4, 3)
    };

    internal static Control InputSurface(TextBox input)
    {
        int width = input.Width;
        var surface = new RoundedSurface { Width = width, Tag = "inputSurface", Margin = new Padding(3) };
        input.BorderStyle = BorderStyle.None;
        input.Width = Math.Max(20, width - 20);
        input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        surface.Controls.Add(input);
        void CenterInput()
        {
            int inset = Math.Max(8, (int)Math.Round(10 * surface.DeviceDpi / 96.0));
            input.Location = new Point(inset, Math.Max(0, (surface.ClientSize.Height - input.Height) / 2));
            input.Width = Math.Max(20, surface.ClientSize.Width - inset * 2);
        }
        void MatchButtonHeight()
        {
            surface.Height = UiMetrics.ControlHeight(surface.DeviceDpi);
            CenterInput();
        }
        MatchButtonHeight();
        surface.HandleCreated += (_, _) => MatchButtonHeight();
        surface.DpiChangedAfterParent += (_, _) => MatchButtonHeight();
        surface.Resize += (_, _) => CenterInput();
        input.FontChanged += (_, _) => CenterInput();
        input.Enter += (_, _) => surface.Invalidate();
        input.Leave += (_, _) => surface.Invalidate();
        return surface;
    }

    string[] SelectedLanguages() => languageItems.Where(p => p.Value.Checked).Select(p => p.Key).OrderBy(x => x).ToArray();

    void ContentFiltersChanged()
    {
        if (changingLanguages) return;
        if (DisplayedGame is Game game)
        {
            pageCache.TryGetValue(game.Id, out var page);
            ShowCards(game, page);
        }
        update.Visible = showUpdates.Checked;
        try { SavePreferences(); } catch (Exception ex) { status.Text = ex.Message; }
    }

    void SavePreferences() => Preferences.Save(new Preferences(server.Text.Trim(), folder.Text.Trim(), emulator.Text.Trim(),
        dark, true, showUpdates.Checked, showDlc.Checked, string.Join("|", SelectedLanguages()), downloadMode.SelectedItem?.ToString() ?? "All files", remember.Checked, rememberConsole.Checked));

    async Task RefreshLanguageFilter()
    {
        languageOperation?.Cancel();
        languageOperation?.Dispose();
        languageOperation = null;
        var languages = SelectedLanguages();
        languageMatches = null;
        languageButton.Text = languages.Length == 0 ? "Languages" : $"Languages ({languages.Length})";
        try { SavePreferences(); } catch (Exception ex) { status.Text = ex.Message; }
        if (languages.Length == 0 || origin == null || games.Count == 0)
        {
            Filter();
            return;
        }
        string keyValue = string.Join("|", languages);
        if (languageCache.TryGetValue(keyValue, out var cached))
        {
            languageMatches = cached;
            Filter();
            status.Text = $"{cached.Count:N0} titles match the selected languages.";
            return;
        }
        var current = new CancellationTokenSource();
        languageOperation = current;
        languageMatches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Filter();
        try
        {
            var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int pageSize = 96;
            for (int page = 1; page <= 1000; page++)
            {
                current.Token.ThrowIfCancellationRequested();
                string query = $"/index.html?languages={Uri.EscapeDataString(keyValue)}&per_page={pageSize}&page={page}";
                using var response = await Get(query, current.Token);
                string html = await response.Content.ReadAsStringAsync(current.Token);
                if (!html.Contains("library-head", StringComparison.OrdinalIgnoreCase))
                    throw new Exception("SLM library filters are unavailable for this key or version.");
                var ids = Regex.Matches(html, @"/title/([0-9a-fA-F]{16})\.html",
                    RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)).Select(m => m.Groups[1].Value)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                int before = matches.Count;
                matches.UnionWith(ids);
                status.Text = $"Checking SLM language filters, page {page} · {matches.Count:N0} matches…";
                if (ids.Length < pageSize || matches.Count == before) break;
                if (page == 1000) throw new Exception("Language filter exceeded the page limit.");
            }
            if (current.IsCancellationRequested) return;
            matches.IntersectWith(games.Select(g => g.Id));
            languageCache[keyValue] = matches;
            languageMatches = matches;
            Filter();
            status.Text = $"{matches.Count:N0} titles match any selected language.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!current.IsCancellationRequested)
            {
                languageMatches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Filter();
                status.Text = "Language filter failed: " + SafeError(ex) + " Clear language selections to show all titles.";
            }
        }
        finally
        {
            if (ReferenceEquals(languageOperation, current)) { languageOperation = null; current.Dispose(); }
        }
    }

    void ApplyTheme()
    {
        Color window = dark ? WindowGray : SystemColors.Control;
        Color foreground = dark ? SoftText : SystemColors.ControlText;
        void Visit(Control control)
        {
            if (control == cards) return;
            if (control == viewport || control == cover || control == banner)
            { control.BackColor = dark ? DetailGray : Color.FromArgb(239, 241, 244); return; }
            if (Equals(control.Tag, "detailSurface"))
            {
                control.BackColor = dark ? DetailGray : Color.FromArgb(239, 241, 244);
                control.ForeColor = foreground;
                foreach (Control child in control.Controls) Visit(child);
                return;
            }
            if (Equals(control.Tag, "listSurface"))
                control.BackColor = dark ? ListGray : SystemColors.Window;
            if (Equals(control.Tag, "inputSurface"))
            {
                control.BackColor = dark ? Color.FromArgb(89, 100, 109) : Color.White;
                foreach (Control child in control.Controls)
                {
                    child.BackColor = control.BackColor;
                    child.ForeColor = dark ? Color.FromArgb(235, 238, 241) : SystemColors.WindowText;
                }
                return;
            }
            control.BackColor = window;
            control.ForeColor = foreground;
            if (control is TextBox or ListBox or TreeView)
            {
                control.BackColor = dark ? ListGray : Color.FromArgb(242, 244, 246);
                control.ForeColor = dark ? SoftText : SystemColors.WindowText;
            }
            if (control is TextBox textBox) textBox.BorderStyle = BorderStyle.None;
            if (control is SoftProgress) control.BackColor = window;
            if (control is RoundedButton button)
            {
                button.BackColor = dark ? Color.FromArgb(76, 89, 101) : Color.FromArgb(216, 226, 234);
                button.ForeColor = dark ? SoftText : Color.FromArgb(43, 55, 65);
                button.Invalidate();
            }
            if (control is CheckBox check)
            {
                check.FlatStyle = FlatStyle.Flat;
                check.FlatAppearance.BorderColor = dark ? ListGray : SystemColors.ControlDark;
            }
            foreach (Control child in control.Controls) Visit(child);
        }
        Visit(this);
        list.BorderStyle = BorderStyle.None;
        metadata.BorderStyle = BorderStyle.None;
        metadata.BackColor = dark ? DetailGray : Color.FromArgb(239, 241, 244);
        metadata.ForeColor = foreground;
        cards.BackColor = dark ? DetailGray : Color.FromArgb(239, 241, 244);
        viewport.BackColor = cards.BackColor;
        cover.BackColor = banner.BackColor = cards.BackColor;
        ResizeViewport();
        themeButton.Text = dark ? "Light mode" : "Dark mode";
        list.Invalidate();
        if (DisplayedGame is Game game)
        {
            pageCache.TryGetValue(game.Id, out var page);
            ShowCards(game, page);
        }
    }

    void StopAutoScroll()
    {
        manualScroll = true;
        scrollTimer.Stop();
    }

    void StartAutoScroll()
    {
        scrollTimer.Stop();
        if (descriptionLabel == null || manualScroll) return;
        scrollStarts = Environment.TickCount64 + 5000;
        scrollTimer.Start();
    }

    void ResizeDescription()
    {
        int width = Math.Max(140, viewport.ClientSize.Width - 32);
        if (gallery != null && !gallery.IsDisposed) gallery.Width = width;
        if (descriptionLabel == null || descriptionLabel.IsDisposed) return;
        var size = TextRenderer.MeasureText(descriptionLabel.Text, descriptionLabel.Font,
            new Size(width - 20, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        descriptionLabel.Width = width;
        descriptionLabel.Height = Math.Max(55, size.Height + 24);
    }

    void ResizeViewport()
    {
        if (viewport.ClientSize.Width < 1) return;
        int width = viewport.ClientSize.Width;
        cards.MinimumSize = new Size(width, 0);
        cards.MaximumSize = new Size(width, 0);
        cards.Width = width;
        cards.BackColor = viewport.BackColor;
        ResizeDescription();
        cards.PerformLayout();
    }

    void MoveDetails(int delta)
    {
        int max = Math.Max(0, cards.Height - viewport.ClientSize.Height);
        cards.Top = -Math.Clamp(-cards.Top + delta, 0, max);
    }

    void ScrollDescription()
    {
        if (manualScroll || descriptionLabel == null || descriptionLabel.IsDisposed || !viewport.Visible)
        { scrollTimer.Stop(); return; }
        if (Environment.TickCount64 < scrollStarts) return;
        int target = Math.Max(0, descriptionLabel.Bottom + 12 - viewport.ClientSize.Height);
        int position = -cards.Top;
        if (position >= target) { scrollTimer.Stop(); return; }
        MoveDetails(1);
        if (-cards.Top == position) scrollTimer.Stop();
    }

    void Busy(bool busy)
    {
        deleteLocal.Enabled = !busy && !deletingLocal && localList.SelectedItem is Game;
        connect.Enabled = !busy; cancel.Enabled = busy;
        server.Enabled = key.Enabled = consoleKey.Enabled = folder.Enabled = remember.Enabled = rememberConsole.Enabled =
            forget.Enabled = forgetConsole.Enabled = receiveConsole.Enabled = inventoryConsole.Enabled = !busy;
        list.Enabled = search.Enabled = languageButton.Enabled = downloadMode.Enabled = !busy;
        if (busy) download.Enabled = update.Enabled = bundle.Enabled = false;
        else ShowDetails();
    }

    async Task LoadCatalog()
    {
        operation = new CancellationTokenSource(); Busy(true);
        try
        {
            if (!Uri.TryCreate(server.Text.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var u) ||
                (u.Scheme != "http" && u.Scheme != "https") || u.UserInfo.Length != 0)
                throw new Exception("Enter a valid HTTP or HTTPS SLM address.");
            if (string.IsNullOrWhiteSpace(key.Text)) throw new Exception("Enter a read-only API key.");
            origin = new Uri(u.GetLeftPart(UriPartial.Authority) + "/");
            token = key.Text.Trim();
            languageOperation?.Cancel();
            languageCache.Clear();
            languageMatches = null;
            pageCache.Clear();
            status.Text = "Loading catalog…";
            using var response = await Get("/api/titles", operation.Token);
            using var stream = await response.Content.ReadAsStreamAsync(operation.Token);
            var obj = await JsonNode.ParseAsync(stream, cancellationToken: operation.Token) as JsonObject
                ?? throw new Exception("Unexpected catalog format.");
            var loaded = new List<Game>();
            foreach (var item in obj)
            {
                if (item.Value is not JsonObject data) continue;
                var names = data["name"] as JsonObject;
                string name = names?["en-US"]?.ToString() ?? names?["en-GB"]?.ToString() ?? item.Key;
                loaded.Add(new Game(item.Key, name, data));
            }
            games = loaded.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Filter();
            _ = RefreshLocalInventory();
            status.Text = $"Loaded {games.Count:N0} titles.";
            try { SavePreferences(); }
            catch (Exception ex) { status.Text += " Settings could not be saved: " + ex.Message; }
            await RefreshLanguageFilter();
            if (remember.Checked)
            {
                try { Credentials.Save(server.Text, token); status.Text += " Key saved in Windows Credential Manager."; }
                catch (Exception ex) { status.Text += " Key could not be saved: " + ex.Message; }
            }
        }
        catch (Exception ex) { status.Text = operation.IsCancellationRequested ? "Cancelled." : "Catalog failed: " + SafeError(ex); }
        finally { operation.Dispose(); operation = null; Busy(false); }
    }

    string SafeError(Exception ex)
    {
        if (ex is OperationCanceledException) return "Cancelled.";
        if (ex is HttpRequestException httpError)
        {
            if (httpError.StatusCode is { } code)
            {
                int number = (int)code;
                string hint = number switch
                {
                    401 => "Check the read-only API key for this SLM server.",
                    403 => "Use an API Read-only key for the catalog. Console keys only access SLM install endpoints.",
                    >= 300 and < 400 => "Use the final SLM address, including the correct HTTP or HTTPS scheme.",
                    404 => "Check the SLM server address and API endpoint.",
                    _ => "Check the SLM server response."
                };
                return $"HTTP {number} ({code}). {hint}";
            }
            string reason = httpError.InnerException?.Message ?? httpError.Message;
            return $"Network connection failed: {reason}. Check the SLM hostname, port and HTTP/HTTPS scheme.";
        }
        return ex.Message;
    }

    async Task<HttpResponseMessage> Get(string path, CancellationToken ct)
    {
        if (origin == null) throw new Exception("Load catalog first.");
        var target = new Uri(origin, path);
        if (target.Scheme != origin.Scheme || target.Authority != origin.Authority)
            throw new Exception("Rejected a download outside the configured server.");
        using var request = new HttpRequestMessage(HttpMethod.Get, target);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // Do not forward credentials through redirects.
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var code = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"HTTP {(int)code}", null, code);
        }
        return response;
    }

    void PlayLocalGame()
    {
        if (localList.SelectedItem is not Game game || !localBasePaths.TryGetValue(game.Id, out var paths)) return;
        try
        {
            string executable = emulator.Text.Trim();
            if (!File.Exists(executable)) throw new FileNotFoundException("Select the Ryujinx executable first.");
            var playable = paths.Where(p => File.Exists(p) &&
                (Path.GetExtension(p).Equals(".nsp", StringComparison.OrdinalIgnoreCase) ||
                 Path.GetExtension(p).Equals(".xci", StringComparison.OrdinalIgnoreCase))).OrderBy(p => p).ToList();
            if (playable.Count == 0) throw new IOException("No playable NSP or XCI base file was found. Download or convert the compressed file first.");
            string? path = playable.Count == 1 ? playable[0] : LocalGameActions.ChooseFile(this, playable);
            if (path == null) return;
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            start.ArgumentList.Add(path);
            Process.Start(start);
            status.Text = "Launching " + game.Name + " with Ryujinx.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Play game", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    async Task DeleteLocalGame()
    {
        if (operation != null || deletingLocal || localList.SelectedItem is not Game game ||
            !localBasePaths.TryGetValue(game.Id, out var paths)) return;
        deletingLocal = true;
        deleteLocal.Enabled = false;
        try
        {
            string root = folder.Text.Trim();
            var copies = paths.ToList();
            var candidates = await Task.Run(() => LocalGameActions.FindRelatedFiles(root, game.Id, copies));
            if (IsDisposed || operation != null) return;
            var selected = LocalGameActions.ConfirmDelete(this, game.Name, candidates, copies);
            if (selected.Count == 0) return;
            var errors = await Task.Run(() => LocalGameActions.DeleteFiles(root, selected));
            status.Text = errors.Count == 0 ? $"Deleted {selected.Count} file(s) for {game.Name}." :
                $"Deleted {selected.Count - errors.Count} file(s); {errors.Count} failed.";
            if (errors.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Delete results", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            await RefreshLocalInventory();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Delete game files", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { deletingLocal = false; deleteLocal.Enabled = operation == null && localList.SelectedItem is Game; }
    }

    async Task RefreshLocalInventory()
    {
        localScan?.Cancel();
        localBasePaths = new(StringComparer.OrdinalIgnoreCase);
        var cancellation = new CancellationTokenSource();
        localScan = cancellation;
        var ct = cancellation.Token;
        string directory = folder.Text.Trim();
        var catalog = games.ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        localHeading.Text = "Local games · scanning";
        try
        {
            var result = await Task.Run(() => {
                var found = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
                var paths = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                int unidentified = 0;
                if (!Directory.Exists(directory)) return (found, paths, unidentified);
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (string path in Directory.EnumerateFiles(directory, "*", options))
                {
                    ct.ThrowIfCancellationRequested();
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    if (ext is not (".nsp" or ".nsz" or ".xci" or ".xcz")) continue;
                    string filename = Path.GetFileNameWithoutExtension(path);
                    var match = Regex.Match(filename, @"\[([0-9a-fA-F]{16})\]");
                    if (!match.Success) { unidentified++; continue; }
                    string id = match.Groups[1].Value.ToUpperInvariant();
                    if (!id.EndsWith("000", StringComparison.Ordinal) || filename.Contains("[DLC]", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!paths.TryGetValue(id, out var copies)) paths[id] = copies = new List<string>();
                    copies.Add(path);
                    if (catalog.TryGetValue(id, out var known)) found[id] = known;
                    else
                    {
                        string name = Regex.Replace(filename, @"\[[^\]]*\]", "").Trim(' ', '-', '_', '.');
                        found[id] = new Game(id, string.IsNullOrWhiteSpace(name) ? id : name, new JsonObject());
                    }
                }
                return (found, paths, unidentified);
            }, ct);
            ct.ThrowIfCancellationRequested();
            if (IsDisposed) return;
            string? selectedId = (localList.SelectedItem as Game)?.Id;
            localBasePaths = result.paths;
            refreshingLocalSelection = true;
            localList.BeginUpdate();
            try
            {
                localList.Items.Clear();
                foreach (var game in result.found.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
                    localList.Items.Add(game);
                if (selectedId != null)
                    for (int i = 0; i < localList.Items.Count; i++)
                        if (localList.Items[i] is Game game && game.Id == selectedId) { localList.SelectedIndex = i; break; }
            }
            finally { localList.EndUpdate(); refreshingLocalSelection = false; }
            if (showingLocal && localList.SelectedItem is not Game) showingLocal = false;
            ShowDetails();
            list.Invalidate();
            localHeading.Text = $"Local games ({result.found.Count:N0})" +
                (result.unidentified > 0 ? $" · {result.unidentified:N0} files without IDs" : "");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) localHeading.Text = "Local scan failed: " + ex.Message; }
        finally
        {
            if (ReferenceEquals(localScan, cancellation)) localScan = null;
            cancellation.Dispose();
        }
    }

    void DrawGame(object? sender, DrawItemEventArgs e)
    {
        var source = sender as ListBox ?? list;
        if (e.Index < 0 || e.Index >= source.Items.Count || source.Items[e.Index] is not Game game) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var background = new SolidBrush(dark
            ? (selected ? Color.FromArgb(79, 108, 128) : ListGray)
            : (selected ? SystemColors.Highlight : source.BackColor));
        e.Graphics.FillRectangle(background, e.Bounds);
        string? url = game.Data["iconUrl"]?.ToString() ?? game.Data["thumbnailUrl"]?.ToString();
        var bounds = new Rectangle(e.Bounds.X + 3, e.Bounds.Y + 3, 76, 76);
        if (url != null && artwork.TryGetValue(url, out var image) && image != null)
            e.Graphics.DrawImage(image, bounds);
        else
        {
            e.Graphics.FillRectangle(SystemBrushes.ControlDark, bounds);
            if (url != null && !artwork.ContainsKey(url) && pendingArtwork.Add(url))
                _ = LoadArtwork(url);
        }
        var textBounds = new Rectangle(e.Bounds.X + 86, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 88), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, game.ToString(), e.Font ?? source.Font, textBounds, dark ? SoftText : e.ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        e.DrawFocusRectangle();
    }

    async Task LoadArtwork(string url)
    {
        await imageSlots.WaitAsync();
        Bitmap? bitmap = null;
        try
        {
            using var response = await Get(url, CancellationToken.None);
            using var stream = await response.Content.ReadAsStreamAsync();
            using var original = Image.FromStream(stream);
            bitmap = new Bitmap(original, new Size(76, 76));
        }
        catch { /* Missing or inaccessible artwork stays as a placeholder. */ }
        finally { imageSlots.Release(); }
        if (IsDisposed) { bitmap?.Dispose(); return; }
        artwork[url] = bitmap;
        artworkOrder.Enqueue(url);
        pendingArtwork.Remove(url);
        while (artworkOrder.Count > 256)
        {
            var old = artworkOrder.Dequeue();
            if (artwork.Remove(old, out var removed)) removed?.Dispose();
        }
        if (!list.IsDisposed) list.Invalidate();
        if (!localList.IsDisposed) localList.Invalidate();
    }

    void Filter()
    {
        string q = search.Text.Trim();
        bool useLanguages = SelectedLanguages().Length != 0;
        list.BeginUpdate();
        try {
            list.Items.Clear();
            foreach (var g in games.Where(g =>
                (!useLanguages || languageMatches?.Contains(g.Id) == true) &&
                (g.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || g.Id.Contains(q, StringComparison.OrdinalIgnoreCase))))
                list.Items.Add(g);
        } finally { list.EndUpdate(); }
        ShowDetails();
    }

    static TreeNode MakeNode(string name, JsonNode? value)
    {
        if (value is JsonObject obj)
        {
            var node = new TreeNode(name);
            foreach (var pair in obj) node.Nodes.Add(MakeNode(pair.Key, pair.Value));
            return node;
        }
        if (value is JsonArray array)
        {
            var node = new TreeNode($"{name} ({array.Count})");
            for (int i = 0; i < array.Count; i++) node.Nodes.Add(MakeNode($"[{i}]", array[i]));
            return node;
        }
        string text = value?.ToString() ?? "—";
        if (name.Equals("size", StringComparison.OrdinalIgnoreCase) && long.TryParse(text, out long bytes))
            text += $" ({FormatSize(bytes)})";
        return new TreeNode($"{name}: {text}");
    }

    async Task ShowBanner(Game? game)
    {
        artworkSelection?.Cancel();
        artworkSelection?.Dispose();
        artworkSelection = null;
        var old = banner.Image; banner.Image = null; old?.Dispose();
        var oldCover = cover.Image; cover.Image = null; oldCover?.Dispose();
        if (game == null) return;
        var current = new CancellationTokenSource();
        artworkSelection = current;
        async Task LoadPicture(PictureBox box, string? url)
        {
            if (url == null) return;
            try
            {
                using var response = await Get(url, current.Token);
                using var stream = await response.Content.ReadAsStreamAsync(current.Token);
                using var image = Image.FromStream(stream);
                if (!current.IsCancellationRequested && !IsDisposed)
                    box.Image = new Bitmap(image);
            }
            catch { /* Artwork is optional. */ }
        }
        await Task.WhenAll(
            LoadPicture(banner, game.Data["bannerUrl"]?.ToString()),
            LoadPicture(cover, game.Data["iconUrl"]?.ToString() ?? game.Data["thumbnailUrl"]?.ToString()));
    }

    static string? DisplayValue(JsonNode? node)
    {
        if (node == null) return null;
        if (node is JsonArray array)
            return string.Join(", ", array.Select(DisplayValue).Where(v => !string.IsNullOrWhiteSpace(v)));
        if (node is JsonObject obj)
            return obj["en-US"]?.ToString() ?? obj["en-GB"]?.ToString() ?? obj["displayVersion"]?.ToString();
        return node.ToString();
    }

    void ShowCards(Game? game, GamePage? page = null)
    {
        scrollTimer.Stop();
        descriptionLabel = null;
        gallery = null;
        cards.SuspendLayout();
        try
        {
            foreach (Control control in cards.Controls.Cast<Control>().ToArray())
            {
                if (control is PictureBox picture) { picture.Image?.Dispose(); picture.Image = null; }
                control.Dispose();
            }
            cards.Controls.Clear();
            if (game == null) return;
            var data = game.Data;
            void Card(string label, string? value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                int cardWidth = Math.Min(Math.Max(140, cards.ClientSize.Width - 32),
                    label.Equals("Languages", StringComparison.OrdinalIgnoreCase) ? 350 : 200);
                var valueSize = TextRenderer.MeasureText(value, Font, new Size(cardWidth - 18, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                var card = new Panel { Width = cardWidth, Height = Math.Max(76, valueSize.Height + 42), BackColor = dark ? CardGray : Color.WhiteSmoke, Margin = new Padding(5), Padding = new Padding(8) };
                var caption = new Label { Text = label.ToUpperInvariant(), ForeColor = dark ? Color.FromArgb(148, 193, 207) : Color.FromArgb(48, 93, 110), Dock = DockStyle.Top, Height = 20 };
                var content = new Label { Text = value, ForeColor = dark ? SoftText : Color.FromArgb(45, 51, 58), Dock = DockStyle.Fill, AutoEllipsis = false };
                card.Controls.Add(content); card.Controls.Add(caption); cards.Controls.Add(card);
            }
            string? Field(params string[] names)
            {
                foreach (string name in names)
                    if (DisplayValue(data[name]) is string value && !string.IsNullOrWhiteSpace(value)) return value;
                return null;
            }
            string? Fact(string label, params string[] names) =>
                page != null && page.Facts.TryGetValue(label, out var value) ? value : Field(names);
            Card("Title ID", game.Id);
            if (localBasePaths.ContainsKey(game.Id)) Card("Local library", "Available");
            if (showingLocal && localBasePaths.TryGetValue(game.Id, out var localFiles))
                foreach (string path in localFiles) Card("Local base file", path);
            Card("Publisher", page?.Publisher ?? Field("publisher"));
            Card("Release date", Fact("Release date", "releaseDate", "released"));
            Card("Region", Fact("Region", "region"));
            Card("Genre", Fact("Genre", "genres", "genre"));
            Card("Players", Fact("Players", "players", "playerCount"));
            Card("Age rating", Fact("Age rating", "rating", "ageRating", "ratingAge"));
            Card("Languages", Fact("Languages", "languages"));
            Card("File type", Field("type"));
            Card("Size", data["size"] is JsonNode size && long.TryParse(size.ToString(), out long n) ? FormatSize(n) : null);
            if (page != null)
            {
                foreach (var fact in page.Facts)
                    if (!new[] { "Title ID", "Release date", "Region", "Genre", "Players", "Age rating", "Languages" }
                        .Contains(fact.Key, StringComparer.OrdinalIgnoreCase) &&
                        (showUpdates.Checked || !fact.Key.Contains("version", StringComparison.OrdinalIgnoreCase) && !fact.Key.Contains("update", StringComparison.OrdinalIgnoreCase)))
                        Card(fact.Key, fact.Value);
            }
            if (page == null || !page.Facts.ContainsKey("Required firmware"))
                Card("System version (raw)", Field("requiredSystemVersion"));
            if (showUpdates.Checked && data["latestUpdate"] is JsonObject updateData)
            {
                Card("Latest update", updateData["displayVersion"]?.ToString() ?? updateData["version"]?.ToString());
                Card("Update format", updateData["type"]?.ToString());
                if (long.TryParse(updateData["size"]?.ToString(), out long updateSize))
                    Card("Update size", FormatSize(updateSize));
            }
            Card("Archive files", Field("archiveFiles"));
            if (showDlc.Checked && data["dlc"] is JsonObject dlcs)
            {
                Card("DLC", $"{dlcs.Count} entries");
                foreach (var dlc in dlcs)
                    if (dlc.Value is JsonObject item) Card("DLC · " + (item["name"]?.ToString() ?? dlc.Key),
                        item["type"]?.ToString() + (long.TryParse(item["size"]?.ToString(), out long dlcSize) ? " · " + FormatSize(dlcSize) : ""));
            }
            else if (showDlc.Checked && data["dlc"] is JsonArray dlcArray) Card("DLC", $"{dlcArray.Count} entries");
            if (page != null && page.Screenshots.Count > 0)
            {
                var heading = new Label { Text = "Screenshots", ForeColor = dark ? SoftText : SystemColors.ControlText,
                    AutoSize = true, Margin = new Padding(8) };
                cards.Controls.Add(heading);
                cards.SetFlowBreak(heading, true);
                var strip = new ScreenshotGallery {
                    Width = Math.Max(140, cards.ClientSize.Width - 0 - 32),
                    BackColor = dark ? DetailGray : Color.FromArgb(239, 241, 244),
                    ForeColor = dark ? SoftText : SystemColors.ControlText,
                    Margin = new Padding(5)
                };
                strip.OpenImage += bytes => {
                    try { ScreenshotViewer.Open(bytes); }
                    catch (Exception ex) { status.Text = "Could not open viewer: " + ex.Message; }
                };
                gallery = strip;
                cards.Controls.Add(strip);
                cards.SetFlowBreak(strip, true);
                _ = LoadGallery(strip, page.Screenshots.Take(12).ToArray(), pageSelection?.Token ?? CancellationToken.None);
            }
            var description = page?.Description ?? Field("description", "intro", "summary");
            if (string.IsNullOrWhiteSpace(description))
                description = page == null
                    ? (data.Count == 0 ? "No catalog details are available for this local game." : "Loading game page details from SLM…")
                    : "No description available from this SLM game page.";
            if (!string.IsNullOrWhiteSpace(description))
            {
                descriptionLabel = new Label {
                    Text = "Description" + Environment.NewLine + Environment.NewLine + description,
                    Width = Math.Max(140, cards.ClientSize.Width - 0 - 32),
                    Padding = new Padding(10), BackColor = dark ? CardGray : Color.WhiteSmoke,
                    ForeColor = dark ? SoftText : Color.FromArgb(45, 51, 58), AutoSize = false
                };
                cards.Controls.Add(descriptionLabel);
                ResizeDescription();
                descriptionLabel.MouseDown += (_, _) => StopAutoScroll();
                descriptionLabel.MouseWheel += (_, _) => StopAutoScroll();
            }
        }
        finally { cards.ResumeLayout(true); }
        ResizeViewport();
        StartAutoScroll();
    }

    async Task LoadGallery(ScreenshotGallery strip, string[] links, CancellationToken ct)
    {
        int loaded = 0;
        foreach (string link in links)
        {
            if (ct.IsCancellationRequested || strip.IsDisposed) return;
            try
            {
                var uri = new Uri(link);
                bool same = origin != null && uri.Scheme == origin.Scheme && uri.Authority == origin.Authority;
                using var response = same
                    ? await Get(link, ct)
                    : await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > 12_000_000) continue;
                using var input = await response.Content.ReadAsStreamAsync(ct);
                using var buffer = new MemoryStream();
                byte[] chunk = new byte[81920];
                int count;
                while ((count = await input.ReadAsync(chunk, ct)) > 0)
                {
                    if (buffer.Length + count > 12_000_000) throw new IOException("Screenshot too large.");
                    await buffer.WriteAsync(chunk.AsMemory(0, count), ct);
                }
                var bytes = buffer.ToArray();
                using var imageStream = new MemoryStream(bytes);
                using var image = Image.FromStream(imageStream);
                if (ct.IsCancellationRequested || strip.IsDisposed) return;
                strip.AddImage(new Bitmap(image, new Size(450, 252)), bytes);
                loaded++;
            }
            catch (OperationCanceledException) { return; }
            catch { /* Individual screenshots may be unavailable. */ }
        }
        if (!strip.IsDisposed && loaded == 0) strip.Visible = false;
    }

    static string HtmlText(string html)
    {
        string breaks = Regex.Replace(html, @"<br\s*/?>|</p>|</div>", "\n", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        string stripped = Regex.Replace(breaks, @"<[^>]+>", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(1));
        return Regex.Replace(WebUtility.HtmlDecode(stripped), @"[^\S\r\n]+", " ").Trim();
    }

    async Task LoadGamePage(Game game, CancellationToken ct)
    {
        if (!Regex.IsMatch(game.Id, "^[0-9a-fA-F]{16}$") || origin == null) return;
        try
        {
            if (!pageCache.TryGetValue(game.Id, out var page))
            {
                using var response = await Get($"/title/{game.Id}.html", ct);
                string html = await response.Content.ReadAsStringAsync(ct);
                if (html.Length > 8_000_000 || !html.Contains("title-hero", StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Game page unavailable.");
                string? Element(string cls) {
                    var m = Regex.Match(html, @"<(?<tag>p|a|dd)\b[^>]*class=""[^""]*\b" + cls + @"\b[^""]*""[^>]*>(?<body>.*?)</\k<tag>>",
                        RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(2));
                    return m.Success ? HtmlText(m.Groups["body"].Value) : null;
                }
                var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in Regex.Matches(html, @"<dt\b[^>]*class=""[^""]*fact-label[^""]*""[^>]*>(?<label>.*?)</dt>\s*<dd\b[^>]*>(?<value>.*?)</dd>",
                    RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(2)))
                {
                    string label = HtmlText(m.Groups["label"].Value).Trim();
                    string value = HtmlText(m.Groups["value"].Value).Trim();
                    if (label.Length > 0 && value.Length > 0) facts[label] = value;
                }
                var shots = new List<string>();
                foreach (Match m in Regex.Matches(html, @"<a\b[^>]*\bhref=""(?<src>[^""]+)""[^>]*>\s*<img\b(?=[^>]*class=""[^""]*title-screenshot[^""]*"")",
                    RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(2)))
                {
                    if (Uri.TryCreate(origin, WebUtility.HtmlDecode(m.Groups["src"].Value), out var uri) &&
                        (uri.Scheme == "https" || (uri.Scheme == "http" && uri.Authority == origin.Authority)))
                        shots.Add(uri.AbsoluteUri);
                }
                if (shots.Count == 0)
                foreach (Match m in Regex.Matches(html, @"<img\b(?=[^>]*class=""[^""]*title-screenshot[^""]*"")[^>]*\bsrc=""(?<src>[^""]+)""",
                    RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(2)))
                {
                    if (Uri.TryCreate(origin, WebUtility.HtmlDecode(m.Groups["src"].Value), out var uri) &&
                        (uri.Scheme == "https" || (uri.Scheme == "http" && uri.Authority == origin.Authority)))
                        shots.Add(uri.AbsoluteUri);
                }
                page = new GamePage(facts, Element("title-description"), shots.Distinct().ToList(), Element("title-publisher-link"));
                if (pageCache.Count >= 128) pageCache.Clear();
                pageCache[game.Id] = page;
            }
            if (!ct.IsCancellationRequested && !IsDisposed && DisplayedGame?.Id == game.Id)
                ShowCards(game, page);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!ct.IsCancellationRequested && !IsDisposed && DisplayedGame?.Id == game.Id)
                ShowCards(game, new GamePage(new(), "SLM's game page could not be read with this key or page format. Catalog information remains available.", new(), null));
        }
    }

    void SelectDetails(bool local)
    {
        if (showingLocal == local && ReferenceEquals(lastDisplayed, DisplayedGame)) return;
        showingLocal = local;
        ShowDetails();
    }

    void ShowDetails()
    {
        var g = DisplayedGame;
        lastDisplayed = g;
        manualScroll = false;
        cards.Top = 0;
        gameHeading.Text = g == null ? "Select a game" :
            (localBasePaths.ContainsKey(g.Id) ? "✓ Local · " : "") + g.Name;
        pageSelection?.Cancel();
        pageSelection?.Dispose();
        pageSelection = null;
        ShowCards(g);
        if (g != null && g.Data.Count > 0 && origin != null)
        {
            pageSelection = new CancellationTokenSource();
            _ = LoadGamePage(g, pageSelection.Token);
        }
        metadata.BeginUpdate();
        try
        {
            metadata.Nodes.Clear();
            if (g != null)
            {
                metadata.Nodes.Add(new TreeNode($"Title ID: {g.Id}"));
                foreach (var pair in g.Data)
                {
                    var node = MakeNode(pair.Key, pair.Value);
                    metadata.Nodes.Add(node);
                    if (pair.Key == "latestUpdate" || pair.Key.Contains("dlc", StringComparison.OrdinalIgnoreCase))
                        node.Expand();
                }
            }
        }
        finally { metadata.EndUpdate(); }
        _ = ShowBanner(g);
        details.Text = g == null ? "Select a title." : showingLocal && g.Data.Count == 0 ? $"{g.Name} | Local game" :
            $"{g.Name} | {g.Data["type"]} | {FormatSize(g.Data["size"]?.GetValue<long>() ?? 0)}" +
            (g.Data["latestUpdate"] is JsonObject up ? $" | Update {up["displayVersion"]}" : "");
        download.Enabled = bundle.Enabled = !showingLocal && g != null && operation == null;
        update.Visible = showUpdates.Checked;
        update.Enabled = !showingLocal && showUpdates.Checked && g?.Data["latestUpdate"] is JsonObject && operation == null;
    }

    static string FormatSize(long bytes) => $"{bytes / 1073741824.0:F2} GiB";
    static string SafeName(string value)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string(value.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
    }

    record GameDownload(string Url, string Type, string TitleId, string Kind, int Version, long Size);

    static GameDownload? DownloadEntry(JsonObject? data, string id, string kind)
    {
        if (data == null || string.IsNullOrWhiteSpace(data["downloadUrl"]?.ToString())) return null;
        string type = data["type"]?.ToString().ToLowerInvariant() ?? "";
        if (type is not ("nsp" or "nsz" or "xci" or "xcz"))
            throw new InvalidDataException("Unsupported file format for " + kind);
        return new GameDownload(data["downloadUrl"]!.ToString(), type, id, kind,
            data["version"]?.GetValue<int>() ?? 0, data["size"]?.GetValue<long>() ?? 0);
    }

    async Task DownloadGame(Game? droppedGame = null)
    {
        var game = droppedGame ?? list.SelectedItem as Game;
        if (game == null || operation != null) return;
        operation = new CancellationTokenSource();
        var ct = operation.Token;
        Busy(true);
        string? partial = null;
        int saved = 0, skipped = 0;
        try
        {
            var files = new List<GameDownload>();
            var baseFile = DownloadEntry(game.Data, game.Id, "base")
                ?? throw new InvalidDataException("No base download is available.");
            files.Add(baseFile);
            string updateId = ulong.TryParse(game.Id, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? (number | 0x800UL).ToString("X16") : game.Id;
            if (downloadMode.SelectedIndex is 1 or 3 && DownloadEntry(game.Data["latestUpdate"] as JsonObject, updateId, "update") is { } updateFile)
                files.Add(updateFile);
            if (downloadMode.SelectedIndex is 2 or 3 && game.Data["dlc"] is JsonObject dlcs)
                foreach (var entry in dlcs.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
                    if (DownloadEntry(entry.Value as JsonObject, entry.Key, "dlc") is { } dlcFile)
                        files.Add(dlcFile);

            string name = SafeName(game.Name);
            if (name.Length > 100) name = name[..100].TrimEnd(' ', '.');
            if (string.IsNullOrWhiteSpace(name)) name = game.Id;
            string directory = Path.Combine(Path.GetFullPath(folder.Text), name);
            Directory.CreateDirectory(directory);
            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var file = files[i];
                if (!Regex.IsMatch(file.TitleId, "^[0-9a-fA-F]{16}$"))
                    throw new InvalidDataException("Invalid title ID in catalog.");
                string version = file.Kind == "base" ? "" : $" [v{file.Version}]";
                if (file.Kind == "dlc") version += " [DLC]";
                string nativeType = PlayableFiles.NativeFormat(file.Type);
                string target = Path.Combine(directory, $"{name} [{file.TitleId}]{version}.{nativeType}");
                if (File.Exists(target))
                {
                    if (file.Type is "nsz" or "xcz") { skipped++; continue; }
                    if (file.Size > 0 && new FileInfo(target).Length == file.Size) { skipped++; continue; }
                    throw new IOException("A file already exists with a different or unknown size: " + target);
                }
                status.Text = $"Connecting · {i + 1}/{files.Count} · {file.Kind}";
                progress.Value = 0;
                using var response = await Get(file.Url, ct);
                long expected = response.Content.Headers.ContentLength ?? file.Size;
                var root = Path.GetPathRoot(directory);
                if (root != null && expected > 0 && new DriveInfo(root).AvailableFreeSpace < expected)
                    throw new IOException("Insufficient disk space.");
                partial = target + "." + Guid.NewGuid().ToString("N") + ".part";
                using (var input = await response.Content.ReadAsStreamAsync(ct))
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                {
                    byte[] buffer = new byte[131072];
                    long total = 0;
                    var watch = Stopwatch.StartNew();
                    long lastUpdate = 0;
                    int count;
                    while ((count = await input.ReadAsync(buffer.AsMemory(), ct)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, count), ct);
                        total += count;
                        if (watch.ElapsedMilliseconds - lastUpdate >= 150)
                        {
                            progress.Value = expected > 0 ? (int)Math.Min(100, total * 100.0 / expected) : 0;
                            status.Text = $"{game.Name} · {i + 1}/{files.Count} · {file.Kind} · {FormatSize(total)} / {(expected > 0 ? FormatSize(expected) : "unknown")} · {total / Math.Max(watch.Elapsed.TotalSeconds, .1) / 1048576:F1} MiB/s";
                            lastUpdate = watch.ElapsedMilliseconds;
                        }
                    }
                    await output.FlushAsync(ct);
                    if (expected > 0 && total != expected) throw new IOException("Download size mismatch.");
                }
                ct.ThrowIfCancellationRequested();
                await PlayableFiles.SaveAsync(partial, target, file.Type,
                    message => { status.Text = $"{game.Name} · {i + 1}/{files.Count} · {message}"; progress.Value = 0; }, ct, emulator.Text);
                partial = null;
                saved++;
            }
            progress.Value = 100;
            status.Text = $"Download complete · {game.Name} · {saved} saved, {skipped} already present · {directory}";
            _ = RefreshLocalInventory();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        { status.Text = $"Download cancelled. {saved} completed files retained."; }
        catch (Exception ex)
        {
            status.Text = $"Download failed after {saved} files: " + SafeError(ex);
            ErrorDetails.Show(this, status.Text);
        }
        finally
        {
            if (partial != null && File.Exists(partial))
            {
                try { File.Delete(partial); }
                catch { status.Text += " Partial file could not be removed."; }
            }
            operation.Dispose(); operation = null; Busy(false);
        }
    }

    async Task Download(string kind)
    {
        if (list.SelectedItem is not Game g || operation != null) return;
        operation = new CancellationTokenSource(); Busy(true);
        string? partial = null;
        try
        {
            var data = kind == "update" ? g.Data["latestUpdate"] as JsonObject : g.Data;
            string path = kind == "zip" ? $"/api/titles/{g.Id}/archive.zip" : data?["downloadUrl"]?.ToString()
                ?? throw new Exception("No download URL supplied.");
            string ext = kind == "zip" ? "zip" : data?["type"]?.ToString()?.ToLowerInvariant() ?? "bin";
            if (!new[] {"zip","nsp","nsz","xci","xcz"}.Contains(ext)) throw new Exception("Unsupported file type.");
            long expected = kind == "zip" ? 0 : data?["size"]?.GetValue<long>() ?? 0;
            var dir = Path.GetFullPath(folder.Text);
            Directory.CreateDirectory(dir);
            var name = SafeName(g.Name);
            if (name.Length > 100) name = name[..100];
            if (string.IsNullOrWhiteSpace(name)) name = g.Id;
            dir = Path.Combine(dir, name);
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, $"{name} [{g.Id}] {kind}.{ext}");
            if (File.Exists(dest)) throw new Exception("Destination already exists. Move it first to avoid overwriting.");
            using var response = await Get(path, operation.Token);
            expected = response.Content.Headers.ContentLength ?? expected;
            var root = Path.GetPathRoot(dir);
            if (root != null && new DriveInfo(root).AvailableFreeSpace < expected) throw new Exception("Insufficient disk space.");
            partial = dest + "." + Guid.NewGuid().ToString("N") + ".part";
            using var input = await response.Content.ReadAsStreamAsync(operation.Token);
            using var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[131072]; long total = 0;
            var watch = Stopwatch.StartNew();
            while (true)
            {
                int n = await input.ReadAsync(buffer, operation.Token);
                if (n == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, n), operation.Token);
                hash.AppendData(buffer, 0, n); total += n;
                progress.Value = expected > 0 ? (int)Math.Min(100, total * 100 / expected) : 0;
                status.Text = $"{FormatSize(total)} / {(expected > 0 ? FormatSize(expected) : "unknown")} | {total / Math.Max(watch.Elapsed.TotalSeconds, .1) / 1048576:F1} MiB/s";
            }
            await output.FlushAsync(operation.Token);
            output.Close();
            if (expected > 0 && total != expected) throw new Exception("Length mismatch. Incomplete download removed.");
            var digest = Convert.ToHexString(hash.GetHashAndReset());
            File.Move(partial, dest); partial = null;
            progress.Value = 100;
            status.Text = $"Saved {dest} | Transfer SHA-256 {digest} (no trusted source hash verified).";
        }
        catch (Exception ex) { status.Text = operation.IsCancellationRequested ? "Cancelled." : "Download failed: " + SafeError(ex); }
        finally {
            if (partial != null && File.Exists(partial)) { try { File.Delete(partial); } catch { status.Text += " Partial file could not be removed."; } }
            operation.Dispose(); operation = null; Busy(false);
        }
    }
}
