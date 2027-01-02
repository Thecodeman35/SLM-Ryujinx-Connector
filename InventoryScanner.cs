using System.Text.RegularExpressions;

namespace SLMDesktopConnector;

// One PC inventory is a full replacement, not a per-platform patch.
internal sealed record InventoryItem(string titleId, string type, int version);
internal sealed record InventorySnapshot(List<InventoryItem> Items, List<string> Lines,
    int Switch2Count, int Switch1Count, int Skipped)
{
    public bool CanReport => Items.Count > 0 && Skipped == 0;
}

internal static class InventoryScanner
{
    internal static InventorySnapshot Scan(string switch2Folder, string switch1Folder)
    {
        string Root(string path, string label)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path.Trim()))
                throw new DirectoryNotFoundException($"Configure an existing {label} game folder. Both folders are required for a complete PC inventory.");
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"The {label} game folder is a reparse point. Choose its actual path for inventory reporting.");
            return full;
        }
        string sw2 = Root(switch2Folder, "Switch 2"), sw1 = Root(switch1Folder, "Switch 1");
        bool Within(string parent, string child)
        {
            string relative = Path.GetRelativePath(parent, child);
            return relative == "." || (!Path.IsPathRooted(relative) &&
                relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        }
        if (Within(sw1, sw2) || Within(sw2, sw1))
            throw new IOException("Choose separate, non-overlapping game folders for Switch 2 and Switch 1.");

        var items = new List<InventoryItem>();
        var lines = new List<string>();
        var skippedFiles = new List<string>();
        var seen = new HashSet<(string, string, int)>();
        var options = new EnumerationOptions { RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        int switch2Count = 0, switch1Count = 0;
        foreach (var root in new[] { (Path: sw2, Label: "Switch 2", IsSwitch2: true),
                                      (Path: sw1, Label: "Switch 1", IsSwitch2: false) })
        {
            lines.Add($"{root.Label} — {root.Path}");
            int before = items.Count;
            foreach (var path in Directory.EnumerateFiles(root.Path, "*", options))
            {
                if (!new[] { ".nsp", ".nsz", ".xci", ".xcz", ".nup", ".nx" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileName(path);
                var idMatch = Regex.Match(name, @"\[([0-9a-fA-F]{16})\]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                var versionMatch = Regex.Match(name, @"\[v(\d+)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                if (!idMatch.Success) { skippedFiles.Add($"{root.Label}: {name} — missing bracketed 16-digit title ID"); continue; }
                string id = idMatch.Groups[1].Value.ToUpperInvariant();
                string type = id.EndsWith("000", StringComparison.Ordinal) ? "game" :
                    id.EndsWith("800", StringComparison.Ordinal) ? "update" : "dlc";
                int version = 0;
                if (versionMatch.Success && !int.TryParse(versionMatch.Groups[1].Value, out version))
                { skippedFiles.Add($"{root.Label}: {name} — invalid version number"); continue; }
                if (type != "game" && !versionMatch.Success)
                { skippedFiles.Add($"{root.Label}: {name} — missing bracketed numeric version"); continue; }
                if (!seen.Add((id, type, version))) continue;
                items.Add(new InventoryItem(id, type, version));
                lines.Add($"{id}  {type}  v{version}  {name}");
                if (items.Count > 5000) throw new InvalidOperationException("SLM accepts at most 5,000 inventory entries per report. No partial inventory will be sent.");
            }
            int count = items.Count - before;
            if (root.IsSwitch2) switch2Count = count; else switch1Count = count;
            lines.Add($"{root.Label}: {count:N0} unique entries");
            lines.Add("");
        }
        if (skippedFiles.Count > 0)
        {
            lines.Add("SKIPPED FILES — reporting blocked");
            lines.AddRange(skippedFiles);
        }
        return new InventorySnapshot(items, lines, switch2Count, switch1Count, skippedFiles.Count);
    }
}
