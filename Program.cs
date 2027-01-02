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

record Game(string Id, string Name, JsonObject Data, bool? LocalSwitch2 = null)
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
    readonly CheckBox showSwitch2 = new() { Text = "Switch 2", Checked = true, AutoSize = true };
    readonly CheckBox showSwitch1 = new() { Text = "Switch 1", Checked = true, AutoSize = true };
    CancellationTokenSource? metadataOperation;
    int catalogGeneration;
    readonly System.Windows.Forms.Timer scrollTimer = new() { Interval = 40 };
    GameFactCard? descriptionCard;
    ScreenshotGallery? gallery;
    long scrollStarts;
    bool manualScroll;
    static readonly Color WindowGray = Color.FromArgb(48, 53, 59);
    static readonly Color ListGray = Color.FromArgb(66, 72, 79);
    static readonly Color DetailGray = Color.FromArgb(25, 29, 34);
    static readonly Color SoftText = Color.FromArgb(211, 215, 220);
    bool dark;
    readonly TextBox server = new() { Text = "http://localhost:3000", Width = 260 };
    readonly RoundedButton launchSlm = new() { Text = "Open SLM", AutoSize = true };
    readonly RoundedButton openGamesFolder = new() { Text = "Open games folder", AutoSize = true };
    readonly RoundedButton openRyujinxFolder = new() { Text = "Open emulator folder", AutoSize = true };
    readonly TextBox key = new() { UseSystemPasswordChar = true, Width = 260 };
    readonly CheckBox remember = new() { Text = "Remember API key on this PC", Checked = true, AutoSize = true };
    readonly RoundedButton forget = new() { Text = "Forget API key", AutoSize = true };
    readonly TextBox consoleKey = new() { UseSystemPasswordChar = true, Width = 260 };
    readonly CheckBox rememberConsole = new() { Text = "Remember console key on this PC", Checked = true, AutoSize = true };
    readonly RoundedButton receiveConsole = new() { Text = "Receive from SLM", AutoSize = true };
    readonly RoundedButton inventoryConsole = new() { Text = "Scan local games", AutoSize = true };
    readonly RoundedButton forgetConsole = new() { Text = "Forget SLM key", AutoSize = true };
    readonly TextBox search = new() { Width = 260, PlaceholderText = "Search name or title ID" };
    readonly TextBox folder = new() { Width = 160, Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SLMDesktopConnector", "Downloads") };
    readonly TextBox emulator = new() { Width = 160, Text = "" };
    readonly TextBox folder2 = new() { Width = 160, Text = "" };
    readonly TextBox emulator2 = new() { Width = 160, Text = "" };
    readonly RoundedButton openGames2 = new() { Text = "Open games folder", AutoSize = true };
    readonly RoundedButton openEmulator2Folder = new() { Text = "Open emulator folder", AutoSize = true };
    readonly RoundedButton launch2 = new() { Text = "Open emulator", AutoSize = true };
    readonly RoundedButton inventory2 = new() { Text = "Scan local games", AutoSize = true };
    readonly Dictionary<string, string> consoleById = new(StringComparer.OrdinalIgnoreCase);
    bool? Platform(Game game) => game.LocalSwitch2 ??
        ConnectorRules.ResolvePlatform(consoleById.GetValueOrDefault(game.Id), null) ??
        ConnectorRules.ResolvePlatform(game.Data["console"]?.ToString(), game.Id);
    bool IsSwitch2(Game game) => Platform(game) == true;
    string LibraryKey(Game game) => Platform(game) is bool switch2
        ? ConnectorRules.LibraryKey(game.Id, switch2) : "unknown:" + game.Id;
    string DestinationFolder(bool? platform) => ConnectorRules.GameDestination(platform, folder.Text, folder2.Text);
    readonly RoundedListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly RoundedListBox localList = new() { Dock = DockStyle.Fill, IntegralHeight = false, AllowDrop = true };
    readonly RoundedButton playLocal = new() { Text = "Play game", AutoSize = true, Enabled = false };
    readonly RoundedButton deleteLocal = new() { Text = "Delete", AutoSize = true, Enabled = false };
    Dictionary<string, List<string>> localBasePaths = new(StringComparer.OrdinalIgnoreCase);
    bool deletingLocal;
    bool showingLocal;
    bool refreshingLocalSelection;
    bool refreshingCatalogSelection;
    // Keep the complete local inventory independent of what the UI displays.
    List<Game> localGames = new();
    int localUnidentified;
    Game? lastDisplayed;
    Game? DisplayedGame => showingLocal ? localList.SelectedItem as Game : list.SelectedItem as Game;
    readonly Label localHeading = new() { Text = "Local games (0)", AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly Label catalogHeading = new() { Text = "SLM catalog (0)", TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    CancellationTokenSource? localScan;
    readonly System.Windows.Forms.Timer localScanDelay = new() { Interval = 700 };
    readonly ArtworkBox banner = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(32, 32, 32) };
    readonly PictureBox cover = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(28, 35, 43) };
    readonly RoundedSurface viewport = new() { Dock = DockStyle.Fill, Padding = new Padding(0) };
    readonly FlowLayoutPanel cards = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(8) };
    readonly List<string> displayedInfoLines = new();
    readonly TreeView metadata = new() { Dock = DockStyle.Fill, HideSelection = false };
    readonly Label gameHeading = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold) };
    CancellationTokenSource? artworkSelection;
    CancellationTokenSource? pageSelection;
    readonly Dictionary<string, GamePage> pageCache = new();
    readonly Dictionary<string, GamePage> titlePageCache = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> titlePageNotes = new(StringComparer.OrdinalIgnoreCase);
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
    readonly RoundedButton launch = new() { Text = "Open emulator", AutoSize = true };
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
        Text = "SLM Connector — build 63";
        Width = 1100; Height = 780; MinimumSize = new Size(850, 600);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1, Padding = new Padding(8) };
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
            if (activePanel is ConsoleInventory inventory && inventory.IsReporting)
            { status.Text = "Wait for the PC inventory submission to finish."; return; }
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
            if (activePanel is ConsoleInventory inventory && inventory.IsReporting)
            { e.Cancel = true; status.Text = "Wait for the PC inventory submission to finish."; }
        };
        // Keep connection and platform settings side-by-side instead of stacking
        // all twelve rows above the game browser.
        int Scale(int px) => Math.Max(1, (int)Math.Round(px * DeviceDpi / 96.0));
        root.RowStyles[0].SizeType = SizeType.Absolute;
        root.RowStyles[0].Height = Scale(196);
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        TableLayoutPanel SettingsGrid(params int[] heights)
        {
            var grid = new TableLayoutPanel { AutoSize = false, Dock = DockStyle.Fill,
                ColumnCount = 4, RowCount = heights.Length + 1, Margin = new Padding(0, 0, 5, 0) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(83)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(86)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(86)));
            foreach (int height in heights) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(height)));
            // Absorb surplus height in a blank row, not the final input and buttons.
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            return grid;
        }
        var connectionSettings = SettingsGrid(20, 32, 32, 22, 32, 22, 32);
        var platformSettings = SettingsGrid(20, 32, 32, 20, 32, 32);
        var tips = new ToolTip();
        FormClosed += (_, _) => tips.Dispose();
        void CompactButton(RoundedButton button, string caption)
        {
            tips.SetToolTip(button, button.Text);
            button.Text = caption;
            button.AutoSize = false;
            button.Margin = new Padding(2);
            button.Dock = DockStyle.Fill;
            button.Size = new Size(Scale(82), Scale(28));
        }
        CompactButton(launchSlm, "Open SLM");
        CompactButton(forget, "Forget key");
        CompactButton(connect, "Load catalog");
        CompactButton(forgetConsole, "Forget key");
        CompactButton(receiveConsole, "Receive");
        foreach (var button in new[] { inventory2, inventoryConsole }) CompactButton(button, "Scan games");
        foreach (var button in new[] { openGames2, openGamesFolder, openEmulator2Folder, openRyujinxFolder }) CompactButton(button, "Open folder");
        foreach (var button in new[] { launch2, launch }) CompactButton(button, "Launch");
        void AddField(TableLayoutPanel grid, int row, string label, TextBox input, params Control[] buttons)
        {
            var caption = new Label { Text = label, AutoEllipsis = true, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(2, 0, 2, 0) };
            grid.Controls.Add(caption, 0, row);
            var surface = InputSurface(input, compact: true);
            surface.Dock = DockStyle.Fill;
            grid.Controls.Add(surface, 1, row);
            for (int i = 0; i < buttons.Length; i++) grid.Controls.Add(buttons[i], 2 + i, row);
        }
        void Heading(TableLayoutPanel grid, int row, string title)
        {
            var label = new Label { Text = title, AutoEllipsis = true, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold),
                Margin = new Padding(2, 0, 2, 0) };
            grid.Controls.Add(label, 0, row);
            grid.SetColumnSpan(label, 4);
        }
        void RememberRow(int row, CheckBox check, string caption)
        {
            tips.SetToolTip(check, check.Text);
            check.Text = caption;
            check.Margin = new Padding(3, 0, 0, 0);
            connectionSettings.Controls.Add(check, 1, row);
            connectionSettings.SetColumnSpan(check, 3);
        }
        Heading(connectionSettings, 0, "SLM Connection");
        AddField(connectionSettings, 1, "SLM server", server, launchSlm);
        AddField(connectionSettings, 2, "API key", key, forget, connect);
        RememberRow(3, remember, "Remember API key");
        AddField(connectionSettings, 4, "Console key", consoleKey, forgetConsole, receiveConsole);
        RememberRow(5, rememberConsole, "Remember console key");
        AddField(connectionSettings, 6, "Search", search);
        Heading(platformSettings, 0, "Switch 2");
        AddField(platformSettings, 1, "Game folder", folder2, inventory2, openGames2);
        AddField(platformSettings, 2, "Emulator", emulator2, launch2, openEmulator2Folder);
        Heading(platformSettings, 3, "Switch 1");
        AddField(platformSettings, 4, "Game folder", folder, inventoryConsole, openGamesFolder);
        AddField(platformSettings, 5, "Emulator", emulator, launch, openRyujinxFolder);
        header.Controls.Add(connectionSettings, 0, 0);
        header.Controls.Add(platformSettings, 1, 0);
        root.Controls.Add(header, 0, 0);
        var filter = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        // The theme toggle no longer consumes a row above the workspace.
        showSwitch2.Margin = showSwitch1.Margin = new Padding(4, 3, 8, 0);
        filter.Controls.AddRange(new Control[] { showSwitch2, showSwitch1 });
        root.Controls.Add(filter, 0, 1);
        CompactButton(themeButton, "Dark mode");
        // One clipped outer frame with full-height native splitters. The nested
        // splitter lets the local and catalog panes resize independently, while
        // the outside divider allocates space to the game inspector.
        int dividerWidth = Scale(8);
        int libraryMin = Scale(110);
        var workspaceSurface = new RoundedSurface { Dock = DockStyle.Fill, Margin = Padding.Empty,
            Padding = Padding.Empty, Tag = "workspaceSurface" };
        var split = new WorkspaceSplitter { Dock = DockStyle.Fill, Size = new Size(Scale(1100), Scale(500)),
            SplitterWidth = dividerWidth, SplitterDistance = Scale(630),
            Panel1MinSize = libraryMin * 2 + dividerWidth, Panel2MinSize = Scale(210),
            Margin = Padding.Empty, AccessibleName = "Resize libraries and game information" };
        var browsers = new WorkspaceSplitter { Dock = DockStyle.Fill, Size = new Size(Scale(630), Scale(500)),
            SplitterWidth = dividerWidth, SplitterDistance = Scale(295),
            Panel1MinSize = libraryMin, Panel2MinSize = libraryMin,
            Margin = Padding.Empty, AccessibleName = "Resize local library and SLM catalog" };
        tips.SetToolTip(split, "Drag to resize the library columns and game information");
        tips.SetToolTip(browsers, "Drag to resize the local library and SLM catalog");
        list.JoinWorkspace();
        localList.JoinWorkspace();
        list.BorderStyle = localList.BorderStyle = BorderStyle.None;
        localList.DrawMode = DrawMode.OwnerDrawFixed;
        localList.ItemHeight = list.ItemHeight;
        localList.DrawItem += DrawGame;
        CompactButton(playLocal, "Play game");
        CompactButton(deleteLocal, "Delete");
        browsers.Panel1.Controls.Add(localList);
        browsers.Panel2.Controls.Add(list);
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
        split.Panel1.Controls.Add(browsers);
        split.Panel1.Padding = split.Panel2.Padding = Padding.Empty;
        browsers.Panel1.Padding = browsers.Panel2.Padding = Padding.Empty;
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
        var discoverySurface = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(3), Tag = "detailSurface" };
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
        void FitHero()
        {
            inspector.RowStyles[0].Height = Math.Clamp(inspector.ClientSize.Height * 0.38f, Scale(115), Scale(245));
            hero.ColumnStyles[0].Width = Math.Clamp(hero.ClientSize.Width * 0.46f, Scale(95), Scale(240));
        }
        inspector.Resize += (_, _) => FitHero();
        gameHeading.Font = new Font(SystemFonts.DefaultFont.FontFamily, 16, FontStyle.Bold);
        gameHeading.TextAlign = ContentAlignment.MiddleLeft;
        inspector.Controls.Add(gameHeading, 0, 1);
        var pages = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        pages.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        pages.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var pageButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var infoButton = new RoundedButton { Text = "Game information", AutoSize = true };
        var rawButton = new RoundedButton { Text = "All metadata", AutoSize = true };
        foreach (var button in new[] { infoButton, rawButton })
        {
            CompactButton(button, button.Text);
            button.Dock = DockStyle.None;
            button.Size = new Size(Scale(122), Scale(28));
        }
        pageButtons.Controls.AddRange(new Control[] { infoButton, rawButton });
        var pageArea = new RoundedSurface { Dock = DockStyle.Fill, Padding = new Padding(3), Tag = "detailSurface" };
        pageArea.Controls.Add(metadata);
        viewport.Controls.Add(cards);
        pageArea.Controls.Add(viewport);
        var infoMenu = new ContextMenuStrip();
        var copyInfo = new ToolStripMenuItem("Copy info");
        infoMenu.Items.Add(copyInfo);
        var metadataMenu = new ContextMenuStrip();
        var copyMetadata = new ToolStripMenuItem("Copy metadata");
        metadataMenu.Items.Add(copyMetadata);
        infoMenu.Opening += (_, e) => { if (DisplayedGame == null) e.Cancel = true; };
        metadataMenu.Opening += (_, e) => { if (DisplayedGame == null) e.Cancel = true; };
        copyInfo.Click += (_, _) => {
            if (DisplayedGame is Game game)
                CopyToClipboard(game.Name + Environment.NewLine + string.Join(Environment.NewLine, displayedInfoLines));
        };
        copyMetadata.Click += (_, _) => {
            if (DisplayedGame is Game game)
            {
                var payload = new JsonObject {
                    ["titleId"] = game.Id, ["displayName"] = game.Name, ["catalog"] = game.Data.DeepClone(),
                    ["descriptionAvailable"] = !string.IsNullOrWhiteSpace(GetGamePage(game).Description),
                    ["screenshotCount"] = GetGamePage(game).Screenshots.Count,
                    ["titlePageStatus"] = titlePageNotes.GetValueOrDefault(game.Id) ?? (titlePageCache.ContainsKey(game.Id) ? "Read" : "Not requested")
                };
                CopyToClipboard(payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
        };
        viewport.ContextMenuStrip = infoMenu;
        cards.ContextMenuStrip = infoMenu;
        metadata.ContextMenuStrip = metadataMenu;
        cards.ControlAdded += (_, e) => {
            if (e.Control == null) return;
            e.Control.ContextMenuStrip = infoMenu;
            foreach (Control child in e.Control.Controls) child.ContextMenuStrip = infoMenu;
        };
        FormClosed += (_, _) => { infoMenu.Dispose(); metadataMenu.Dispose(); };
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
        workspaceSurface.Controls.Add(split);
        // All headings live outside the single rounded workspace. Position
        // them using the actual splitter widths, including after dragging.
        var workspace = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Margin = Padding.Empty, Padding = Padding.Empty };
        workspace.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(25)));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var headings = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var inspectorHeading = new Label { Text = "Game information", TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        foreach (var label in new[] { localHeading, catalogHeading, inspectorHeading })
        {
            label.Padding = new Padding(Scale(6), 0, Scale(3), 0);
            headings.Controls.Add(label);
        }
        void AlignHeadings()
        {
            int catalogX = browsers.Panel2.Left;
            int infoX = split.Panel2.Left;
            localHeading.SetBounds(0, 0, Math.Max(0, browsers.Panel1.Width), headings.Height);
            catalogHeading.SetBounds(catalogX, 0, Math.Max(0, browsers.Panel2.Width), headings.Height);
            inspectorHeading.SetBounds(infoX, 0, Math.Max(0, headings.Width - infoX), headings.Height);
        }
        headings.Resize += (_, _) => AlignHeadings();
        split.SplitterMoved += (_, _) => AlignHeadings();
        browsers.SplitterMoved += (_, _) => AlignHeadings();
        split.Panel1.SizeChanged += (_, _) => AlignHeadings();
        browsers.Panel1.SizeChanged += (_, _) => AlignHeadings();
        browsers.Panel2.SizeChanged += (_, _) => AlignHeadings();
        workspace.Controls.Add(headings, 0, 0);
        workspace.Controls.Add(workspaceSurface, 0, 1);
        root.Controls.Add(workspace, 0, 2);
        Shown += (_, _) => AlignHeadings();
        // Keep local and catalog actions outside the frame, so their buttons
        // never shorten one of the three content panes.
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        actions.Controls.Add(details); actions.SetFlowBreak(details, true);
        CompactButton(download, "Download");
        CompactButton(cancel, "Cancel");
        foreach (var button in new[] { playLocal, deleteLocal, download, cancel })
            button.Dock = DockStyle.None;
        downloadMode.Margin = new Padding(2);
        downloadMode.Anchor = AnchorStyles.None;
        actions.Controls.AddRange(new Control[] { playLocal, deleteLocal, downloadMode, download, cancel });
        root.Controls.Add(actions, 0, 4);
        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(90)));
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(24)));
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, Scale(38)));
        progress.Anchor = AnchorStyles.Left;
        progress.Height = Scale(20);
        status.Dock = DockStyle.Fill;
        themeButton.Dock = DockStyle.None;
        themeButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        bottom.Controls.Add(progress, 0, 0);
        bottom.Controls.Add(status, 0, 1);
        bottom.Controls.Add(themeButton, 1, 1);
        root.Controls.Add(bottom, 0, 5);
        // Match the progress track to the actual left and right edges of
        // the action buttons, even when DPI or the window size changes.
        void AlignProgress()
        {
            int left = Math.Max(0, actions.Left + playLocal.Left - bottom.Left);
            int right = new Control[] { playLocal, deleteLocal, downloadMode, download, cancel }.Max(c => c.Right);
            int width = Math.Max(1, right - playLocal.Left);
            var margin = new Padding(left, Scale(2), 0, Scale(2));
            if (progress.Margin != margin) progress.Margin = margin;
            if (progress.Width != width) progress.Width = width;
        }
        actions.Layout += (_, _) => AlignProgress();
        cancel.LocationChanged += (_, _) => AlignProgress();
        cancel.SizeChanged += (_, _) => AlignProgress();
        bottom.LocationChanged += (_, _) => AlignProgress();
        Shown += (_, _) => AlignProgress();
        var saved = Preferences.Load();
        if (saved != null)
        {
            server.Text = saved.Server ?? server.Text;
            folder.Text = saved.Folder ?? folder.Text;
            emulator.Text = saved.Emulator ?? emulator.Text;
            folder2.Text = saved.Switch2Folder ?? "";
            emulator2.Text = saved.Switch2Emulator ?? "";
        }
        showSwitch2.Checked = saved?.ShowSwitch2 ?? true;
        showSwitch1.Checked = saved?.ShowSwitch1 ?? true;
        downloadMode.Items.AddRange(DownloadModes);
        downloadMode.SelectedIndex = Array.IndexOf(DownloadModes, saved?.DownloadMode ?? "All files");
        if (downloadMode.SelectedIndex < 0) downloadMode.SelectedIndex = 3;
        remember.Checked = saved?.RememberApi ?? true;
        rememberConsole.Checked = saved?.RememberConsole ?? true;
        dark = saved?.Dark ?? false;
        void SizeButtons(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (child is RoundedButton button && button.AutoSize)
                {
                    button.AutoSize = false;
                    button.Size = new Size((int)Math.Round(146 * DeviceDpi / 96.0), UiMetrics.ControlHeight(DeviceDpi));
                }
                SizeButtons(child);
            }
        }
        SizeButtons(root);
        downloadMode.FlatStyle = FlatStyle.Flat;
        downloadMode.DrawMode = DrawMode.OwnerDrawFixed;
        downloadMode.DrawItem += (_, e) => {
            if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool selected = !edit && (e.State & DrawItemState.Selected) != 0;
            Color background = selected
                ? (dark ? Color.FromArgb(79, 108, 128) : SystemColors.Highlight)
                : (dark ? ListGray : SystemColors.Window);
            Color foreground = selected ? Color.White : (dark ? SoftText : SystemColors.WindowText);
            using var brush = new SolidBrush(background);
            e.Graphics.FillRectangle(brush, e.Bounds);
            string text = e.Index >= 0 && e.Index < downloadMode.Items.Count
                ? (downloadMode.GetItemText(downloadMode.Items[e.Index]) ?? "") : (downloadMode.Text ?? "");
            TextRenderer.DrawText(e.Graphics, text, e.Font ?? Font, e.Bounds, foreground,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (!edit) e.DrawFocusRectangle();
        };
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
        viewport.Resize += (_, _) => ResizeViewport();
        viewport.MouseWheel += (_, e) => { StopAutoScroll(); MoveDetails(-e.Delta / 3); };
        void SavePathSettings()
        {
            try { SavePreferences(); } catch (Exception ex) { status.Text = "Could not save path settings: " + ex.Message; }
        }
        void BrowseGameFolder(TextBox field)
        {
            if (!field.Enabled) return;
            try
            {
                using var picker = new FolderBrowserDialog
                {
                    Description = "Select your game folder",
                    UseDescriptionForTitle = true,
                    ShowNewFolderButton = true
                };
                string current = field.Text.Trim();
                if (Directory.Exists(current)) picker.SelectedPath = current;
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                field.Text = picker.SelectedPath;
                SavePathSettings();
            }
            catch (Exception ex) { status.Text = "Could not select game folder: " + ex.Message; }
        }
        void BrowseEmulator(TextBox field)
        {
            if (!field.Enabled) return;
            try
            {
                using var picker = new OpenFileDialog
                {
                    Title = "Select the emulator executable",
                    Filter = "Windows executables (*.exe)|*.exe|All files (*.*)|*.*",
                    CheckFileExists = true,
                    Multiselect = false
                };
                string current = field.Text.Trim();
                if (File.Exists(current))
                {
                    picker.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(current));
                    picker.FileName = Path.GetFileName(current);
                }
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                field.Text = picker.FileName;
                SavePathSettings();
            }
            catch (Exception ex) { status.Text = "Could not select Ryujinx executable: " + ex.Message; }
        }
        var pathTips = new ToolTip();
        foreach (var field in new[] { folder, folder2, emulator, emulator2 })
        {
            bool isFolder = field == folder || field == folder2;
            void Browse() { if (isFolder) BrowseGameFolder(field); else BrowseEmulator(field); }
            field.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Browse(); };
            field.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Browse(); } };
            field.Leave += (_, _) => SavePathSettings();
            pathTips.SetToolTip(field, "Click or press Enter to browse, or type a path.");
        }
        FormClosed += (_, _) => pathTips.Dispose();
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
            if (!Directory.Exists(folder.Text.Trim()) && !Directory.Exists(folder2.Text.Trim())) { status.Text = "Choose an existing game folder first."; return; }
            try
            {
                SaveConsoleKey();
                var receiver = new PushReceiver(server.Text, consoleKey.Text, folder.Text, dark, emulator.Text, folder2.Text, emulator2.Text, id =>
                    ConnectorRules.ResolvePlatform(consoleById.GetValueOrDefault(id), null) ??
                    (games.FirstOrDefault(g => g.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is Game title ? Platform(title) : null));
                receiver.FileSaved += (_, _) => { _ = RefreshLocalInventory(); };
                receiver.CloseRequested += (_, _) => HideInline();
                ShowInline(receiver);
                if (ReferenceEquals(activePanel, receiver)) _ = receiver.StartListening();
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        void ShowInventory()
        {
            if (string.IsNullOrWhiteSpace(consoleKey.Text))
            { status.Text = "Enter this PC connector's existing SLM console key first."; return; }
            if (!Directory.Exists(folder.Text.Trim()) || !Directory.Exists(folder2.Text.Trim()))
            { status.Text = "Configure both Switch 2 and Switch 1 game folders before updating the PC inventory."; return; }
            if (activePanel is ConsoleInventory existing && existing.IsReporting)
            { status.Text = "Wait for the PC inventory submission to finish."; return; }
            if (activePanel is PushReceiver receiver && receiver.IsTransferring)
            { status.Text = "Stop the active transfer before scanning inventory."; return; }
            var inventory = new ConsoleInventory(server.Text, folder2.Text, folder.Text, dark, consoleKey.Text);
            inventory.CloseRequested += (_, _) => HideInline();
            ShowInline(inventory);
        }
        inventoryConsole.Click += (_, _) => ShowInventory();
        downloadMode.SelectedIndexChanged += (_, _) => {
            try { SavePreferences(); } catch (Exception ex) { status.Text = ex.Message; }
        };
        connect.Click += async (_, _) => await LoadCatalog();
        search.TextChanged += (_, _) => Filter();
        void PlatformFiltersChanged()
        {
            Filter();
            try { SavePreferences(); } catch (Exception ex) { status.Text = ex.Message; }
        }
        showSwitch2.CheckedChanged += (_, _) => PlatformFiltersChanged();
        showSwitch1.CheckedChanged += (_, _) => PlatformFiltersChanged();
        localScanDelay.Tick += async (_, _) => { localScanDelay.Stop(); await RefreshLocalInventory(); };
        foreach (var field in new[] { folder, folder2 })
            field.TextChanged += (_, _) => { localScanDelay.Stop(); localScanDelay.Start(); };
        Shown += async (_, _) => await RefreshLocalInventory();
        list.SelectedIndexChanged += (_, _) => {
            if (refreshingCatalogSelection) return;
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
        openGames2.Click += (_, _) => OpenFolder(folder2.Text.Trim());
        openEmulator2Folder.Click += (_, _) => {
            try {
                if (string.IsNullOrWhiteSpace(emulator2.Text)) throw new FileNotFoundException("Select the Switch 2 emulator first.");
                OpenFolder(Path.GetDirectoryName(Path.GetFullPath(emulator2.Text.Trim())) ?? "");
            } catch (Exception ex) { status.Text = ex.Message; }
        };
        launch2.Click += (_, _) => {
            try { if (!File.Exists(emulator2.Text.Trim())) throw new FileNotFoundException("Switch 2 emulator not found.");
                Process.Start(new ProcessStartInfo(emulator2.Text.Trim()) { UseShellExecute = true }); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        inventory2.Click += (_, _) => ShowInventory();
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

    internal static Control InputSurface(TextBox input, bool compact = false)
    {
        int width = input.Width;
        var surface = new RoundedSurface { Width = width, Tag = "inputSurface", Margin = new Padding(3, compact ? 2 : 3, 3, compact ? 2 : 3) };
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
            surface.Height = compact ? Math.Max(input.PreferredHeight + 6, (int)Math.Round(28 * surface.DeviceDpi / 96.0)) : UiMetrics.ControlHeight(surface.DeviceDpi);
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

    void SavePreferences() => Preferences.Save(new Preferences(server.Text.Trim(), folder.Text.Trim(), emulator.Text.Trim(),
        dark, true, "", downloadMode.SelectedItem?.ToString() ?? "All files", remember.Checked, rememberConsole.Checked,
        folder2.Text.Trim(), emulator2.Text.Trim(), showSwitch2.Checked, showSwitch1.Checked));

    async Task LoadLibraryMetadataInBackground(int generation)
    {
        var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        metadataOperation = cancellation;
        try
        {
            using var response = await Get("/export/library.json", cancellation.Token).ConfigureAwait(false);
            using var stream = await response.Content.ReadAsStreamAsync(cancellation.Token).ConfigureAwait(false);
            var rows = await JsonNode.ParseAsync(stream, cancellationToken: cancellation.Token).ConfigureAwait(false) as JsonArray
                ?? throw new InvalidDataException("Unexpected library export format.");
            var metadata = new Dictionary<string, GamePage>(StringComparer.OrdinalIgnoreCase);
            var consoles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows.OfType<JsonObject>())
            {
                cancellation.Token.ThrowIfCancellationRequested();
                string? id = row["id"]?.ToString();
                if (id == null || !Regex.IsMatch(id, "^[0-9a-fA-F]{16}$")) continue;
                if (!string.IsNullOrWhiteSpace(row["console"]?.ToString())) consoles[id] = row["console"]!.ToString();
                if (origin is Uri address) metadata[id] = GameMetadata.FromJson(row, address);
            }
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() => {
                if (IsDisposed || generation != catalogGeneration) return;
                pageCache.Clear();
                foreach (var pair in metadata) pageCache[pair.Key] = pair.Value;
                consoleById.Clear();
                foreach (var pair in consoles) consoleById[pair.Key] = pair.Value;
                _ = RefreshLocalInventory();
                Filter();
                ShowDetails();
            }));
        }
        catch (Exception)
        {
            // Optional metadata must never block catalog browsing.
        }
        finally
        {
            // The UI thread owns cancellation and disposal.
            if (!IsDisposed && IsHandleCreated)
            {
                try { BeginInvoke(new Action(() => {
                    if (ReferenceEquals(metadataOperation, cancellation)) metadataOperation = null;
                    cancellation.Dispose();
                })); }
                catch (InvalidOperationException) { cancellation.Dispose(); }
            }
            else cancellation.Dispose();
        }
    }

    void ApplyTheme()
    {
        Color window = dark ? WindowGray : SystemColors.Control;
        Color foreground = dark ? SoftText : SystemColors.ControlText;
        void Visit(Control control)
        {
            if (control == cards) return;
            if (control is WorkspaceSplitter divider)
            {
                divider.BackColor = dark ? Color.FromArgb(83, 91, 99) : Color.FromArgb(189, 197, 204);
                divider.ForeColor = dark ? SoftText : Color.FromArgb(85, 100, 112);
                foreach (Control child in divider.Controls) Visit(child);
                divider.Invalidate();
                return;
            }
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
                control.BackColor = dark ? ListGray : SystemColors.Window;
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
                control.BackColor = dark ? ListGray : SystemColors.Window;
                control.ForeColor = dark ? SoftText : SystemColors.WindowText;
            }
            if (control is ComboBox combo)
            {
                combo.BackColor = dark ? ListGray : SystemColors.Window;
                combo.ForeColor = dark ? SoftText : SystemColors.WindowText;
                combo.Invalidate();
            }
            if (control is TextBox textBox) textBox.BorderStyle = BorderStyle.None;
            if (control is SoftProgress bar) { bar.BackColor = window; bar.SetTheme(dark); }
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
        list.BorderStyle = localList.BorderStyle = BorderStyle.None;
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
            ShowCards(game, GetGamePage(game));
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
        if (descriptionCard == null || manualScroll) return;
        scrollStarts = Environment.TickCount64 + 5000;
        scrollTimer.Start();
    }

    void ResizeViewport()
    {
        if (viewport.ClientSize.Width < 1) return;
        int width = viewport.ClientSize.Width;
        int Scale(int n) => Math.Max(1, (int)Math.Round(n * DeviceDpi / 96.0));
        int gap = Scale(5);
        int available = Math.Max(1, width - cards.Padding.Horizontal);
        int columns = Math.Clamp(available / Scale(165), 1, 5);
        int unit = available / columns;
        cards.SuspendLayout();
        try
        {
            // Set maximum first when shrinking, minimum first when growing.
            cards.MinimumSize = Size.Empty;
            cards.MaximumSize = new Size(width, 0);
            cards.MinimumSize = new Size(width, 0);
            cards.Width = width;
            cards.BackColor = viewport.BackColor;
            var row = new List<GameFactCard>();
            int used = 0, rowHeight = 0;
            void FinishRow()
            {
                if (row.Count == 0) return;
                foreach (var item in row) item.Height = rowHeight;
                cards.SetFlowBreak(row[^1], true);
                row.Clear();
                used = rowHeight = 0;
            }
            foreach (Control child in cards.Controls)
            {
                child.Margin = new Padding(gap);
                if (child is GameFactCard card)
                {
                    int span = card.ColumnSpan(columns);
                    if (used + span > columns) FinishRow();
                    cards.SetFlowBreak(card, false);
                    rowHeight = Math.Max(rowHeight, card.FitWidth(unit * span - gap * 2));
                    row.Add(card);
                    used += span;
                    if (used == columns) FinishRow();
                }
                else
                {
                    FinishRow();
                    child.Width = Math.Max(1, available - gap * 2);
                    cards.SetFlowBreak(child, true);
                }
            }
            FinishRow();
        }
        finally { cards.ResumeLayout(true); }
        MoveDetails(0);
    }

    void MoveDetails(int delta)
    {
        int max = Math.Max(0, cards.Height - viewport.ClientSize.Height);
        cards.Top = -Math.Clamp(-cards.Top + delta, 0, max);
    }

    void ScrollDescription()
    {
        if (manualScroll || descriptionCard == null || descriptionCard.IsDisposed || !viewport.Visible)
        { scrollTimer.Stop(); return; }
        if (Environment.TickCount64 < scrollStarts) return;
        int target = Math.Max(0, descriptionCard.Bottom + 12 - viewport.ClientSize.Height);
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
        folder2.Enabled = emulator2.Enabled = emulator.Enabled = inventory2.Enabled = !busy;
        showSwitch2.Enabled = showSwitch1.Enabled = !busy;
        list.Enabled = search.Enabled = downloadMode.Enabled = !busy;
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
            metadataOperation?.Cancel();
            int generation = ++catalogGeneration;
            pageSelection?.Cancel();
            pageCache.Clear();
            titlePageCache.Clear();
            titlePageNotes.Clear();
            consoleById.Clear();
            status.Text = "Loading catalog…";
            using var catalogTimeout = CancellationTokenSource.CreateLinkedTokenSource(operation.Token);
            catalogTimeout.CancelAfter(TimeSpan.FromSeconds(90));
            using var response = await Get("/api/titles", catalogTimeout.Token);
            using var stream = await response.Content.ReadAsStreamAsync(catalogTimeout.Token);
            var obj = await JsonNode.ParseAsync(stream, cancellationToken: catalogTimeout.Token) as JsonObject
                ?? throw new Exception("Unexpected catalog format.");
            var loaded = new List<Game>();
            foreach (var item in obj)
            {
                if (item.Value is not JsonObject data) continue;
                var names = data["name"] as JsonObject;
                string name = ConnectorRules.SelectName(names, item.Key);
                loaded.Add(new Game(item.Key, name, data));
            }
            games = loaded.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Filter();
            _ = RefreshLocalInventory();
            status.Text = $"Loaded {games.Count:N0} titles.";
            _ = LoadLibraryMetadataInBackground(generation);
            try { SavePreferences(); }
            catch (Exception ex) { status.Text += " Settings could not be saved: " + ex.Message; }
            if (remember.Checked)
            {
                try { Credentials.Save(server.Text, token); status.Text += " Key saved in Windows Credential Manager."; }
                catch (Exception ex) { status.Text += " Key could not be saved: " + ex.Message; }
            }
        }
        catch (OperationCanceledException) when (!operation.IsCancellationRequested)
        { status.Text = "Catalog request timed out. Check the SLM server and try again."; }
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
        if (localList.SelectedItem is not Game game || !localBasePaths.TryGetValue(LibraryKey(game), out var paths)) return;
        try
        {
            string executable = (IsSwitch2(game) ? emulator2 : emulator).Text.Trim();
            if (!File.Exists(executable)) throw new FileNotFoundException("Select the emulator executable for this platform first.");
            string? path = ConnectorRules.SelectLocalLaunchFile(paths);
            if (path == null) throw new IOException("No playable NSP, XCI, NUP or NX file was found. Convert compressed files first.");
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            start.ArgumentList.Add(path);
            Process.Start(start);
            status.Text = "Launching " + Path.GetFileName(path) + " with the configured emulator.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Play game", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    async Task DeleteLocalGame()
    {
        if (operation != null || deletingLocal || localList.SelectedItem is not Game game ||
            !localBasePaths.TryGetValue(LibraryKey(game), out var paths)) return;
        deletingLocal = true;
        deleteLocal.Enabled = false;
        try
        {
            string root = (IsSwitch2(game) ? folder2 : folder).Text.Trim();
            var copies = paths.ToList();
            var candidates = game.Id.StartsWith("local:", StringComparison.Ordinal) ? copies :
                await Task.Run(() => LocalGameActions.FindRelatedFiles(root, game.Id, copies));
            if (IsDisposed || operation != null) return;
            var selected = LocalGameActions.ConfirmDelete(this, game.Name, candidates, copies);
            if (selected.Count == 0) return;
            bool allSelected = selected.Count == candidates.Count;
            var result = await Task.Run(() => LocalGameActions.DeleteFiles(root, selected, allSelected));
            status.Text = $"Deleted {selected.Count - result.Errors.Count} file(s) for {game.Name}; " +
                $"{result.FoldersRemoved} empty game folder(s) removed.";
            if (result.Errors.Count > 0 || result.FolderWarnings.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors.Concat(result.FolderWarnings)),
                    "Delete results", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
        var roots = new[] { (Path: folder.Text.Trim(), Switch2: false), (Path: folder2.Text.Trim(), Switch2: true) };
        var catalog = games.GroupBy(g => g.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        localHeading.Text = $"Local games ({localList.Items.Count:N0}) · scanning";
        try
        {
            var result = await Task.Run(() => {
                var found = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
                var paths = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                int unidentified = 0;
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint };
                // The configured roots define the platform. Never infer a platform from
                // an extension when the same file is encountered in overlapping roots.
                var configured = roots.Where(r => !string.IsNullOrWhiteSpace(r.Path) && Directory.Exists(r.Path))
                    .Select(r => (Path: Path.TrimEndingDirectorySeparator(Path.GetFullPath(r.Path)), r.Switch2))
                    .OrderByDescending(r => r.Path.Length).ToArray();
                if (configured.Length == 2 && string.Equals(configured[0].Path, configured[1].Path, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Choose different game folders for Switch and Switch 2.");
                foreach (var root in configured)
                {
                    foreach (string path in Directory.EnumerateFiles(root.Path, "*", options))
                    {
                        ct.ThrowIfCancellationRequested();
                        string ext = Path.GetExtension(path).ToLowerInvariant();
                        if (ext is not (".nsp" or ".nsz" or ".xci" or ".xcz" or ".nup" or ".nx")) continue;
                        string fullPath = Path.GetFullPath(path);
                        if (!visited.Add(fullPath)) continue;
                        string filename = Path.GetFileNameWithoutExtension(path);
                        var match = Regex.Match(filename, @"\[([0-9a-fA-F]{16})\]");
                        bool nativeNup = ext is ".nup" or ".nx";
                        string? id = ConnectorRules.LocalBaseId(match.Success ? match.Groups[1].Value : null, nativeNup);
                        if (filename.Contains("[DLC]", StringComparison.OrdinalIgnoreCase)) continue;
                        if (id == null)
                        {
                            if (match.Success || !nativeNup) { unidentified++; continue; }
                            id = "local:" + Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant())));
                        }
                        string key = ConnectorRules.LibraryKey(id, root.Switch2);
                        if (!paths.TryGetValue(key, out var copies)) paths[key] = copies = new List<string>();
                        copies.Add(fullPath);
                        if (catalog.TryGetValue(id, out var known)) found[key] = known with { LocalSwitch2 = root.Switch2 };
                        else
                        {
                            string name = Regex.Replace(filename, @"\[[^\]]*\]", "").Trim(' ', '-', '_', '.');
                            found[key] = new Game(id, string.IsNullOrWhiteSpace(name) ? id : name, new JsonObject(), root.Switch2);
                        }
                    }
                }
                return (found, paths, unidentified);
            }, ct);
            ct.ThrowIfCancellationRequested();
            if (IsDisposed) return;
            localBasePaths = result.paths;
            localGames = result.found.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            localUnidentified = result.unidentified;
            FilterLocalGames();
            list.Invalidate();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                localGames.Clear();
                localUnidentified = 0;
                FilterLocalGames();
                localHeading.Text = "Local scan failed: " + ex.Message;
            }
        }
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
        int tile = Math.Clamp(e.Bounds.Width / 3, 28, 76);
        var bounds = new Rectangle(e.Bounds.X + 3, e.Bounds.Y + (e.Bounds.Height - tile) / 2, tile, tile);
        if (url != null && artwork.TryGetValue(url, out var image) && image != null)
            e.Graphics.DrawImage(image, bounds);
        else
        {
            e.Graphics.FillRectangle(SystemBrushes.ControlDark, bounds);
            if (url != null && !artwork.ContainsKey(url) && pendingArtwork.Add(url))
                _ = LoadArtwork(url);
        }
        int textOffset = tile + 10;
        var textBounds = new Rectangle(e.Bounds.X + textOffset, e.Bounds.Y + 3, Math.Max(1, e.Bounds.Width - textOffset - 3), Math.Max(1, e.Bounds.Height - 6));
        bool narrow = e.Bounds.Width < 220;
        TextRenderer.DrawText(e.Graphics, narrow ? game.Name : game.ToString(), e.Font ?? source.Font, textBounds, dark ? SoftText : e.ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
            (narrow ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine));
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

    bool MatchesPlatformFilter(Game game) =>
        ConnectorRules.ShowInCatalog(Platform(game), showSwitch2.Checked, showSwitch1.Checked);

    void FilterLocalGames(bool refreshDetails = true, bool scanning = false)
    {
        string q = search.Text;
        string? selectedKey = localList.SelectedItem is Game selected ? LibraryKey(selected) : null;
        refreshingLocalSelection = true;
        localList.BeginUpdate();
        try
        {
            localList.Items.Clear();
            foreach (var game in localGames.Where(g => MatchesPlatformFilter(g) && ConnectorRules.MatchesSearch(g.Name, g.Id, q)))
            {
                int index = localList.Items.Add(game);
                if (selectedKey != null && LibraryKey(game) == selectedKey)
                    localList.SelectedIndex = index;
            }
        }
        finally { localList.EndUpdate(); refreshingLocalSelection = false; }
        if (showingLocal && localList.SelectedItem is not Game) showingLocal = false;
        localHeading.Text = $"Local games ({localList.Items.Count:N0})" +
            (scanning ? " · scanning" :
                localUnidentified > 0 ? $" · {localUnidentified:N0} unrecognized files (all folders)" : "");
        if (refreshDetails) ShowDetails();
    }

    void Filter()
    {
        string q = search.Text.Trim();
        string? selectedId = list.SelectedItem is Game selected ? selected.Id : null;
        refreshingCatalogSelection = true;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var g in games.Where(g => MatchesPlatformFilter(g) &&
                ConnectorRules.MatchesSearch(g.Name, g.Id, q)))
            {
                int index = list.Items.Add(g);
                if (selectedId != null && g.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase))
                    list.SelectedIndex = index;
            }
        }
        finally { list.EndUpdate(); refreshingCatalogSelection = false; }
        catalogHeading.Text = $"SLM catalog ({list.Items.Count:N0})";
        FilterLocalGames(refreshDetails: false, scanning: localScan != null);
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

    void CopyToClipboard(string text)
    {
        try { Clipboard.SetText(text); status.Text = "Copied to clipboard."; }
        catch (System.Runtime.InteropServices.ExternalException) { status.Text = "Clipboard unavailable. Try copying again."; }
    }

    GamePage GetGamePage(Game game)
    {
        titlePageCache.TryGetValue(game.Id, out var titlePage);
        pageCache.TryGetValue(game.Id, out var exported);
        return GameMetadata.Merge(titlePage, origin != null ? GameMetadata.FromJson(game.Data, origin) : null, exported);
    }

    async Task LoadGamePage(Game game, CancellationToken ct)
    {
        var address = origin;
        int generation = catalogGeneration;
        if (address == null) return;
        void Note(string message)
        {
            if (ct.IsCancellationRequested || IsDisposed || generation != catalogGeneration) return;
            titlePageNotes[game.Id] = message;
            if (DisplayedGame is Game selected && selected.Id.Equals(game.Id, StringComparison.OrdinalIgnoreCase))
                ShowCards(selected, GetGamePage(selected));
        }
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await Get($"/title/{game.Id}.html", timeout.Token);
            if (response.Content.Headers.ContentLength > 8_000_000) { Note("SLMW title page exceeds the size limit."); return; }
            using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[32768];
            int count;
            while ((count = await input.ReadAsync(chunk.AsMemory(), timeout.Token)) > 0)
            {
                if (buffer.Length + count > 8_000_000) { Note("SLMW title page exceeds the size limit."); return; }
                buffer.Write(chunk, 0, count);
            }
            string html = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
            var parsed = await Task.Run(() => GameMetadata.FromHtml(html, address), timeout.Token);
            if (ct.IsCancellationRequested || IsDisposed || generation != catalogGeneration) return;
            if (parsed == null) { Note("SLMW returned a different page format or login page."); return; }
            if (titlePageCache.Count >= 128) titlePageCache.Clear();
            titlePageCache[game.Id] = parsed;
            titlePageNotes.Remove(game.Id);
            if (DisplayedGame is Game selected && selected.Id.Equals(game.Id, StringComparison.OrdinalIgnoreCase))
                ShowCards(selected, GetGamePage(selected));
        }
        catch (OperationCanceledException) { if (!ct.IsCancellationRequested) Note("SLMW title page timed out."); }
        catch (HttpRequestException ex)
        {
            Note(ex.StatusCode is { } code ? $"SLMW title page unavailable (HTTP {(int)code})." : "SLMW title page request failed.");
        }
        catch (Exception) { Note("SLMW title page could not be read."); }
    }

    void ShowCards(Game? game, GamePage? page = null)
    {
        displayedInfoLines.Clear();
        scrollTimer.Stop();
        descriptionCard = null;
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
                displayedInfoLines.Add(label + ": " + value);
                cards.Controls.Add(new GameFactCard(label, value, dark));
            }
            string? Field(params string[] names)
            {
                foreach (string name in names)
                    if (DisplayValue(data[name]) is string value && !string.IsNullOrWhiteSpace(value)) return value;
                return null;
            }
            string? Fact(string label, params string[] names) =>
                page != null && page.Facts.TryGetValue(label, out var value) ? value : Field(names);
            Card("Platform", ConnectorRules.PlatformName(Platform(game)));
            Card("Title ID", game.Id.StartsWith("local:", StringComparison.Ordinal) ? "Unknown" : game.Id);
            if (localBasePaths.ContainsKey(LibraryKey(game))) Card("Local library", "Available");
            if (showingLocal && localBasePaths.TryGetValue(LibraryKey(game), out var localFiles))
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
                        .Contains(fact.Key, StringComparer.OrdinalIgnoreCase))
                        Card(fact.Key, fact.Value);
            }
            if (page == null || !page.Facts.ContainsKey("Required firmware"))
                Card("System version (raw)", Field("requiredSystemVersion"));
            if (data["latestUpdate"] is JsonObject updateData)
            {
                Card("Latest update", updateData["displayVersion"]?.ToString() ?? updateData["version"]?.ToString());
                Card("Update format", updateData["type"]?.ToString());
                if (long.TryParse(updateData["size"]?.ToString(), out long updateSize))
                    Card("Update size", FormatSize(updateSize));
            }
            Card("Archive files", Field("archiveFiles"));
            if (data["dlc"] is JsonObject dlcs)
            {
                Card("DLC", $"{dlcs.Count} entries");
                foreach (var dlc in dlcs)
                    if (dlc.Value is JsonObject item) Card("DLC · " + (item["name"]?.ToString() ?? dlc.Key),
                        item["type"]?.ToString() + (long.TryParse(item["size"]?.ToString(), out long dlcSize) ? " · " + FormatSize(dlcSize) : ""));
            }
            else if (data["dlc"] is JsonArray dlcArray) Card("DLC", $"{dlcArray.Count} entries");
            if (page != null && page.Screenshots.Count > 0)
            {
                var heading = new Label { Text = "Screenshots", ForeColor = dark ? SoftText : SystemColors.ControlText,
                    Font = new Font(Font, FontStyle.Bold), AutoSize = false, Height = 24,
                    TextAlign = ContentAlignment.MiddleLeft };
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
            bool pageChecked = titlePageCache.ContainsKey(game.Id);
            titlePageNotes.TryGetValue(game.Id, out var pageNote);
            if ((page?.Screenshots.Count ?? 0) == 0 && (pageChecked || pageNote != null))
                Card("Screenshots", pageNote ?? "No screenshot links returned by SLMW.");
            var description = page?.Description ?? Field("description", "intro", "summary");
            if (string.IsNullOrWhiteSpace(description))
                description = pageNote ?? (pageChecked ? "No description returned by SLMW." :
                    data.Count == 0 ? "No catalog details are available for this local game." :
                    "Checking SLMW for a description…");
            if (!string.IsNullOrWhiteSpace(description))
            {
                displayedInfoLines.Add("Description: " + description);
                descriptionCard = new GameFactCard("Description", description, dark, description: true);
                cards.Controls.Add(descriptionCard);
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
                if (origin == null || GameMetadata.ImageUrl(origin, link) is not string validated) continue;
                var uri = new Uri(validated);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                bool same = origin != null && uri.Scheme == origin.Scheme && uri.Authority == origin.Authority;
                using var response = same
                    ? await Get(validated, timeout.Token)
                    : await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > 12_000_000) continue;
                using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var buffer = new MemoryStream();
                byte[] chunk = new byte[81920];
                int count;
                while ((count = await input.ReadAsync(chunk, timeout.Token)) > 0)
                {
                    if (buffer.Length + count > 12_000_000) throw new IOException("Screenshot too large.");
                    await buffer.WriteAsync(chunk.AsMemory(0, count), timeout.Token);
                }
                var bytes = buffer.ToArray();
                using var imageStream = new MemoryStream(bytes);
                using var image = Image.FromStream(imageStream);
                if (ct.IsCancellationRequested || strip.IsDisposed) return;
                strip.AddImage(new Bitmap(image, new Size(450, 252)), bytes);
                loaded++;
            }
            catch (OperationCanceledException) { if (ct.IsCancellationRequested) return; }
            catch { /* Individual screenshots may be unavailable. */ }
        }
        if (!strip.IsDisposed && loaded == 0) strip.Visible = false;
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
            (localBasePaths.ContainsKey(LibraryKey(g)) ? "✓ Local · " : "") + g.Name;
        pageSelection?.Cancel();
        pageSelection?.Dispose();
        pageSelection = null;
        GamePage? page = g != null ? GetGamePage(g) : null;
        if (g != null && origin != null && Regex.IsMatch(g.Id, "^[0-9a-fA-F]{16}$"))
            pageSelection = new CancellationTokenSource();
        ShowCards(g, page);
        if (g != null && pageSelection != null && !titlePageCache.ContainsKey(g.Id) && !titlePageNotes.ContainsKey(g.Id) &&
            (string.IsNullOrWhiteSpace(page?.Description) || page?.Screenshots.Count == 0))
            _ = LoadGamePage(g, pageSelection.Token);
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
        update.Enabled = !showingLocal && g?.Data["latestUpdate"] is JsonObject && operation == null;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool GetDiskFreeSpaceExW(string directory, out ulong available, out ulong total, out ulong free);

    static void EnsureFreeSpace(string directory, long expected)
    {
        if (expected <= 0) return;
        if (!GetDiskFreeSpaceExW(Path.GetFullPath(directory), out ulong available, out _, out _))
            throw new IOException("Cannot check free space for the destination.",
                new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
        if (available < (ulong)expected) throw new IOException("Insufficient disk space.");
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
        if (!ConnectorRules.SupportedFormat(type))
            return null;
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
        progress.Value = 0;
        string? partial = null;
        int saved = 0, skipped = 0, unsupported = 0;
        var received = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            var files = new List<GameDownload>();
            var baseFile = DownloadEntry(game.Data, game.Id, "base")
                ?? throw new InvalidDataException("No supported base download is available (NSP, NSZ, XCI, XCZ, NUP or NX required).");
            files.Add(baseFile);
            string updateId = ulong.TryParse(game.Id, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? (number | 0x800UL).ToString("X16") : game.Id;
            if (downloadMode.SelectedIndex is 1 or 3 && game.Data["latestUpdate"] is JsonObject updateData)
            {
                if (DownloadEntry(updateData, updateId, "update") is { } updateFile) files.Add(updateFile);
                else unsupported++;
            }
            if (downloadMode.SelectedIndex is 2 or 3 && game.Data["dlc"] is JsonObject dlcs)
                foreach (var entry in dlcs.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
                    {
                    if (DownloadEntry(entry.Value as JsonObject, entry.Key, "dlc") is { } dlcFile)
                        files.Add(dlcFile);
                    else unsupported++;
                }

            string name = SafeName(game.Name);
            if (name.Length > 100) name = name[..100].TrimEnd(' ', '.');
            if (string.IsNullOrWhiteSpace(name)) name = game.Id;
            // Resolve once for the entire transfer, including updates, DLC and conversion.
            bool? platform = Platform(game);
            var destination = DestinationFolder(platform);
            string selectedEmulator = (platform == true ? emulator2 : emulator).Text.Trim();
            string directory = Path.Combine(destination, name);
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
                if (expected <= 0) progress.ShowWorking();
                var disposition = response.Content.Headers.ContentDisposition;
                string? identity = ConnectorRules.DownloadIdentity(disposition?.FileNameStar ?? disposition?.FileName, expected);
                if (identity != null && received.Contains(identity))
                {
                    skipped++;
                    continue;
                }
                EnsureFreeSpace(directory, expected);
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
                            if (expected > 0) progress.Value = (int)Math.Min(100, total * 100.0 / expected);
                            status.Text = $"{game.Name} · {i + 1}/{files.Count} · {file.Kind} · {FormatSize(total)} / {(expected > 0 ? FormatSize(expected) : "unknown")} · {total / Math.Max(watch.Elapsed.TotalSeconds, .1) / 1048576:F1} MiB/s";
                            lastUpdate = watch.ElapsedMilliseconds;
                        }
                    }
                    await output.FlushAsync(ct);
                    if (expected > 0 && total != expected) throw new IOException("Download size mismatch.");
                }
                ct.ThrowIfCancellationRequested();
                await PlayableFiles.SaveAsync(partial, target, file.Type,
                    message => { status.Text = $"{game.Name} · {i + 1}/{files.Count} · {message}"; progress.ShowWorking(); }, ct, selectedEmulator);
                partial = null;
                if (identity != null) received.Add(identity);
                saved++;
            }
            progress.Value = 100;
            status.Text = $"Download complete · {game.Name} · {saved} saved, {skipped} duplicate/already present, {unsupported} unsupported or unavailable · {directory}";
            _ = RefreshLocalInventory();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        { progress.Value = 0; status.Text = $"Download cancelled. {saved} completed files retained."; }
        catch (Exception ex)
        {
            progress.Value = 0;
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
        progress.Value = 0;
        string? partial = null;
        try
        {
            var data = kind == "update" ? g.Data["latestUpdate"] as JsonObject : g.Data;
            string path = kind == "zip" ? $"/api/titles/{g.Id}/archive.zip" : data?["downloadUrl"]?.ToString()
                ?? throw new Exception("No download URL supplied.");
            string ext = kind == "zip" ? "zip" : data?["type"]?.ToString()?.ToLowerInvariant() ?? "bin";
            if (!new[] {"zip","nsp","nsz","xci","xcz","nup","nx"}.Contains(ext)) throw new Exception("Unsupported file type.");
            long expected = kind == "zip" ? 0 : data?["size"]?.GetValue<long>() ?? 0;
            var dir = DestinationFolder(Platform(g));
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
            if (expected <= 0) progress.ShowWorking();
            EnsureFreeSpace(dir, expected);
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
                if (expected > 0) progress.Value = (int)Math.Min(100, total * 100.0 / expected);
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
        catch (Exception ex) { progress.Value = 0; status.Text = operation.IsCancellationRequested ? "Cancelled." : "Download failed: " + SafeError(ex); }
        finally {
            if (partial != null && File.Exists(partial)) { try { File.Delete(partial); } catch { status.Text += " Partial file could not be removed."; } }
            operation.Dispose(); operation = null; Busy(false);
        }
    }
}
