using System.Text.Json.Nodes;
using SLMDesktopConnector;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception("Failed: " + name);
    Console.WriteLine("PASS " + name);
}

const string game = "0100000000010000";
Check(ConnectorRules.IsRelatedId(game, game), "base");
Check(ConnectorRules.IsRelatedId(game, "0100000000010800"), "update");
Check(ConnectorRules.IsRelatedId(game, "0100000000011001"), "DLC");
Check(!ConnectorRules.IsRelatedId(game, "0100000000021001"), "unrelated DLC");
Check(!ConnectorRules.IsRelatedId(game, "invalid"), "invalid ID");
Check(ConnectorRules.IsCorrupted("File CORRUPTED"), "corruption");
Check(!ConnectorRules.IsCorrupted("Conversion complete"), "clean output");
Check(ConnectorRules.SupportedFormat("nsz") && ConnectorRules.SupportedFormat("nup") &&
    ConnectorRules.SupportedFormat("nx") && !ConnectorRules.SupportedFormat("zip"), "formats");
Check(ConnectorRules.ResolvePlatform("Switch 2", "0100000000010000") == true, "Switch 2 metadata");
Check(ConnectorRules.ResolvePlatform("Switch", "0400486024DEC000") == false, "Switch metadata overrides ID");
Check(ConnectorRules.ResolvePlatform(null, "0400486024DEC800") == true, "Switch 2 ID fallback");
Check(ConnectorRules.ResolvePlatform(null, game) == false, "Switch 1 ID fallback");
Check(ConnectorRules.ResolvePlatform(null, "unknown") == null, "unknown platform is not guessed");
Check(ConnectorRules.ResolvePlatform("Nintendo Switch 2", null) == true, "alternate Switch 2 metadata");
Check(ConnectorRules.ShowInCatalog(true, true, false) && !ConnectorRules.ShowInCatalog(false, true, false), "Switch 2 only");
Check(ConnectorRules.ShowInCatalog(false, false, true) && !ConnectorRules.ShowInCatalog(true, false, true), "Switch 1 only");
Check(ConnectorRules.ShowInCatalog(true, true, true) && ConnectorRules.ShowInCatalog(false, true, true), "both platforms");
Check(!ConnectorRules.ShowInCatalog(true, false, false) && !ConnectorRules.ShowInCatalog(false, false, false), "neither platform");
Check(ConnectorRules.ShowInCatalog(null, true, true) && !ConnectorRules.ShowInCatalog(null, true, false), "unknown visible only in unfiltered catalog");
// Both lists use the same platform rule; filtering never removes entries from the inventories.
var testCatalog = new[] { (Name: "catalog-sw1", Switch2: (bool?)false), (Name: "catalog-sw2", Switch2: (bool?)true) };
var testLocal = new[] { (Name: "local-sw1", Switch2: (bool?)false), (Name: "local-sw2", Switch2: (bool?)true) };
foreach (var source in new[] { testCatalog, testLocal })
{
    Check(source.Where(g => ConnectorRules.ShowInCatalog(g.Switch2, true, false)).Single().Switch2 == true, "shared Switch 2 view");
    Check(source.Where(g => ConnectorRules.ShowInCatalog(g.Switch2, false, true)).Single().Switch2 == false, "shared Switch 1 view");
    Check(source.Count(g => ConnectorRules.ShowInCatalog(g.Switch2, true, true)) == 2, "shared both-platform view");
    Check(!source.Any(g => ConnectorRules.ShowInCatalog(g.Switch2, false, false)) && source.Length == 2, "display-only empty filter");
}
// Search and system filters must combine identically in both views.
var searchSample = new[] {
    (Name: "Donkey Kong Bananza", Id: "040074A01BF12000", Switch2: (bool?)true),
    (Name: "Dead Cells", Id: "0100646009FBE000", Switch2: (bool?)false),
    (Name: "Donkey Kong Country", Id: "0100C1F0051B6000", Switch2: (bool?)false)
};
Check(searchSample.Count(g => ConnectorRules.MatchesSearch(g.Name, g.Id, "  DONKEY ")) == 2, "shared case-insensitive title search");
Check(!ConnectorRules.MatchesSearch("Dead Cells", "0100646009FBE000", "donkey"), "unrelated title excluded");
Check(ConnectorRules.MatchesSearch("Dead Cells", "0100646009FBE000", "09fbe000"), "partial ID search");
Check(searchSample.Count(g => ConnectorRules.ShowInCatalog(g.Switch2, true, false) &&
    ConnectorRules.MatchesSearch(g.Name, g.Id, "donkey")) == 1, "combined search and platform filter");
