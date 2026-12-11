package com.swir.stream;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;
import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class BroadcastIndex {
    private static final Pattern ENTITY=Pattern.compile("https?://www\\.wikidata\\.org/entity/(Q[1-9][0-9]*)");
    private List<Station> cached=Collections.emptyList();
    private long fetchedAt;

    static String endpoint() throws IOException {
        InputStream input=BroadcastIndex.class.getResourceAsStream("/broadcast-index.rq");
        if (input==null) throw new IOException("Brak zapytania o adresy transmisji.");
        try(BufferedReader reader=new BufferedReader(new InputStreamReader(input,StandardCharsets.UTF_8))) {
            List<String> lines=new ArrayList<>();String line;
            while((line=reader.readLine())!=null)lines.add(line);
            return "https://query.wikidata.org/sparql?format=json&query="+URLEncoder.encode(String.join("\n",lines).trim(),"UTF-8");
        }
    }

    private static String field(JSONObject row,String key) {
        JSONObject cell=row.optJSONObject(key);
        return cell==null?"":cell.optString("value","");
    }
    private static String entity(String value) {
        Matcher match=ENTITY.matcher(value);
        return match.matches()?match.group(1):"";
    }
    static boolean safeAddress(String url) {
        return !url.isEmpty() && url.length()<=4096 && SourceExplorerRules.allowedPage(url) && !SourceExplorerRules.clientPath(url)
                && !SourceExplorerRules.explicitPortalPath(url) && !PublicHttp.browserOnly(url) && !SourceExplorerRules.privateText(url);
    }
    static List<Station> parse(String body) throws IOException {
        List<Station> found=new ArrayList<>();
        Map<String,String> owners=new HashMap<>();
        Set<String> shared=new HashSet<>(),seen=new HashSet<>();
        try {
            JSONArray bindings=new JSONObject(body).getJSONObject("results").getJSONArray("bindings");
            for(int i=0;i<bindings.length();i++) {
                JSONObject row=bindings.optJSONObject(i);
                if(row==null)continue;
                String id=entity(field(row,"station")), type=entity(field(row,"type"));
                String name=field(row,"label").trim(),url=field(row,"url"),country=field(row,"code");
                if(id.isEmpty() || !(type.equals("Q14350") || type.equals("Q1616075") || type.equals("Q2001305")) ||
                        name.isEmpty() || name.length()>160 || !country.matches("(?:[A-Z]{2})?") ||
                        SourceExplorerRules.privateText(name) || !safeAddress(url))continue;
                String previous=owners.put(url,id);
                if(previous!=null && !previous.equals(id))shared.add(url);
                Station s=new Station();
                s.kind=type.equals("Q14350")?"radio":"tv";s.id="wd:"+id;s.name=name;s.country=WorldMarkets.canonical(country);
                s.url=url;s.homepage=field(row,"site");if(!safeAddress(s.homepage))s.homepage="";s.origin="Wikidata";
                if(seen.add(url+"|"+s.country+"|"+s.kind+"|"+s.homepage))found.add(s);
            }
        } catch(JSONException e) {throw new IOException("Niezgodna odpowiedź Wikidanych.",e);}
        List<Station> unique=new ArrayList<>();
        for(Station s:found)if(!shared.contains(s.url))unique.add(s);
        if(unique.isEmpty())throw new IOException("Brak publicznych adresów w indeksie transmisji.");
        return unique;
    }

    List<Station> load(PublicHttp.Fetcher fetcher,java.util.concurrent.atomic.AtomicBoolean cancel) throws IOException {
        long now=System.currentTimeMillis();
        synchronized(this){if(now>=fetchedAt && now-fetchedAt<6*3600000L && !cached.isEmpty())return cached;}
        PublicHttp.Document doc=fetcher.fetch(endpoint(),cancel);
        if(!CatalogRepository.usable(doc,CatalogRepository.MAX_AGE))throw new IOException("Nieaktualny indeks transmisji.");
        List<Station> rows=parse(doc.text);
        PublicHttp.checkCancelled(cancel);
        synchronized(this){fetchedAt=doc.fetchedAt;cached=rows;}
        return rows;
    }

    static WebCrawler.BroadcasterIndex sites(List<Station> published) {
        List<Station> sites=new ArrayList<>();
        for(Station s:published)if(!s.homepage.isEmpty()){Station page=WebCrawler.copy(s);page.url=s.homepage;sites.add(page);}
        return new WebCrawler.BroadcasterIndex(sites);
    }
    static Station identify(WebCrawler.Hit hit,WebCrawler.BroadcasterIndex sites) {
        Station result=null;
        for(Station s:sites.matchingHost(hit.url))if(BroadcasterLinks.hasName(hit.title,s.name)){
            if(result!=null && (!s.key().equals(result.key()) || !s.country.equals(result.country)))return null;
            result=s;
        }
        return result!=null && safeAddress(hit.url)?result:null;
    }

    static List<Station> match(List<Station> rows,CatalogRepository.DirectoryIndex index,Set<String> countries,String query) {
        List<Station> selected=new ArrayList<>();
        for(Station s:rows) {
            if(!countries.isEmpty()&&!countries.contains(s.country))continue;
            Station candidate=s;
            if(s.kind.equals("tv")&&!s.country.isEmpty()) {
                List<Station> names=index.names.get(Station.normalizeName(s.name));
                Station known=null;
                if(names!=null)for(Station item:names)if(item.country.equals(s.country)){
                    if(known!=null){known=null;break;}
                    known=item;
                }
                if(known!=null){
                    candidate=WebCrawler.copy(s);
                    candidate.id=known.id;candidate.group=known.group;
                    List<String> aliases=new ArrayList<>(Arrays.asList(known.aliases));aliases.add(known.name);
                    candidate.aliases=aliases.toArray(new String[0]);
                }
            }
            if(query.isEmpty() || M3u.matches(query,candidate))selected.add(candidate);
        }
        return selected;
    }
}
