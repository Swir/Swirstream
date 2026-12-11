using System.Text.Json;

namespace SwirStreamAI;

internal static class BroadcastReachTests
{
    internal static async Task<int> Run(string report,bool network)
    {
        var checks=new List<object>();
        bool success=true;
        void Check(string name,bool ok,object? detail=null){checks.Add(new{name,ok,detail});success&=ok;}
        try
        {
            const string site="https://novel.example/",media="https://cdn.example/air.m3u8",player="https://player.partner.example/on-air";
            object Row(string id,string url,string type="Q2001305")=>new{
                station=new{value="http://www.wikidata.org/entity/"+id},type=new{value="http://www.wikidata.org/entity/"+type},
                url=new{value=url},label=new{value="Novel Station"},code=new{value="DE"},site=new{value=site}};
            var body=JsonSerializer.Serialize(new{results=new{bindings=new[]{
                Row("Q10","https://old.example/offline"),Row("Q11","https://same.example/live"),Row("Q12","https://same.example/live"),
                Row("Q13","http://127.0.0.1/live"),Row("Q14","https://radio.example/listen","Q14350")}}});
            var stations=BroadcastIndex.Parse(body);
            Check("Shared addresses and local network entries excluded",stations.Count==2);
            Check("Market, alias and channel identity",BroadcastIndex.Match(stations,[new("Novel Station","",Country:"DE",ChannelId:"Novel.de",Aliases:["NSD"])],"NSD","TV",["DE"]).Single().ChannelId=="Novel.de" &&
                BroadcastIndex.Match(stations,[],"Novel Station","TV",["FR"]).Count==0);
            var visits=new List<string>();
            Task<WebDocument> Fetch(string url,CancellationToken ct)
            {
                visits.Add(url);
                if(url.Contains("bing.com"))return Task.FromResult(new WebDocument(url,"<rss><channel><item><title>Novel Station live</title><link>"+site+"today</link></item><item><title>Novel Stationary</title><link>"+site+"unrelated</link></item></channel></rss>","application/xml"));
                if(url.Contains("duckduckgo.com"))return Task.FromResult(new WebDocument(url,"<div class='no-results'>No results</div>","text/html"));
                if(url.EndsWith("/offline"))throw new IOException("Offline");
                if(url=="https://radio.example/listen")return Task.FromResult(new WebDocument(url,"","audio/mpeg"));
                string text=url==site+"today" ? "<a href='"+player+"'>Novel Station Live</a><a href='https://ad.example/live'>Live</a>" :
                    url==player ? "<source src='"+media+"'>" : url==media ? "#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:7\n#EXTINF:4,\ns.ts" : "";
                return Task.FromResult(new WebDocument(url,text,"text/plain"));
            }
            var web=new WebDiscovery(Fetch);
            var template=new SourceSettings().WebSearchTemplate;
            var plan=new WebSearchPlan(35,6,12,20,1,6,3);
            var tv=await web.Search("Novel Station","TV",["DE"],[],[],template,null,CancellationToken.None,plan,published:stations);
            Check("Search reaches new official site and named external player after a dead published link",
                tv.Stations.SingleOrDefault()?.Url==media && !visits.Contains(site+"unrelated")&&!visits.Contains("https://ad.example/live"),visits.ToArray());
            var radio=await web.Search("Novel Station","Radio",["DE"],[],[],template,null,CancellationToken.None,plan,published:stations);
            Check("Publisher radio endpoint is recognized from returned audio MIME",radio.Stations.Any(s=>s.Url=="https://radio.example/listen"));
            if(network)
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
                string temp=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!,"public-index-"+Guid.NewGuid().ToString("N"));
                var published=await new SmartCatalog(temp).PublishedBroadcasts(timeout.Token);
                Check("Fresh Wikidata index",published.Stations.Count>0,new{rows=published.Stations.Count,countries=published.Stations.Select(s=>s.Country).Where(c=>c.Length>0).Distinct().Count(),published.Detail});
                bool decoded=false;
                foreach(string name in new[]{"hr-fernsehen","München TV"}){
                    var run=await new WebDiscovery().Search(name,"TV",["DE"],[],[],template,null,timeout.Token,plan,published:published.Stations);
                    foreach(var s in run.Stations.Take(3)){
                        var health=await StreamProbe.Run(s,temp,timeout.Token);
                        checks.Add(new{name="Live decoder / "+s.Name,s.Url,health});
                        decoded|=health.Decoded;
                    }
                    if(decoded)break;
                    checks.Add(new{name,evidence=run.Evidence});
                }
                Check("At least one independent broadcaster decoded with an empty legacy directory",decoded);
            }
        }
        catch(Exception error){Check("Unexpected error",false,error.ToString());}
        File.WriteAllText(report,JsonSerializer.Serialize(new{success,checks},new JsonSerializerOptions{WriteIndented=true}));
        return success?0:1;
    }
}
