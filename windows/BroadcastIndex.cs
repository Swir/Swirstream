using System.Text.Json;
using System.Text.RegularExpressions;

namespace SwirStreamAI;

internal static class BroadcastIndex
{
    internal const string Source = "Wikidata";
    static readonly Regex Entity = new(@"^https?://www\.wikidata\.org/entity/(Q[1-9][0-9]*)$");
    internal static readonly string Endpoint = ReadEndpoint();
    static string ReadEndpoint()
    {
        using var stream = typeof(BroadcastIndex).Assembly.GetManifestResourceStream("SwirStreamAI.broadcast-index.rq")
            ?? throw new InvalidDataException("Brak zapytania o adresy transmisji.");
        using var reader = new StreamReader(stream);
        return "https://query.wikidata.org/sparql?format=json&query=" + Uri.EscapeDataString(reader.ReadToEnd().ReplaceLineEndings("\n").Trim());
    }

    internal static List<Station> Parse(string body)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results",out var result) || !result.TryGetProperty("bindings",out var bindings) || bindings.ValueKind!=JsonValueKind.Array)
            throw new InvalidDataException("Niezgodna odpowiedź Wikidanych.");
        string Field(JsonElement row,string key) => row.TryGetProperty(key,out var cell) && cell.ValueKind==JsonValueKind.Object &&
            cell.TryGetProperty("value",out var value) && value.ValueKind==JsonValueKind.String ? value.GetString()! : "";
        var rows = new List<Station>();
        foreach (var row in bindings.EnumerateArray())
        {
            if (row.ValueKind!=JsonValueKind.Object) continue;
            string id=Entity.Match(Field(row,"station")).Groups[1].Value;
            string type=Entity.Match(Field(row,"type")).Groups[1].Value;
            string url=Field(row,"url"), name=Field(row,"label").Trim(), country=Field(row,"code");
            if (id.Length==0 || type is not ("Q14350" or "Q1616075" or "Q2001305") || name.Length is 0 or >160 ||
                !Regex.IsMatch(country,@"^(?:[A-Z]{2})?$") || !SafeAddress(url) || SourceExplorerRules.SensitiveText(name)) continue;
            string website=Field(row,"site");
            if(!SafeAddress(website))website="";
            rows.Add(new(name,url,type=="Q14350"?"Radio":"TV", Source:Source, Homepage:website, Country:country, ChannelId:"wd:"+id));
        }
        // A shared landing page cannot identify which of several channels is on air.
        var clean = rows.GroupBy(s=>s.Url).Where(g=>!g.Select(s=>s.ChannelId).Distinct().Skip(1).Any())
            .SelectMany(g=>g.DistinctBy(s=>(s.Country,s.Kind,s.Homepage))).ToList();
        if(clean.Count==0)throw new InvalidDataException("Brak publicznych adresów w indeksie transmisji.");
        return clean;
    }

    internal static bool SafeAddress(string url) => url.Length is >0 and <=4096 && SourceExplorerRules.SafeManualPage(url) &&
        !SourceExplorerRules.ClientPage(url) && !SharedPlaylists.RequiresBrowser(url) && !SourceExplorerRules.SensitiveText(url);

    internal static List<Station> Match(IEnumerable<Station> rows,IReadOnlyList<Station> directory,string query,string mode,string[] countries)
    {
        var names = directory.Where(s=>s.Country.Length>0 && s.ChannelId.Length>0)
            .SelectMany(s=>ChannelSearch.Names(s).Select(n=>(Key:(s.Country,ChannelSearch.Key(n)),Station:s)))
            .ToLookup(x=>x.Key,x=>x.Station);
        var matches = new List<Station>();
        foreach(var row in rows.Where(s=>s.Kind==(mode=="Live"?"TV":mode) && (countries.Length==0 || countries.Contains(s.Country))))
        {
            var known=names[(row.Country,ChannelSearch.Key(row.Name))].DistinctBy(s=>s.ChannelId).Take(2).ToArray();
            var station=known.Length==1 ? row with { ChannelId=known[0].ChannelId, Aliases=ChannelSearch.Names(known[0]).Distinct().ToArray(), Group=known[0].Group } : row;
            if(ChannelSearch.Matches(query,station))matches.Add(station);
        }
        return matches;
    }
}
