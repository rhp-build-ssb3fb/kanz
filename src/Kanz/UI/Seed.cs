using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kanz.Core;

namespace Kanz.UI;

/// <summary>Builds a small, realistic library for screenshots and for a first run. No network.</summary>
public static class Seed
{
    private record Row(string Title, string Url, string Coll, string Tags, string Note, string Text);

    /// <summary>Real page images captured from the sites, bundled so the first screen shows true thumbnails offline.</summary>
    private static byte[]? SeedImage(string url)
    {
        var name =
            url.Contains("sqlite.org", StringComparison.OrdinalIgnoreCase) ? "sqlite.png" :
            url.Contains("smashingmagazine.com", StringComparison.OrdinalIgnoreCase) ? "smashing.png" :
            url.Contains("jamesclear.com", StringComparison.OrdinalIgnoreCase) ? "jamesclear.png" : null;
        if (name == null) return null;
        try
        {
            using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Kanz/Assets/seed/" + name));
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch { return null; }
    }

    public static MainViewModel Create(string? dataDir = null)
    {
        dataDir ??= Path.Combine(Path.GetTempPath(), "kanz-seed-" + Guid.NewGuid().ToString("N")[..8]);
        if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true);
        var store = new Store(dataDir);

        var tech = store.AddCollection("تقنية");
        var ai = store.AddCollection("الذكاء الاصطناعي", tech);
        var design = store.AddCollection("تصميم");
        var books = store.AddCollection("كتب وقراءة");
        var cooking = store.AddCollection("طبخ");
        var travel = store.AddCollection("سفر");
        var research = store.AddCollection("أبحاث");

        var rows = new List<Row>
        {
            new("دليل SQLite للبحث النصي الكامل FTS5", "https://sqlite.org/fts5.html", "تقنية", "قواعد بيانات, بحث", "أساس البحث السريع في كنز", "FTS5 is a virtual table module that provides full-text search functionality to database applications. In their most elementary form, full-text search engines allow the user to efficiently search a large collection of documents for the subset that contain one or more instances of a search term."),
            new("لماذا تعمل النماذج اللغوية الكبيرة؟", "https://jalammar.github.io/illustrated-transformer/", "تقنية/الذكاء الاصطناعي", "ذكاء اصطناعي, شرح", "", "The Transformer is a model architecture that uses attention to draw global dependencies between input and output. It allows for significantly more parallelization and can reach a new state of the art in translation quality."),
            new("أنظمة التصميم: من الألوان إلى المكوّنات", "https://www.smashingmagazine.com/design-systems/", "تصميم", "UI, أنظمة تصميم", "مرجع للبطاقات والألوان", "A design system is a collection of reusable components guided by clear standards that can be assembled together to build any number of applications."),
            new("الطباعة العربية على الشاشات الصغيرة", "https://www.fonts.google.com/knowledge/arabic-typography", "تصميم", "خطوط, عربي", "", "Arabic typography relies on cursive joining and contextual forms. Line height and letter spacing need care when the interface is set right to left."),
            new("كتاب: العادات الذرية — ملخص الفصول", "https://jamesclear.com/atomic-habits-summary", "كتب وقراءة", "كتب, إنتاجية", "قرأته مرتين", "Small habits compound into remarkable results. The book explains how to build systems that make good habits obvious, attractive, easy and satisfying."),
            new("قائمة قراءة الشتاء", "https://www.goodreads.com/shelf/show/winter", "كتب وقراءة", "قراءة", "", "A reading list of novels and essays collected for the winter months, with notes on why each one is worth the time."),
            new("الكشري المصري على طريقة البيت", "https://www.hungryinlove.com/koshari", "طبخ", "وصفات, مصري", "نجربها الجمعة", "Koshari is Egypt's national dish: rice, lentils, pasta, spiced tomato sauce, chickpeas and crispy onions, layered in a bowl and finished with vinegar."),
            new("خمسة أيام في إسطنبول: خطة عملية", "https://www.earthtrekkers.com/istanbul-itinerary/", "سفر", "سفر, تركيا", "", "A five day Istanbul itinerary covering Sultanahmet, the Bosphorus, Kadikoy and the food streets of Beyoglu, with transit notes and opening hours."),
            new("ورقة بحثية: قياس زمن الاستجابة في واجهات البحث", "https://arxiv.org/abs/2104.00001", "أبحاث", "أبحاث, أداء", "", "We study perceived latency in search interfaces and show that results appearing under 100 milliseconds are experienced as instantaneous by most users."),
            new("Rust في سطر أوامر واحد", "https://doc.rust-lang.org/book/ch01-02-hello-world.html", "تقنية", "برمجة, Rust", "", "The Rust book's first program: compiling and running hello world with rustc and cargo, and what each file in a cargo project does."),
            new("مرجع ألوان Tailwind", "https://tailwindcss.com/docs/customizing-colors", "تصميم", "ألوان, مراجع", "", "The default color palette, how to customize it, and how to use CSS variables so themes can switch at runtime."),
            new("مقدمة في قواعد البيانات المحلية أولاً", "https://www.inkandswitch.com/local-first/", "أبحاث", "أبحاث, برمجة", "الفكرة الأساسية لكنز", "Local-first software keeps the primary copy of your data on your own device, so the app works offline and stays fast, while still allowing collaboration when a network is available."),
            new("دليل استيراد الإشارات من كروم", "https://support.google.com/chrome/answer/96816", "تقنية", "كروم, استيراد", "", "Chrome exports bookmarks as an HTML file in the Netscape format and keeps a live Bookmarks JSON file inside the user profile folder."),
            new("أفضل أفلام 2026 حتى الآن", "https://www.rogerebert.com/best-of-2026", "كتب وقراءة", "أفلام", "", "A running list of the year's best films, updated monthly with short reviews and where each one is streaming."),
            new("مقدمة في الطباعة العربية على الويب", "https://www.w3.org/International/articles/arabic-typography/", "تصميم", "خطوط, عربي, ويب", "", "An introduction to Arabic script on the web: bidirectional text, shaping, and the fonts that handle both well."),
            new("وصفة الحمص بالطحينة", "https://www.seriouseats.com/hummus-recipe", "طبخ", "وصفات", "", "A smooth hummus recipe with a note on ice water and over-cooking the chickpeas for a lighter texture."),
        };

        int i = 0;
        foreach (var r in rows)
        {
            var b = new Bookmark
            {
                Url = r.Url,
                Title = r.Title,
                Excerpt = TextUtil.Excerpt(r.Text, 180),
                Note = r.Note,
                Tags = TextUtil.SplitTags(r.Tags),
                CreatedAt = TextUtil.Iso(DateTime.UtcNow.AddDays(-(i * 2) - 1).AddHours(-i)),
                AddedVia = "seed"
            };
            if (!string.IsNullOrEmpty(r.Coll))
            {
                var parts = r.Coll.Split('/');
                b.CollectionId = store.EnsureCollectionPath(parts);
            }
            var id = store.Save(b, false);
            var hash = UrlUtil.FileNameFor(UrlUtil.Normalize(r.Url), "");
            var thumb = Path.Combine(store.DataDir, "thumbs", hash + ".png");
            var bytes = SeedImage(r.Url) ?? Thumbs.Placeholder(UrlUtil.Domain(r.Url), r.Title);
            File.WriteAllBytes(thumb, bytes);
            var text = Path.Combine(store.DataDir, "archive", hash + ".txt");
            File.WriteAllText(text, r.Text);
            var snap = Path.Combine(store.DataDir, "snapshots", hash + ".png");
            File.WriteAllBytes(snap, Thumbs.PageSnapshot(r.Title, UrlUtil.Domain(r.Url), r.Url, r.Text));
            var saved = store.Get(id);
            if (saved != null)
            {
                saved.ThumbPath = thumb;
                saved.TextPath = text;
                saved.ArchivePath = text;
                saved.WordCount = TextUtil.WordCount(r.Text);
                saved.ReadMinutes = Math.Max(1, saved.WordCount / 220);
                saved.Kind = r.Text.Length > 300 ? "article" : "link";
                store.Update(saved);
            }
            if (i == 0)
            {
                store.AddHighlight(id, "full-text search engines allow the user to efficiently search a large collection of documents", "هذا هو أساس البحث في كنز", "amber");
                store.AddHighlight(id, "FTS5 is a virtual table module", "", "teal");
            }
            if (i == 3) store.AddHighlight(id, "Line height and letter spacing need care when the interface is set right to left.", "", "amber");
            i++;
        }

        // a duplicate pair for the duplicates screen
        var dupA = new Bookmark { Url = "https://www.earthtrekkers.com/istanbul-itinerary/?utm_source=newsletter", Title = "خمسة أيام في إسطنبول: خطة عملية", Tags = TextUtil.SplitTags("سفر, تركيا"), CreatedAt = TextUtil.Iso(DateTime.UtcNow.AddDays(-9)) };
        var dupB = new Bookmark { Url = "https://earthtrekkers.com/istanbul-itinerary", Title = "خمسة أيام في إسطنبول: خطة عملية", Note = "نسخة ثانية فيها ملاحظات", Tags = TextUtil.SplitTags("سفر, خطط"), CreatedAt = TextUtil.Iso(DateTime.UtcNow.AddDays(-3)) };
        foreach (var dup in new[] { dupA, dupB })
        {
            var dupId = store.Save(dup, false, forceNew: true);
            var dhash = UrlUtil.FileNameFor(UrlUtil.Normalize(dup.Url), "");
            var dthumb = Path.Combine(store.DataDir, "thumbs", dhash + ".png");
            File.WriteAllBytes(dthumb, Thumbs.Placeholder(UrlUtil.Domain(dup.Url), dup.Title));
            var dsaved = store.Get(dupId);
            if (dsaved != null) { dsaved.ThumbPath = dthumb; store.Update(dsaved); }
        }

        store.AddSavedSearch("عربي فقط", "لغة:عربي");
        store.AddSavedSearch("لم يُقرأ", "note:false");

        var vm = new MainViewModel(store);
        vm.RefreshNav();
        vm.RunSearch();
        return vm;
    }
}