Check(searchSample.All(g => ConnectorRules.MatchesSearch(g.Name, g.Id, " ")), "clear search restores all");
Check(!ConnectorRules.MatchesSearch("Local title", "local:ABC123", "abc123"), "internal synthetic ID is not a searchable title ID");
string temp = Path.Combine(Path.GetTempPath(), "slm-rules-" + Guid.NewGuid().ToString("N"));
try
{
    string sw1 = Directory.CreateDirectory(Path.Combine(temp, "Switch1")).FullName;
    string sw2 = Directory.CreateDirectory(Path.Combine(temp, "Switch2")).FullName;
    Check(ConnectorRules.GameDestination(false, sw1, sw2) == sw1, "Switch 1 destination");
    Check(ConnectorRules.GameDestination(true, sw1, sw2) == sw2, "Switch 2 destination");
    try { ConnectorRules.GameDestination(true, sw1, ""); throw new Exception("Missing folder accepted"); }
    catch (DirectoryNotFoundException) { Console.WriteLine("PASS no fallback to wrong folder"); }
    try { ConnectorRules.GameDestination(null, sw1, sw2); throw new Exception("Unknown platform accepted"); }
    catch (InvalidDataException) { Console.WriteLine("PASS unknown platform copy blocked"); }
    try { ConnectorRules.GameDestination(true, sw1, sw1); throw new Exception("Same folder accepted"); }
    catch (IOException) { Console.WriteLine("PASS duplicate folder rejected"); }
}
finally { Directory.Delete(temp, true); }
Check(ConnectorRules.LocalBaseId("0400486024DEC800", true) == "0400486024DEC000", "standalone NUP update ID");
Check(ConnectorRules.LocalBaseId("0400486024DEC800", false) == null, "ordinary update is not a base");
Check(ConnectorRules.LocalBaseId("0400486024DECF001", true) == null, "DLC is not a base");
Check(ConnectorRules.LocalBaseId("invalid", true) == null, "invalid local ID");
// Regression: separate base and update NUPs no longer open a chooser.
string launchTemp = Path.Combine(Path.GetTempPath(), "slm-launch-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(launchTemp);
try
{
    string Sample(string name)
    {
        string path = Path.Combine(launchTemp, name);
        File.WriteAllText(path, "");
        return path;
    }
    string baseNup = Sample("Test [040074A01BF12000].nup");
    string oldNup = Sample("Test [040074A01BF12800] [v65536].nup");
    string newNup = Sample("Test [040074A01BF12800] [v458752].nup");
    string unversioned = Sample("Test [040074A01BF12800].nup");
    string dlc = Sample("Test [040074A01BF13001] [v999999].nup");
    string explicitDlc = Sample("Test [040074A01BF12000] [DLC] [v999999].nup");
    string baseNsp = Sample("Test [0100000000010000].nsp");
    string patch = Sample("Test [0100000000010800] [v999999].nsp");
    string missing = Path.Combine(launchTemp, "Test [040074A01BF12800] [v9999999].nup");
    string unknown = Sample("Local game.nx");
    Check(ConnectorRules.SelectLocalLaunchFile(new[] { baseNup, oldNup, newNup, dlc, explicitDlc, missing }) == newNup,
        "latest numeric NUP version wins, missing and DLC ignored");
    Check(ConnectorRules.SelectLocalLaunchFile(new[] { newNup, baseNup, oldNup }) == newNup,
        "launch choice independent of scan order");
    Check(ConnectorRules.SelectLocalLaunchFile(new[] { baseNup, unversioned }) == baseNup,
        "base preferred when update version unknown");
    Check(ConnectorRules.SelectLocalLaunchFile(new[] { baseNup }) == baseNup, "base only");
    Check(ConnectorRules.SelectLocalLaunchFile(new[] { oldNup, newNup }) == newNup, "standalone NUP update only");
    Check(ConnectorRules.SelectLocalLaunchFile(new[] { baseNsp, patch }) == baseNsp, "ordinary NSP update never launched directly");
    Check(ConnectorRules.SelectLocalLaunchFile(new[] { patch, dlc, missing }) == null, "no eligible launch file");
    Check(ConnectorRules.SelectLocalLaunchFile(new[] { unknown }) == unknown, "unidentified local NX remains launchable");
}
finally { Directory.Delete(launchTemp, true); }
Check(ConnectorRules.LibraryKey(game, true) != ConnectorRules.LibraryKey(game, false), "separate platforms");
Check(ConnectorRules.SelectName(JsonNode.Parse("""{"ja":"日本語"}""") as JsonObject, game) == "日本語", "localized fallback");
Check(ConnectorRules.SelectName(JsonNode.Parse("""{"ja":"日本語","en-US":"English"}""") as JsonObject, game) == "English", "English preference");
Check(ConnectorRules.DownloadIdentity("Game.NSZ", 42) == ConnectorRules.DownloadIdentity("game.nsz", 42), "same download");
Check(ConnectorRules.DownloadIdentity("Game.NSZ", 42) != ConnectorRules.DownloadIdentity("game.nsz", 43), "different size");
Check(ConnectorRules.DownloadIdentity(null, 42) == null, "unknown filename");

string inventoryTemp = Path.Combine(Path.GetTempPath(), "slm-inventory-" + Guid.NewGuid().ToString("N"));
try
{
    string sw2 = Directory.CreateDirectory(Path.Combine(inventoryTemp, "Switch2")).FullName;
    string sw1 = Directory.CreateDirectory(Path.Combine(inventoryTemp, "Switch1")).FullName;
    File.WriteAllText(Path.Combine(sw2, "Test 2 [0400486024DEC000].nup"), "");
    File.WriteAllText(Path.Combine(sw2, "Test 2 [0400486024DEC800][v131072].nup"), "");
    File.WriteAllText(Path.Combine(sw1, "Test 1 [0100000000010000].nsp"), "");
    File.WriteAllText(Path.Combine(sw1, "Test 1 [0100000000011001][v0].nsp"), "");
    File.WriteAllText(Path.Combine(sw1, "Duplicate [0100000000010000].xci"), "");
    var inventory = InventoryScanner.Scan(sw2, sw1);
    Check(inventory.CanReport && inventory.Switch2Count == 2 && inventory.Switch1Count == 2 &&
        inventory.Items.Count == 4, "combined inventory and duplicate suppression");
    var payload = System.Text.Json.JsonSerializer.SerializeToNode(new { items = inventory.Items })!;
    var rows = payload["items"]!.AsArray();
    Check(rows.Count == 4 && rows.Any(r => r!["titleId"]!.ToString().StartsWith("040")) &&
        rows.Any(r => r!["titleId"]!.ToString().StartsWith("010")) &&
        rows.Any(r => r!["type"]!.ToString() == "update") &&
        rows.Any(r => r!["type"]!.ToString() == "dlc"), "single payload contains both systems and content types");
    File.WriteAllText(Path.Combine(sw2, "Unidentified.nup"), "");
    Check(!InventoryScanner.Scan(sw2, sw1).CanReport, "unidentified file blocks entire report");
    try { InventoryScanner.Scan(sw2, Path.Combine(inventoryTemp, "Missing")); throw new Exception("Missing root accepted"); }
    catch (DirectoryNotFoundException) { Console.WriteLine("PASS missing platform folder blocks report"); }
    try { InventoryScanner.Scan(sw2, sw2); throw new Exception("Same root accepted"); }
    catch (IOException) { Console.WriteLine("PASS overlapping roots rejected"); }
    try { InventoryScanner.Scan(sw2, inventoryTemp); throw new Exception("Nested root accepted"); }
    catch (IOException) { Console.WriteLine("PASS nested roots rejected"); }
}
finally { Directory.Delete(inventoryTemp, true); }

// Synthetic metadata exercises both the public JSON response and the older SLMW title-page layout.
var metadataOrigin = new Uri("http://slm.test:3000/");
var jsonPage = GameMetadata.FromJson(JsonNode.Parse("""
{"description":{"en-US":"Test description"},"screenshots":[{"url":"/screens/test.png"},"https://images.test/shot.jpg","http://external.test/unsafe.jpg"],"publisher":"Test studio"}
""")!.AsObject(), metadataOrigin);
Check(jsonPage.Description == "Test description" && jsonPage.Screenshots.Count == 2 &&
      jsonPage.Screenshots[0] == "http://slm.test:3000/screens/test.png", "JSON localized description and screenshot URLs");
var htmlPage = GameMetadata.FromHtml("""
<div class="title-hero"><div><p class="title-description">Example &amp; test<br>Second line</p></div>
<dl><dt class="fact-label">Release date</dt><dd>2026</dd></dl>
<a href="/screens/full.jpg"><img class="title-screenshot" src="/thumb.jpg"></a>
<a class="title-publisher-link">Studio</a></div>
""", metadataOrigin);
Check(htmlPage != null && htmlPage.Description!.Contains("Example & test") &&
      htmlPage.Screenshots.Single() == "http://slm.test:3000/screens/full.jpg" &&
      htmlPage.Facts["Release date"] == "2026", "title page description and full screenshot");
Check(GameMetadata.FromHtml("<html>Sign in</html>", metadataOrigin) == null, "login page not treated as game metadata");
var mergedPage = GameMetadata.Merge(htmlPage, jsonPage);
Check(mergedPage.Description!.Contains("Example & test") && mergedPage.Screenshots.Count == 3, "merge title page and JSON metadata");
Check(GameMetadata.ImageUrl(metadataOrigin, "file:///tmp/test.png") == null &&
      GameMetadata.ImageUrl(metadataOrigin, "https://user:secret@images.test/shot.png") == null, "reject unsafe image URLs");
