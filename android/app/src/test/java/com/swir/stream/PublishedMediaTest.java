package com.swir.stream;

import java.util.List;
import java.util.concurrent.atomic.AtomicBoolean;
import org.junit.Test;
import static org.junit.Assert.*;

public class PublishedMediaTest {
    static PublicHttp.Document doc(String url,String body,String type) {
        return new PublicHttp.Document(url,body,type,System.currentTimeMillis(),0);
    }

    @Test public void htmlAndPlsResolvePublishedAddresses() throws Exception {
        String base="https://station.example/player/";
        String html="<source src=../tune><meta content='//cdn.example/live?q=1&amp;x=2' property='og:video:secure_url'>"
                +"<meta property='og:image' content='/art'><video src='http://localhost/feed'>";
        List<String> urls=WebCrawler.media(doc(base,html,"text/html"));
        assertEquals(2,urls.size());
        assertTrue(urls.contains("https://station.example/tune"));
        assertTrue(urls.contains("https://cdn.example/live?q=1&x=2"));
        String body="[playlist]\nTitle2=Radio B\nFile1=//cdn.example/listen\nFile2=../radio/b.opus\n"
                +"File3=//cdn.example/listen\nFile4=http://127.0.0.1/private\nFile5=file:///bad";
        List<WebCrawler.Hit> hits=PublishedMedia.plsEntries(doc(base,body,"audio/x-scpls"));
        assertEquals(2,hits.size());assertEquals("Radio B",hits.get(1).title);
        assertEquals("https://station.example/radio/b.opus",hits.get(1).url);
    }

    @Test public void explorerTurnsPlsAndFlacLinksIntoPlayerResults() throws Exception {
        String home="https://station.example/home";
        SourceExplorer explorer=new SourceExplorer((url,cancel)->url.endsWith(".pls") ?
            doc(url,"[playlist]\nFile1=//audio.example/listen\nTitle1=My Radio","audio/x-scpls") :
            doc(url,"<html><a href='/channel.pls'>Radio</a><a href='/music.flac'>Audio</a></html>","text/html"));
        SourceExplorer.Scan scan=explorer.analyze(home,null,new AtomicBoolean());
        assertTrue(scan.candidates.stream().anyMatch(c->c.url.equals("https://audio.example/listen") &&
                c.evidenceUrl.endsWith("/channel.pls") && c.checkedAt==0 && c.title.equals("My Radio")));
        assertTrue(scan.candidates.stream().anyMatch(c->c.url.endsWith("/music.flac") && c.kind==SourceExplorerRules.Kind.DirectStream));
    }
}
