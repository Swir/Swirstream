using System.Net;
using System.Text.RegularExpressions;

namespace SwirStreamAI;

internal static class PublishedMedia
{
    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex Tag = new(@"<(source|audio|video|meta)\b([^<>]{0,4096})>", Options);
    static readonly Regex Attribute = new("""\s+([\w:-]+)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s'"><=]+))""", Options);
    static readonly Regex Og = new(@"^og:(audio|video)(?::(?:url|secure_url))?$", Options);
    static readonly Regex Entry = new(@"^(file|title)([1-9]\d{0,5})\s*=\s*(.*)$", Options);
    static readonly HashSet<string> Direct = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4a", ".webm", ".mp3", ".aac", ".ogg", ".oga", ".opus", ".flac", ".wav", ".ts" };
    internal static bool BinaryMedia(string type) => type.ToLowerInvariant() is "audio/mpeg" or "audio/aac" or "audio/aacp" or "audio/ogg" or "audio/opus" or "audio/flac" or "audio/mp4" or "audio/webm" or "audio/wav" or "video/mp4" or "video/webm" or "video/mp2t" or "application/ogg";
    internal static string FileKind(string url) => Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant() is ".mp4" or ".webm" or ".ts" ? "video/unknown" : "audio/unknown";
    internal static bool DirectFile(string url) => Direct.Contains(Path.GetExtension(new Uri(url).AbsolutePath));
    internal static bool PlsFile(string url) => new Uri(url).AbsolutePath.EndsWith(".pls", StringComparison.OrdinalIgnoreCase);
    internal static List<string> PlayerLinks(WebDocument doc)
    {
        var links = new List<string>();
        foreach (Match tag in Tag.Matches(doc.Body))
        {
            string src = "", key = "", content = "";
            foreach (Match attr in Attribute.Matches(tag.Groups[2].Value))
            {
                string value = attr.Groups[2].Success ? attr.Groups[2].Value : attr.Groups[3].Success ? attr.Groups[3].Value : attr.Groups[4].Value;
                switch (attr.Groups[1].Value.ToLowerInvariant())
                {
                    case "src": src = value; break;
                    case "property": case "name": key = value; break;
                    case "content": content = value; break;
                }
            }
            string raw = tag.Groups[1].Value.Equals("meta", StringComparison.OrdinalIgnoreCase) ? (Og.IsMatch(key) ? content : "") : src;
            string url = Resolve(doc.Url, WebUtility.HtmlDecode(raw));
            if (url.Length > 0 && !links.Contains(url)) links.Add(url);
            if (links.Count == 12) break;
        }
        return links;
    }

    internal static string Resolve(string origin, string raw)
    {
        raw = raw.Trim();
        if (raw.Length is 0 or > 4096 || raw.StartsWith('#') || !Uri.TryCreate(new Uri(origin),raw,out var target)) return "";
        if (target.Scheme is not ("http" or "https")) return "";
        string url = target.GetLeftPart(UriPartial.Query);
        return PublicWeb.Allowed(url) && target.Host.Contains('.') && !new[]{".local",".lan",".internal",".home",".localhost",".localdomain"}.Any(suffix=>target.Host.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)) && !PublicPlaylistPrivacy.ContainsCredentials(url) && !SharedPlaylists.RequiresBrowser(url) ? url : "";
    }

    internal static List<WebHit> PlsEntries(WebDocument doc)
    {
        var files = new Dictionary<string,string>();
        var titles = new Dictionary<string,string>();
        using var reader = new StringReader(doc.Body.TrimStart('\uFEFF',' ','\r','\n','\t'));
        if (!string.Equals(reader.ReadLine()?.Trim(), "[playlist]", StringComparison.OrdinalIgnoreCase)) return [];
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length > 8192) continue;
            var entry = Entry.Match(line.Trim());
            if (!entry.Success) continue;
            var fields = entry.Groups[1].Value.Equals("file",StringComparison.OrdinalIgnoreCase) ? files : titles;
            string index = entry.Groups[2].Value;
            if (fields.Count < 100 || fields.ContainsKey(index)) fields[index] = entry.Groups[3].Value.Trim();
        }
        var hits = new List<WebHit>();
        foreach (var file in files)
        {
            string url = Resolve(doc.Url,file.Value);
            if (url.Length == 0 || !SourceExplorerRules.AllowedUrl(url) || url == doc.Url) continue;
            string title = titles.GetValueOrDefault(file.Key,"");
            if (title.Length is 0 or > 160 || SourceExplorerRules.SensitiveText(title)) title = new Uri(url).Host;
            hits.Add(new(title,url));
        }
        return hits.DistinctBy(h => h.Url).ToList();
    }
}
