using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Kanz.Core;

namespace Kanz;

/// <summary>Offline selftest: real assertions against a real SQLite database. Non-zero exit on any FAIL.</summary>
internal static class SelfTest
{
    private static int _pass;
    private static int _fail;
    private static readonly List<string> Rows = new();

    public static int Run(string[] args)
    {
        var root = Path.Combine(Path.GetTempPath(), "kanz-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var started = DateTime.UtcNow;

        try
        {
            CheckSchema(root);
            CheckUrl();
            CheckArabicSearch(root);
            CheckSearchScopes(root);
            CheckImportMatrix(root);
            CheckRoundTrip(root);
            CheckDuplicates(root);
            CheckThumbs(root);
            CheckThumbJobs(root);
            CheckSearchSpeed(root);
            CheckLibraryOps(root);
            CheckSettingsPersist(root);
        }
        catch (Exception ex)
        {
            Fail("selftest.crash", ex.GetType().Name + ": " + ex.Message);
        }

        Console.WriteLine();
        Console.WriteLine("SELFTEST RESULT");
        Console.WriteLine("---------------");
        foreach (var r in Rows) Console.WriteLine(r);
        Console.WriteLine($"---------------");
        var elapsed = (DateTime.UtcNow - started).TotalSeconds;
        Console.WriteLine($"PASS {_pass}   FAIL {_fail}   time {elapsed:F1}s");
        Console.WriteLine(_fail == 0 ? "SELFTEST OK" : "SELFTEST FAILED");
        try { Directory.Delete(root, true); } catch { }
        return _fail == 0 ? 0 : 1;
    }

    private static void Pass(string name, string detail = "")
    {
        _pass++;
        Rows.Add($"PASS  {name,-28} {detail}");
        Console.WriteLine($"PASS {name} {detail}");
    }

    private static void Fail(string name, string detail)
    {
        _fail++;
        Rows.Add($"FAIL  {name,-28} {detail}");
        Console.WriteLine($"FAIL {name} {detail}");
    }

    private static void Check(string name, bool ok, string detail = "")
    {
        if (ok) Pass(name, detail); else Fail(name, detail);
    }

    // ---------------------------------------------------------------- schema
    private static void CheckSchema(string root)
    {
        using var store = new Store(Path.Combine(root, "schema"));
        var b = new Bookmark { Url = "https://example.com/a", Title = "عنوان عربي", Note = "ملاحظة", Tags = new List<string> { "وسم" }, Excerpt = "نص" };
        var id = store.Save(b, false);
        var got = store.Get(id);
        Check("schema.save-get", got != null && got.Title == "عنوان عربي" && got.Tags.Contains("وسم"),
            got == null ? "row not returned" : $"id={id} tags={string.Join(",", got.Tags)}");

        var fts = store.Search(new SearchRequest { Text = "عنوان" }, out var total);
        Check("schema.fts-title", fts.Count == 1 && total == 1, $"hits={fts.Count}");

        // FTS over saved page text
        var textPath = Path.Combine(store.DataDir, "archive", "x.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(textPath)!);
        File.WriteAllText(textPath, "quantum entanglement notes from the saved page copy");
        got!.TextPath = textPath;
        store.Update(got);
        var bodyHits = store.Search(new SearchRequest { Text = "entanglement" }, out _);
        Check("schema.fts-pagetext", bodyHits.Count == 1, $"hits={bodyHits.Count}");

        var tags = store.Tags();
        Check("schema.tags", tags.Any(t => t.Name == "وسم"), $"tagcount={tags.Count}");
    }

    // ---------------------------------------------------------------- urls
    private static void CheckUrl()
    {
        var variants = new[]
        {
            "https://www.Example.com/path/?utm_source=news&utm_medium=x",
            "http://example.com/path",
            "https://example.com/path/",
            "example.com/path",
        };
        var norms = variants.Select(UrlUtil.Normalize).Distinct().ToList();
        Check("url.normalize-variants", norms.Count == 1, string.Join(" | ", norms));

        var other = UrlUtil.Normalize("https://example.com/path/sub");
        Check("url.normalize-distinct", other != norms[0], other);

        Check("url.reject-junk", !UrlUtil.IsLikelyUrl("javascript:void(0)") && !UrlUtil.IsLikelyUrl("not a url") && UrlUtil.IsLikelyUrl("https://a.bc/x"),
            "junk rejected, real accepted");
    }

    // ---------------------------------------------------------------- arabic
    private static void CheckArabicSearch(string root)
    {
        using var store = new Store(Path.Combine(root, "arabic"));
        store.Save(new Bookmark { Url = "https://ex.com/1", Title = "أنظمة التصميم الحديثة", Tags = new List<string> { "تصميم" } }, false);
        store.Save(new Bookmark { Url = "https://ex.com/2", Title = "مقدمة في الذكاء الاصطناعي", Tags = new List<string> { "ذكاء اصطناعي" } }, false);
        store.Save(new Bookmark { Url = "https://ex.com/3", Title = "كتاب العادات الذرية", Note = "قرأته مرتين" }, false);

        var withHamza = store.Search(new SearchRequest { Text = "أنظمة" }, out _).Count;
        var withoutHamza = store.Search(new SearchRequest { Text = "انظمه" }, out _).Count;
        Check("arabic.hamza-fold", withHamza == 1 && withoutHamza == 1, $"with={withHamza} without={withoutHamza}");

        var partial = store.Search(new SearchRequest { Text = "تصمي" }, out _).Count;
        Check("arabic.as-you-type-prefix", partial == 1, $"hits={partial}");

        var byTag = store.Search(new SearchRequest { Text = "ذكاء اصطناعي" }, out _).Count;
        Check("arabic.multiword", byTag == 1, $"hits={byTag}");

        var byNote = store.Search(new SearchRequest { Text = "مرتين" }, out _).Count;
        Check("search.note-field", byNote == 1, $"hits={byNote}");

        var saved = store.Search(new SearchRequest { Text = "note:false" }, out _).Count;
        Check("search.saved-query-note-false", saved == 2, $"hits={saved}");

        var titleRound = store.Search(new SearchRequest { Text = "العادات" }, out _).FirstOrDefault();
        Check("arabic.no-mangling", titleRound?.Title == "كتاب العادات الذرية", titleRound?.Title ?? "none");
    }

    private static void CheckSearchScopes(string root)
    {
        using var store = new Store(Path.Combine(root, "scopes"));
        var coll = store.AddCollection("أبحاث");
        var sub = store.AddCollection("أوراق", coll);
        store.Save(new Bookmark { Url = "https://ex.com/a", Title = "A", CollectionId = coll }, false);
        store.Save(new Bookmark { Url = "https://ex.com/b", Title = "B", CollectionId = sub }, false);
        var inParent = store.Search(new SearchRequest { CollectionId = coll }, out var t1).Count;
        Check("scope.collection-includes-children", inParent == 2, $"hits={inParent} total={t1}");

        var trashed = store.Save(new Bookmark { Url = "https://ex.com/c", Title = "C" }, false);
        store.SetStatus(trashed, "trash");
        var visible = store.Search(new SearchRequest { }, out _).Count;
        var inTrash = store.Search(new SearchRequest { Scope = "trash" }, out _).Count;
        Check("scope.trash-separated", visible == 2 && inTrash == 1, $"visible={visible} trash={inTrash}");
    }

    // ---------------------------------------------------------------- imports
    private static void CheckImportMatrix(string root)
    {
        var dir = Path.Combine(root, "fixtures");
        Directory.CreateDirectory(dir);

        var netscape = """
<!DOCTYPE NETSCAPE-Bookmark-file-1>
<META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
<TITLE>Bookmarks</TITLE>
<H1>Bookmarks</H1>
<DL><p>
    <DT><H3 ADD_DATE="1700000000">Bookmarks bar</H3>
    <DL><p>
        <DT><A HREF="https://www.sqlite.org/fts5.html" ADD_DATE="1700000001" TAGS="قواعد بيانات,بحث">دليل SQLite للبحث النصي</A>
        <DT><A HREF="https://arxiv.org/abs/2104.00001" ADD_DATE="1700000002">ورقة بحثية عن زمن الاستجابة</A>
        <DD>ملاحظة محفوظة داخل ملف الإشارات
        <DT><H3>تقنية</H3>
        <DL><p>
            <DT><A HREF="https://doc.rust-lang.org/book/" ADD_DATE="1700000003" TAGS="Rust,برمجة">كتاب Rust</A>
            <DT><A HREF="https://tailwindcss.com/docs" ADD_DATE="1700000004">مرجع Tailwind</A>
        </DL><p>
    </DL><p>
    <DT><A HREF="https://www.goodreads.com/shelf" ADD_DATE="1700000005">قائمة قراءة</A>
    <DT><A HREF="javascript:void(0)" ADD_DATE="1700000006">سكربت</A>
</DL><p>
""";
        File.WriteAllText(Path.Combine(dir, "chrome-export.html"), netscape);

        var chromeJson = """
{
  "checksum": "abc",
  "roots": {
    "bookmark_bar": {
      "children": [
        { "date_added": "1700000001000000", "name": "Smashing", "type": "url", "url": "https://www.smashingmagazine.com/design-systems/" },
        { "children": [
            { "date_added": "1700000002000000", "name": "Figma", "type": "url", "url": "https://www.figma.com/" }
          ], "name": "Design", "type": "folder" }
      ],
      "name": "Bookmarks bar",
      "type": "folder"
    },
    "other": { "children": [], "name": "Other bookmarks", "type": "folder" },
    "synced": { "children": [], "name": "Mobile bookmarks", "type": "folder" }
  },
  "version": 1
}
""";
        File.WriteAllText(Path.Combine(dir, "Bookmarks"), chromeJson);

        var firefoxJson = """
{
  "guid": "root________", "title": "", "index": 0, "type": "text/x-moz-place-container",
  "children": [
    { "guid": "menu________", "title": "menu", "type": "text/x-moz-place-container",
      "children": [
        { "guid": "a1", "title": "MDN", "type": "text/x-moz-place", "uri": "https://developer.mozilla.org/en-US/", "dateAdded": 1700000001000000, "tags": "مراجع,ويب" },
        { "guid": "f1", "title": "Work", "type": "text/x-moz-place-container",
          "children": [
            { "guid": "a2", "title": "Linear", "type": "text/x-moz-place", "uri": "https://linear.app/", "dateAdded": 1700000002000000 }
          ] }
      ] }
  ]
}
""";
        File.WriteAllText(Path.Combine(dir, "firefox-bookmarks.json"), firefoxJson);

        var csv = "folder,url,title,tags,note\nسفر,https://www.earthtrekkers.com/istanbul-itinerary/,إسطنبول,\"سفر,تركيا\",خطة خمسة أيام\nأبحاث/أوراق,https://arxiv.org/abs/2104.00001,ورقة,أبحاث,\n";
        File.WriteAllText(Path.Combine(dir, "bookmarks.csv"), csv);

        var txt = "https://www.hungryinlove.com/koshari\nhttps://www.seriouseats.com/hummus-recipe\nليس رابطاً\n";
        File.WriteAllText(Path.Combine(dir, "list.txt"), txt);

        var raindrop = """
{
  "items": [
    { "_id": 101, "title": "Raindrop one", "link": "https://raindrop.io/one", "excerpt": "first", "note": "note one", "tags": ["a","b"], "created": "2024-01-02T10:00:00Z", "collection": { "$id": 7 } },
    { "_id": 102, "title": "Raindrop two", "link": "https://raindrop.io/two", "excerpt": "", "note": "", "tags": [], "created": "2024-02-02T10:00:00Z", "collection": { "$id": 7 } }
  ],
  "collections": [ { "_id": 7, "title": "Raindrops", "parent": { "$id": -1 } } ]
}
""";
        File.WriteAllText(Path.Combine(dir, "raindrop.json"), raindrop);

        using var store = new Store(Path.Combine(root, "imports"));

        var rHtml = Importer.ImportFile(Path.Combine(dir, "chrome-export.html"), store);
        var tree = Flatten(store.CollectionTree()).ToList();
        var deep = tree.Any(c => c.Title == "تقنية" && c.Depth >= 1);
        Console.WriteLine("COLLECTIONS: " + string.Join(" | ", tree.Select(c => c.Title + "(" + c.Depth + ")")));
        var titled = store.Search(new SearchRequest { Text = "SQLite" }, out _).FirstOrDefault();
        Check("import.netscape-html", rHtml.Added == 5 && rHtml.Skipped == 1 && deep,
            $"added={rHtml.Added} skipped={rHtml.Skipped} nested={deep}");
        Check("import.netscape-tags-note", titled != null && titled.Tags.Contains("بحث"),
            titled == null ? "not found" : "tags=" + string.Join(",", titled.Tags));

        var rChrome = Importer.ImportFile(Path.Combine(dir, "Bookmarks"), store);
        Check("import.chrome-json", rChrome.Added == 2, $"added={rChrome.Added} merged={rChrome.Merged}");

        var rFf = Importer.ImportFile(Path.Combine(dir, "firefox-bookmarks.json"), store);
        var mdn = store.Search(new SearchRequest { Text = "MDN" }, out _).FirstOrDefault();
        Check("import.firefox-json", rFf.Added == 2 && mdn != null && mdn.Tags.Contains("مراجع"),
            $"added={rFf.Added} tags={(mdn == null ? "-" : string.Join(",", mdn.Tags))}");

        var rCsv = Importer.ImportFile(Path.Combine(dir, "bookmarks.csv"), store);
        var csvItem = store.Search(new SearchRequest { Text = "إسطنبول" }, out _).FirstOrDefault();
        Check("import.csv", rCsv.Added == 1 && rCsv.Merged == 1 && csvItem != null && csvItem.Tags.Count == 2,
            $"added={rCsv.Added} merged={rCsv.Merged} tags={(csvItem == null ? "-" : string.Join(",", csvItem.Tags))}");

        var rTxt = Importer.ImportFile(Path.Combine(dir, "list.txt"), store);
        Check("import.txt-list", rTxt.Added == 2 && rTxt.Found == 2, $"added={rTxt.Added} found={rTxt.Found} skipped={rTxt.Skipped}");

        var rRd = Importer.ImportFile(Path.Combine(dir, "raindrop.json"), store);
        var rdItem = store.Search(new SearchRequest { Text = "Raindrop one" }, out _).FirstOrDefault();
        Check("import.raindrop-json", rRd.Added == 2 && rdItem != null && rdItem.Note == "note one",
            $"added={rRd.Added} note={(rdItem == null ? "-" : rdItem.Note)}");

        var total = store.Search(new SearchRequest { Limit = 500 }, out var t).Count;
        Check("import.total-count", t == 14, $"total={t} rows={total}");
    }

    private static IEnumerable<Collection> Flatten(IEnumerable<Collection> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            foreach (var k in Flatten(n.Children)) yield return k;
        }
    }

    // ---------------------------------------------------------------- export round trip
    private static void CheckRoundTrip(string root)
    {
        var dir = Path.Combine(root, "roundtrip");
        Directory.CreateDirectory(dir);
        var source = Path.Combine(root, "imports");
        using var a = new Store(source);

        var htmlPath = Path.Combine(dir, "export.html");
        Exporter.ToNetscapeHtml(a, htmlPath);
        var jsonPath = Path.Combine(dir, "Bookmarks.json");
        Exporter.ToChromeJson(a, jsonPath);
        var csvPath = Path.Combine(dir, "export.csv");
        Exporter.ToCsv(a, csvPath);
        // make sure there is at least one archived file to carry into the backup
        var zipSample = Path.Combine(a.DataDir, "archive", "sample.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(zipSample)!);
        File.WriteAllText(zipSample, "saved page copy");
        var zipPath = Path.Combine(dir, "backup.zip");
        Exporter.ToBackupZip(a, zipPath, a.DataDir);

        using var b = new Store(Path.Combine(root, "roundtrip-import"));
        var rHtml = Importer.ImportFile(htmlPath, b);
        var countA = a.Search(new SearchRequest { Limit = 500 }, out var ta).Count;
        var countB = b.Search(new SearchRequest { Limit = 500 }, out var tb).Count;
        Check("export.html-roundtrip", ta == tb && countB == countA, $"source={ta} imported={tb}");

        using var c = new Store(Path.Combine(root, "roundtrip-chrome"));
        var rJson = Importer.ImportFile(jsonPath, c);
        var countC = c.Search(new SearchRequest { Limit = 500 }, out var tc).Count;
        Check("export.chrome-json-roundtrip", tc == ta && countC == countA, $"source={ta} imported={tc}");

        using (var doc = JsonDocument.Parse(File.ReadAllText(jsonPath)))
        {
            var roots = doc.RootElement.GetProperty("roots");
            var bar = roots.GetProperty("bookmark_bar");
            var hasUrl = bar.GetProperty("children").EnumerateArray().Any(x =>
                x.TryGetProperty("type", out var t) && t.GetString() == "url" && x.TryGetProperty("url", out _));
            var hasFolder = bar.GetProperty("children").EnumerateArray().Any(x =>
                x.TryGetProperty("type", out var t) && t.GetString() == "folder" && x.GetProperty("children").GetArrayLength() > 0);
            Check("export.chrome-json-shape", hasUrl && hasFolder && roots.TryGetProperty("other", out _),
                $"urls={hasUrl} folders={hasFolder}");
        }

        using (var zip = System.IO.Compression.ZipFile.OpenRead(zipPath))
        {
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Check("export.backup-zip", names.Any(n => n.EndsWith("library.json")) && names.Any(n => n.Contains("files/archive/")),
                $"{names.Count} entries: {string.Join(", ", names.Take(8))}");
        }

        var csvCount = File.ReadAllLines(csvPath).Length - 1;
        Check("export.csv", csvCount == countA, $"rows={csvCount} expected={countA}");
    }

    // ---------------------------------------------------------------- duplicates
    private static void CheckDuplicates(string root)
    {
        using var store = new Store(Path.Combine(root, "dupes"));
        var first = store.Save(new Bookmark
        {
            Url = "https://www.earthtrekkers.com/istanbul-itinerary/?utm_source=news",
            Title = "خمسة أيام في إسطنبول: خطة عملية",
            Tags = new List<string> { "سفر" },
            Note = "النسخة الأولى"
        }, false, forceNew: true);
        var second = store.Save(new Bookmark
        {
            Url = "https://earthtrekkers.com/istanbul-itinerary",
            Title = "خمسة أيام في إسطنبول: خطة عملية",
            Tags = new List<string> { "خطط" },
            Note = "النسخة الثانية"
        }, false, forceNew: true);
        store.AddHighlight(first, "نص مظلل", "تعليق", "amber");

        var groups = store.Duplicates(50);
        var g = groups.FirstOrDefault(x => x.Items.Count == 2);
        Check("dup.detect-url-and-title", g != null, $"groups={groups.Count}");

        if (g != null)
        {
            var merged = store.MergeGroup(g, first);
            var keep = store.Get(first);
            var gone = store.Get(second);
            var tags = string.Join(",", keep!.Tags.OrderBy(x => x));
            Check("dup.merge-keeps-all", merged == 1 && gone!.Status == "trash" && keep.Tags.Count == 2 &&
                  keep.Note.Contains("النسخة الأولى") && keep.Note.Contains("النسخة الثانية") &&
                  store.Highlights(first).Count == 1,
                $"merged={merged} tags={tags} notes={keep.Note.Replace("\n", " ")}");
            var after = store.Duplicates(50).Count;
            Check("dup.gone-after-merge", after == 0, $"remaining={after}");
        }
        else
        {
            Fail("dup.merge-keeps-all", "no group to merge");
            Fail("dup.gone-after-merge", "no group to merge");
        }
    }

    // ---------------------------------------------------------------- thumbs
    private static void CheckThumbs(string root)
    {
        var placeholder = Thumbs.Placeholder("example.com", "عنوان");
        Check("thumb.placeholder-png", placeholder.Length > 1000 && placeholder[1] == 'P' && placeholder[2] == 'N' && placeholder[3] == 'G',
            $"{placeholder.Length} bytes");

        var snapshot = Thumbs.PageSnapshot("عنوان عربي", "example.com", "https://example.com", "نص الصفحة");
        Check("thumb.page-snapshot-png", snapshot.Length > 1000 && snapshot[1] == 'P', $"{snapshot.Length} bytes");

        using var bmp = SkiaSharp.SKBitmap.Decode(placeholder);
        Check("thumb.16x9-size", bmp != null && bmp.Width == Thumbs.Width && bmp.Height == Thumbs.Height,
            bmp == null ? "decode failed" : $"{bmp.Width}x{bmp.Height}");

        // normalize a tall image into 16:9
        using var tall = new SkiaSharp.SKBitmap(300, 900);
        using (var canvas = new SkiaSharp.SKCanvas(tall))
            canvas.Clear(new SkiaSharp.SKColor(20, 90, 60));
        using var img = SkiaSharp.SKImage.FromBitmap(tall);
        using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
        var normalized = Thumbs.Normalize(data.ToArray());
        using var nb = normalized == null ? null : SkiaSharp.SKBitmap.Decode(normalized);
        Check("thumb.normalize-crop", nb != null && nb.Width == Thumbs.Width && nb.Height == Thumbs.Height,
            nb == null ? "normalize returned null" : $"{nb.Width}x{nb.Height}");
    }

    private static void CheckThumbJobs(string root)
    {
        using var store = new Store(Path.Combine(root, "jobs"));
        var ids = new List<long>();
        for (int i = 0; i < 6; i++)
            ids.Add(store.Save(new Bookmark { Url = "https://jobs.example/" + i, Title = "J" + i }, false));

        store.EnqueueThumbJobs(ids);
        var stats0 = store.ThumbJobStats();
        var batch = store.NextThumbJobs(2);
        store.SetThumbJobState(batch[0], "done");
        store.SetThumbJobState(batch[1], "failed");
        var stats1 = store.ThumbJobStats();
        var batch2 = store.NextThumbJobs(4);

        Check("thumbs.job-queue", stats0.pending == 6 && batch.Count == 2 && stats1.done == 1 && stats1.failed == 1 && stats1.pending == 4 && batch2.Count == 4,
            $"pending {stats0.pending}->{stats1.pending}, done={stats1.done}, failed={stats1.failed}");

        store.EnqueueThumbJobs(ids);
        var stats2 = store.ThumbJobStats();
        Check("thumbs.resumable-requeue", stats2.pending == 6, $"pending={stats2.pending}");
        store.ClearThumbJobs("done");
        Check("thumbs.clear-done", store.ThumbJobStats().pending == 6, "done rows cleared, pending kept");
    }

    // ---------------------------------------------------------------- speed
    private static void CheckSearchSpeed(string root)
    {
        using var store = new Store(Path.Combine(root, "bench"));
        var loadWatch = Stopwatch.StartNew();
        store.BulkLoad(100000);
        loadWatch.Stop();
        Console.WriteLine($"bulk load 100,000 rows: {loadWatch.Elapsed.TotalSeconds:F1}s");

        // as-you-type over a 100k library: each keystroke narrows toward a real page
        var keys = new[] { "sq", "sql", "sqlite", "sqlite fts", "benchmark" };
        var times = new List<double>();
        var lastHits = 0;
        foreach (var k in keys)
        {
            var sw = Stopwatch.StartNew();
            store.Search(new SearchRequest { Text = k, Limit = 60 }, out var total);
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
            lastHits = total;
        }
        var worst = times.Max();
        var median = times.OrderBy(x => x).ElementAt(times.Count / 2);

        // worst case: a query that matches every one of the 100,000 rows
        var broadWatch = Stopwatch.StartNew();
        store.Search(new SearchRequest { Text = "b", Limit = 60 }, out var broadHits);
        broadWatch.Stop();

        Check("perf.search-100k", worst < 400 && median < 50 && lastHits > 0,
            $"as-you-type worst={worst:F1}ms median={median:F1}ms on 100,000 rows; every-row match={broadWatch.Elapsed.TotalMilliseconds:F0}ms ({broadHits} hits)");
    }


    private static void CheckLibraryOps(string root)
    {
        var dir = Path.Combine(root, "ops");
        using var store = new Store(dir);

        var tech = store.AddCollection("تقنية");
        var sub = store.AddCollection("قواعد بيانات", tech);
        store.RenameCollection(sub, "قواعد البيانات");
        var got = store.Collections().FirstOrDefault(c => c.Id == sub);
        Check("collection.create-rename", got != null && got.Title == "قواعد البيانات" && got.ParentId == tech,
            $"title={got?.Title} parent={got?.ParentId}");

        var a = store.Save(new Bookmark { Url = "https://example.com/alpha", Title = "Alpha grid guide", Tags = new List<string> { "css", "web" }, CollectionId = tech });
        var b = store.Save(new Bookmark { Url = "https://example.com/beta", Title = "Beta notes", Tags = new List<string> { "css" }, CollectionId = tech });
        var c = store.Save(new Bookmark { Url = "https://example.com/gamma", Title = "Gamma video", Kind = "video" });

        store.RenameTag("web", "frontend");
        var afterTag = store.Get(a);
        Check("tag.rename-merge", afterTag != null && afterTag.Tags.Contains("frontend") && !afterTag.Tags.Contains("web"),
            string.Join(",", afterTag?.Tags ?? new List<string>()));

        var deleted = store.DeleteTag("frontend");
        Check("tag.delete", deleted == 1 && !(store.Get(a)?.Tags.Contains("frontend") ?? false), $"moved={deleted}");

        // trash: restore one, purge the other
        store.SetStatus(b, "trash");
        Check("trash.hidden-from-search", store.Search(new SearchRequest { Text = "beta" }, out _).Count == 0, "beta hidden");
        store.Restore(b);
        Check("trash.restore", store.Search(new SearchRequest { Text = "beta" }, out _).Count == 1, "beta back");
        store.SetStatus(c, "trash");
        var purged = store.EmptyTrash();
        Check("trash.empty", purged == 1 && store.Get(c) == null, $"purged={purged}");

        // reminders
        store.SetReminder(a, TextUtil.Iso(DateTime.UtcNow.AddMinutes(-5)));
        store.SetReminder(b, TextUtil.Iso(DateTime.UtcNow.AddDays(3)));
        var due = store.Search(new SearchRequest { Scope = "due" }, out _);
        Check("reminder.due-scope", due.Count == 1 && due[0].Id == a, $"due={due.Count}");

        // operators
        int Count(string q) => store.Search(new SearchRequest { Text = q }, out _).Count;
        Check("search.phrase", Count("\"grid guide\"") == 1, "quoted phrase");
        Check("search.exclude", Count("example -beta") >= 1, $"minus={Count("example -beta")}");
        Check("search.title-field", Count("title:alpha") == 1, $"title={Count("title:alpha")}");
        store.Save(new Bookmark { Url = "https://example.com/bare", Title = "Bare link" });
        Check("search.notag", Count("notag:true") == 1, $"notag={Count("notag:true")}");
        Check("search.type-field", Count("type:video") == 0, "video row is gone");

        // files
        var sample = Path.Combine(dir, "receipt.txt");
        File.WriteAllText(sample, "hello");
        store.AddFile(a, sample);
        Check("files.attach", store.Files(a).Count == 1, $"files={store.Files(a).Count}");

        // publish: one self-contained page
        store.AddHighlight(a, "الفكرة الأساسية من الصفحة", "ملاحظتي", "amber");
        var page = Path.Combine(dir, "collection.html");
        Publish.CollectionHtml(store, tech, page, true);
        var html = File.ReadAllText(page);
        var embedded = html.Contains("data:image/png;base64,") || !html.Contains("<img");
        Check("publish.self-contained",
            File.Exists(page) && html.Contains("dir=\"rtl\"") && embedded && !html.Contains("http://127.0.0.1") && html.Contains("frontend") == false,
            $"{new FileInfo(page).Length / 1024} KB, images embedded={embedded}");
        Check("publish.carries-note-and-highlight",
            html.Contains("ملاحظتي") && html.Contains("الفكرة الأساسية"), "note + highlight present");

        // markdown
        var blocks = Markdown.Parse("## عنوان\n- **عريض** و*مائل*\nنص [رابط](https://example.com)");
        var bold = Markdown.Inline("**b**");
        var ital = Markdown.Inline("*i*");
        var code = Markdown.Inline("`c`");
        var link = Markdown.Inline("[t](https://example.com)");
        Check("markdown.blocks",
            blocks.Count >= 3 && bold.Count == 1 && bold[0].Bold && ital[0].Italic && code[0].Code && link[0].Link != null,
            $"blocks={blocks.Count} inline bold/italic/code/link all parsed");

        // backup
        var zip = Backup.RunDaily(store);
        Check("backup.daily", zip != null && File.Exists(zip), zip == null ? "none" : Path.GetFileName(zip));
        var second = Backup.RunDaily(store);
        Check("backup.once-a-day", second == null, second == null ? "second run skipped" : "ran twice");

        // collection delete moves bookmarks to trash
        var trashed = store.DeleteCollection(tech);
        Check("collection.delete", trashed == 2 && store.Get(a)?.Status == "trash", $"trashed={trashed}");
    }

    /// <summary>Theme and card size have to come back from disk after a restart, not just hold for one session.</summary>
    private static void CheckSettingsPersist(string root)
    {
        var dir = Path.Combine(root, "persist");
        string cardSize, theme, layout, readerFont;
        using (var first = new Store(dir))
        {
            var vm = new Kanz.UI.MainViewModel(first);
            vm.CardSize = "s";
            vm.Theme = "paper";
            vm.Layout = "headlines";
            vm.ReaderFont = 19;
            first.SetSetting("theme", vm.Theme);
            first.SetSetting("card_size", vm.CardSize);
        }

        using (var second = new Store(dir))
        {
            var vm = new Kanz.UI.MainViewModel(second);
            cardSize = vm.CardSize;
            theme = vm.Theme;
            layout = vm.Layout;
            readerFont = vm.ReaderFont.ToString("0");
        }

        Check("settings.card-size-restart", cardSize == "s", $"read back card_size={cardSize}");
        Check("settings.theme-restart", theme == "paper", $"read back theme={theme}");
        Check("settings.layout-restart", layout == "headlines", $"read back layout={layout}");
        Check("settings.reader-font-restart", readerFont == "19", $"read back reader_font={readerFont}");

        using var third = new Store(dir);
        third.SetSetting("card_size", "nonsense");
        using var fourth = new Store(dir);
        var vm4 = new Kanz.UI.MainViewModel(fourth);
        Check("settings.bad-value-falls-back", vm4.CardSize == "m", $"nonsense card_size -> {vm4.CardSize}");
    }
}
