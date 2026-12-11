package com.swir.stream;

import java.io.BufferedReader;
import java.io.IOException;
import java.io.StringReader;
import java.net.URI;
import java.util.*;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class PublishedMedia {
    private static final Pattern TAG = Pattern.compile("<(source|audio|video|meta)\\b([^<>]{0,4096})>", Pattern.CASE_INSENSITIVE);
    private static final Pattern ATTRIBUTE = Pattern.compile("\\s+([\\w:-]+)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s'\"><=]+))");
    private static final Pattern OG = Pattern.compile("og:(audio|video)(?::(?:url|secure_url))?", Pattern.CASE_INSENSITIVE);
    private static final Pattern ENTRY = Pattern.compile("(file|title)([1-9]\\d{0,5})\\s*=\\s*(.*)", Pattern.CASE_INSENSITIVE);
    private static final Set<String> DIRECT = new HashSet<>(Arrays.asList("mp4","m4a","webm","mp3","aac","ogg","oga","opus","flac","wav","ts"));

    private static final Set<String> BINARY = new HashSet<>(Arrays.asList("audio/mpeg","audio/aac","audio/aacp","audio/ogg","audio/opus","audio/flac","audio/mp4","audio/webm","audio/wav","video/mp4","video/webm","video/mp2t","application/ogg"));
    static boolean binaryMedia(String mime) { return BINARY.contains(mime); }
    static String fileKind(String url) {
        switch (SourceExplorerRules.extension(url)) {
            case "mp4": case "webm": case "ts": return "video/unknown";
            default: return "audio/unknown";
        }
    }
    static boolean directFile(String url) { return DIRECT.contains(SourceExplorerRules.extension(url)); }

    static String resolve(String base, String raw) {
        raw = raw.trim();
        if (raw.isEmpty() || raw.length() > 4096 || raw.startsWith("#")) return "";
        try {
            String address = new URI(base).resolve(raw).toASCIIString();
            int hash = address.indexOf('#');
            if (hash >= 0) address = address.substring(0, hash);
            return PublicHttp.allowedDocument(address) && !SourcePrivacy.publicCredentials(address) && !PublicHttp.browserOnly(address) ? address : "";
        } catch (IllegalArgumentException | java.net.URISyntaxException ignored) { return ""; }
    }

    static List<String> playerLinks(PublicHttp.Document doc) {
        List<String> result = new ArrayList<>();
        Matcher tags = TAG.matcher(doc.text);
        while (tags.find() && result.size() < 12) {
            String src = "", key = "", content = "";
            Matcher fields = ATTRIBUTE.matcher(tags.group(2));
            while (fields.find()) {
                String value = fields.group(2) != null ? fields.group(2) : fields.group(3) != null ? fields.group(3) : fields.group(4);
                switch (fields.group(1).toLowerCase(Locale.ROOT)) {
                    case "src": src = value; break;
                    case "property": case "name": key = value; break;
                    case "content": content = value; break;
                }
            }
            String raw = tags.group(1).equalsIgnoreCase("meta") ? (OG.matcher(key).matches() ? content : "") : src;
            String url = resolve(doc.url, M3u.entities(raw));
            if (!url.isEmpty() && !result.contains(url)) result.add(url);
        }
        return result;
    }

    static List<WebCrawler.Hit> plsEntries(PublicHttp.Document doc) throws IOException {
        Map<String,String> files = new LinkedHashMap<>(), titles = new HashMap<>();
        BufferedReader reader = new BufferedReader(new StringReader(doc.text.trim().replaceFirst("^\\uFEFF\\s*", "")));
        String header = reader.readLine();
        if (header == null || !"[playlist]".equalsIgnoreCase(header.trim())) return new ArrayList<>();
        String line;
        while ((line = reader.readLine()) != null) {
            if (line.length() > 8192) continue;
            Matcher entry = ENTRY.matcher(line.trim());
            if (!entry.matches()) continue;
            Map<String,String> fields = entry.group(1).equalsIgnoreCase("file") ? files : titles;
            if (fields.size() < 100 || fields.containsKey(entry.group(2))) fields.put(entry.group(2), entry.group(3).trim());
        }
        List<WebCrawler.Hit> hits = new ArrayList<>();
        Set<String> seen = new HashSet<>();
        for (Map.Entry<String,String> file : files.entrySet()) {
            String url = resolve(doc.url, file.getValue());
            if (url.isEmpty() || !SourceExplorerRules.allowedPage(url) || url.equals(doc.url) || !seen.add(url)) continue;
            String title = titles.getOrDefault(file.getKey(), "");
            if (title.isEmpty() || title.length() > 160 || SourceExplorerRules.privateText(title)) title = WebCrawler.host(url);
            hits.add(new WebCrawler.Hit(title, url));
        }
        return hits;
    }
    private PublishedMedia() {}
}
