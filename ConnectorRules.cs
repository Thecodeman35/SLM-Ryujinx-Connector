using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SLMDesktopConnector;

static class ConnectorRules
{
    public static string SelectName(JsonObject? names, string fallback)
    {
        if (names == null) return fallback;
        foreach (string key in new[] { "en-US", "en-GB", "en" })
            if (names[key]?.ToString() is string value && !string.IsNullOrWhiteSpace(value)) return value;
        return names.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Value?.ToString()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? fallback;
    }

    public static bool IsRelatedId(string baseId, string candidateId)
    {
        if (baseId.Length != 16 || candidateId.Length != 16 ||
            !ulong.TryParse(baseId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong game) ||
            !ulong.TryParse(candidateId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong candidate) ||
            (game & 0xFFFUL) != 0) return false;
        return (candidate & ~0xFFFUL) == game ||
            (candidate >= 0x1000UL && ((candidate - 0x1000UL) & ~0xFFFUL) == game);
    }

    public static bool SupportedFormat(string format) => format is "nsp" or "nsz" or "xci" or "xcz" or "nup" or "nx";
    // NUP/NX are containers, not reliable platform identifiers. Prefer SLMW
    // metadata and use the known title ID namespaces only when metadata is absent.
    public static bool? ResolvePlatform(string? console, string? titleId)
    {
        string platform = Regex.Replace(console ?? "", @"[\s_-]+", "").ToLowerInvariant();
        if (platform is "switch2" or "nintendoswitch2" or "nsw2") return true;
        if (platform is "switch" or "switch1" or "nintendoswitch" or "nintendoswitch1" or "nsw" or "nsw1") return false;
        if (titleId != null && Regex.IsMatch(titleId, "^[0-9a-fA-F]{16}$"))
        {
            if (titleId.StartsWith("040", StringComparison.OrdinalIgnoreCase)) return true;
            if (titleId.StartsWith("010", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return null;
    }

    public static bool MatchesSearch(string name, string id, string query)
    {
        string q = query.Trim();
        return q.Length == 0 || name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            (!id.StartsWith("local:", StringComparison.OrdinalIgnoreCase) &&
             id.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    public static bool ShowInCatalog(bool? switch2, bool showSwitch2, bool showSwitch1) =>
        switch2 switch { true => showSwitch2, false => showSwitch1, null => showSwitch2 && showSwitch1 };

    public static string PlatformName(bool? switch2) =>
        switch2 switch { true => "Switch 2", false => "Switch 1", null => "Unknown platform" };

    public static string GameDestination(bool? switch2, string switch1Folder, string switch2Folder)
    {
        if (switch2 == null)
            throw new InvalidDataException("The title's platform could not be identified. Reload the SLM catalog before copying.");
        string selected = (switch2.Value ? switch2Folder : switch1Folder).Trim();
        string other = (switch2.Value ? switch1Folder : switch2Folder).Trim();
        if (string.IsNullOrWhiteSpace(selected) || !Directory.Exists(selected))
            throw new DirectoryNotFoundException($"Configure an existing {PlatformName(switch2)} game folder before copying.");
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selected));
        if (!string.IsNullOrWhiteSpace(other) && string.Equals(root,
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(other)), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose different game folders for Switch 1 and Switch 2.");
        return root;
    }

    public static string? LocalBaseId(string? id, bool nup)
    {
        if (id == null || id.Length != 16 ||
            !ulong.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value)) return null;
        if ((value & 0xFFFUL) == 0) return value.ToString("X16");
        // Some playable NUPs contain only an update package. Treat as a launch
        // candidate, preserving the original filename and package ID.
        if (nup && (value & 0xFFFUL) == 0x800) return (value & ~0xFFFUL).ToString("X16");
        return null;
    }

    // Select the newest eligible local launch candidate without a file picker.
    // NUP/NX update IDs are experimental standalone candidates; conventional
    // NSP/XCI patches and all DLC must never be passed as launch targets.
    public static string? SelectLocalLaunchFile(IEnumerable<string> paths)
    {
        return paths.Where(File.Exists)
            .Select(path =>
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                string name = Path.GetFileNameWithoutExtension(path);
                var id = Regex.Match(name, @"\[([0-9a-fA-F]{16})\]");
                bool nativeNup = ext is ".nup" or ".nx";
                bool update = id.Success && id.Groups[1].Value.EndsWith("800", StringComparison.Ordinal);
                bool eligible = (ext is ".nsp" or ".xci" or ".nup" or ".nx") &&
                    !name.Contains("[DLC]", StringComparison.OrdinalIgnoreCase) &&
                    (id.Success ? LocalBaseId(id.Groups[1].Value, nativeNup) != null : nativeNup);
                var version = Regex.Match(name, @"\[v(\d+)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                ulong number = version.Success && ulong.TryParse(version.Groups[1].Value,
                    NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsed) ? parsed : 0;
                return (Path: path, Eligible: eligible, Version: number, IsUpdate: update);
            })
            .Where(file => file.Eligible)
            .OrderByDescending(file => file.Version)
            .ThenBy(file => file.IsUpdate) // Prefer the base on an equal/unknown version.
            .ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => file.Path).FirstOrDefault();
    }

    public static string LibraryKey(string id, bool switch2) => (switch2 ? "2:" : "1:") + id;

    public static bool IsCorrupted(string output) =>
        Regex.IsMatch(output, @"\bCORRUPTED\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string? DownloadIdentity(string? filename, long size)
    {
        if (string.IsNullOrWhiteSpace(filename) || size <= 0) return null;
        string name = filename.Trim().Trim('"').Replace('\\', '/').Split('/').Last();
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..") return null;
        return name.ToUpperInvariant() + "\0" + size.ToString(CultureInfo.InvariantCulture);
    }
}
