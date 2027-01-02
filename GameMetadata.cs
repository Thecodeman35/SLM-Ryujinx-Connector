using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SLMDesktopConnector;

internal sealed record GamePage(Dictionary<string, string> Facts, string? Description, List<string> Screenshots, string? Publisher);

internal static class GameMetadata
{
    static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    static readonly RegexOptions HtmlOptions = RegexOptions.IgnoreCase | RegexOptions.Singleline;
    static string? Plain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string breaks = Regex.Replace(text, @"<br\s*/?>|</p>|</div>", "\n", HtmlOptions, RegexTimeout);
        string stripped = Regex.Replace(breaks, @"<[^>]+>", " ", HtmlOptions, RegexTimeout);
        return Regex.Replace(WebUtility.HtmlDecode(stripped), @"[^\S\r\n]+", " ", RegexOptions.None, RegexTimeout).Trim();
    }

    static JsonNode? Value(JsonObject data, string key) =>
        data.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;

    static string? Text(JsonNode? node)
    {
        if (node is JsonValue v && v.TryGetValue<string>(out var s)) return Plain(s);
        if (node is JsonObject obj)
        {
            foreach (string key in new[] { "en-US", "en-GB", "en", "description", "text", "value", "summary" })
                if (Text(Value(obj, key)) is { Length: > 0 } value) return value;
            return obj.Select(p => p.Value).OfType<JsonValue>()
                .Select(Text).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        }
        return null;
    }

    internal static string? ImageUrl(Uri origin, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(origin, WebUtility.HtmlDecode(value), out var uri) ||
            uri.UserInfo.Length != 0) return null;
        bool same = uri.Scheme == origin.Scheme && uri.Authority == origin.Authority;
        return uri.Scheme == "https" || (same && uri.Scheme == "http") ? uri.AbsoluteUri : null;
    }

    static IEnumerable<string> ImageValues(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var url)) yield return url;
        else if (node is JsonArray array)
            foreach (var item in array)
                foreach (var image in ImageValues(item)) yield return image;
        else if (node is JsonObject obj)
            foreach (string key in new[] { "url", "src", "imageUrl", "image_url", "fullUrl", "original", "large", "screenshots", "en-US", "en-GB", "en" })
                foreach (var image in ImageValues(Value(obj, key))) yield return image;
    }

    internal static GamePage FromJson(JsonObject data, Uri origin)
    {
        var sources = new List<JsonObject> { data };
        foreach (string key in new[] { "metadata", "details", "igdb", "gameInfo", "titleInfo", "media" })
            if (Value(data, key) is JsonObject obj) sources.Add(obj);
        string? description = null, publisher = null;
        var screenshots = new List<string>();
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            foreach (string key in new[] { "description", "intro", "summary", "overview", "synopsis" })
                description ??= Text(Value(source, key));
            publisher ??= Text(Value(source, "publisher"));
            foreach (var (key, label) in new[] { ("region", "Region"), ("releaseDate", "Release date") })
                if (Value(source, key)?.ToString() is { Length: > 0 } fact) facts.TryAdd(label, fact);
            foreach (string key in new[] { "screenshots", "screenshotUrls", "screenshot_urls", "screenshot", "screenshot_url", "screenShots" })
                foreach (var image in ImageValues(Value(source, key)))
                    if (ImageUrl(origin, image) is string url) screenshots.Add(url);
        }
        return new GamePage(facts, description, screenshots.Distinct(StringComparer.Ordinal).Take(12).ToList(), publisher);
    }

    static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, @"\b" + Regex.Escape(name) + @"\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)')", HtmlOptions, RegexTimeout);
        return match.Success ? match.Groups["v"].Value : null;
    }

    static bool HasClass(string tag, string name) => (Attribute(tag, "class") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .Contains(name, StringComparer.OrdinalIgnoreCase);

    internal static GamePage? FromHtml(string html, Uri origin)
    {
        // This is SLMW's existing per-title page, not a third-party data source.
        if (html.Length > 8_000_000 || !html.Contains("title-hero", StringComparison.OrdinalIgnoreCase)) return null;
        string? Element(string cls)
        {
            // Target the specific title-page class even if nested in another div.
            var direct = Regex.Match(html, @"<(?<tag>p|a|dd|div|section)\b(?=[^>]*\bclass\s*=\s*[""'][^""']*\b" + Regex.Escape(cls) + @"\b[^""']*[""'])[^>]*>(?<body>.*?)</\k<tag>>", HtmlOptions, RegexTimeout);
            return direct.Success ? Plain(direct.Groups["body"].Value) : null;
        }
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(html, @"<dt\b(?<attrs>[^>]*)>(?<label>.*?)</dt>\s*<dd\b[^>]*>(?<value>.*?)</dd>", HtmlOptions, RegexTimeout))
            if (HasClass(m.Groups["attrs"].Value, "fact-label") && Plain(m.Groups["label"].Value) is { Length: > 0 } label &&
                Plain(m.Groups["value"].Value) is { Length: > 0 } value) facts[label] = value;
        var shots = new List<string>();
        foreach (Match m in Regex.Matches(html, @"<a\b(?<a>[^>]*)>\s*<img\b(?<img>[^>]*)>", HtmlOptions, RegexTimeout))
            if (HasClass(m.Groups["img"].Value, "title-screenshot") && ImageUrl(origin, Attribute(m.Groups["a"].Value, "href")) is string url) shots.Add(url);
        if (shots.Count == 0)
            foreach (Match m in Regex.Matches(html, @"<img\b(?<img>[^>]*)>", HtmlOptions, RegexTimeout))
                if (HasClass(m.Groups["img"].Value, "title-screenshot") &&
                    ImageUrl(origin, Attribute(m.Groups["img"].Value, "data-src") ?? Attribute(m.Groups["img"].Value, "src")) is string url) shots.Add(url);
        return new GamePage(facts, Element("title-description"), shots.Distinct(StringComparer.Ordinal).Take(12).ToList(), Element("title-publisher-link"));
    }

    internal static GamePage Merge(params GamePage?[] pages)
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? description = null, publisher = null;
        var images = new List<string>();
        foreach (var page in pages)
        {
            if (page == null) continue;
            foreach (var pair in page.Facts) facts.TryAdd(pair.Key, pair.Value);
            if (string.IsNullOrWhiteSpace(description) && !string.IsNullOrWhiteSpace(page.Description)) description = page.Description;
            if (string.IsNullOrWhiteSpace(publisher) && !string.IsNullOrWhiteSpace(page.Publisher)) publisher = page.Publisher;
            images.AddRange(page.Screenshots);
        }
        return new GamePage(facts, description, images.Distinct(StringComparer.Ordinal).Take(12).ToList(), publisher);
    }
}
