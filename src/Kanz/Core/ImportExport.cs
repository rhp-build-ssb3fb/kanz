using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kanz.Core;

public static class Importer
{
    public static ImportResult ImportFile(string path, Store store)
    {
        var sw = Stopwatch.StartNew();
        var result = new ImportResult();
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var text = ReadText(path);

        var entries = ext switch
        {
            ".html" or ".htm" => Netscape.Parse(text, result),
            ".json" => JsonImport.Parse(text, result),
            ".csv" => CsvBookmarks.Parse(text, result),
            ".txt" => TxtList.Parse(text, result),
            _ => Guess(text, result)
        };

        result.Found = entries.Count;
        Apply(entries, store, result);
        result.Elapsed = sw.Elapsed;
        return result;
    }

    private static List<Entry> Guess(string text, ImportResult result)
    {
        var t = text.TrimStart();
        if (t.StartsWith("{") || t.StartsWith("[")) return JsonImport.Parse(text, result);
        if (t.Contains("<DL", StringComparison.OrdinalIgnoreCase) || t.Contains("<A HREF", StringComparison.OrdinalIgnoreCase))
            return Netscape.Parse(text, result);
        if (text.Contains(',') && text.Contains('\n')) return CsvBookmarks.Parse(text, result);
        return TxtList.Parse(text, result);
    }

    private static string ReadText(string path)
    {
        using var fs = File.OpenRead(path);
        using var sr = new StreamReader(fs, Encoding.UTF8, true);
        return sr.ReadToEnd();
    }

    public static void Apply(List<Entry> entries, Store store, ImportResult result)
    {
        var collCache = new Dictionary<string, long?>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (!UrlUtil.TryParse(e.Url, out _)) { result.Skipped++; continue; }
            long? collId = null;
            if (e.Folder.Count > 0)
            {
                var key = string.Join("/", e.Folder);
                if (!collCache.TryGetValue(key, out collId))
                {
                    collId = store.EnsureCollectionPath(e.Folder);
                    collCache[key] = collId;
                    result.Collections++;
                }
            }
            var norm = UrlUtil.Normalize(e.Url);
            var existing = store.FindByNorm(norm);
            var b = new Bookmark
            {
                Url = e.Url,
                Title = string.IsNullOrWhiteSpace(e.Title) ? UrlUtil.TitleFromUrl(e.Url) : e.Title,
                Excerpt = e.Excerpt,
                Note = e.Note,
                CollectionId = collId,
                CreatedAt = e.CreatedAt ?? TextUtil.Iso(DateTime.UtcNow),
                AddedVia = "import",
                Source = e.Source,
                Tags = e.Tags
            };
            if (existing != null) { result.Merged++; store.Save(b, true); }
            else { result.Added++; store.Save(b, true); }
        }
    }
}

public sealed class Entry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Excerpt { get; set; } = "";
    public string Note { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public List<string> Folder { get; set; } = new();
    public string? CreatedAt { get; set; }
    public string Source { get; set; } = "";
}

internal static class Netscape
{
    private static readonly Regex ATag = new(@"<A\s+([^>]*)>(.*?)</A>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex H3Tag = new(@"<H3\s*([^>]*)>(.*?)</H3>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Attr = new(@"([A-Za-z_:-]+)\s*=\s*""([^""]*)""", RegexOptions.Compiled);

    public static List<Entry> Parse(string html, ImportResult result)
    {
        var entries = new List<Entry>();
        var stack = new List<string?>();
        string? pendingFolder = null;
        int i = 0;
        while (i < html.Length)
        {
            int h3 = IndexOf(html, "<H3", i);
            int a = IndexOf(html, "<A ", i);
            int dlOpen = IndexOf(html, "<DL", i);
            int dlClose = IndexOf(html, "</DL", i);

            int next = Min(h3, a, dlOpen, dlClose);
            if (next < 0) break;

            if (next == h3)
            {
                var m = H3Tag.Match(html, h3);
                if (m.Success) { pendingFolder = Strip(m.Groups[2].Value); i = m.Index + m.Length; }
                else i = h3 + 3;
            }
            else if (next == a)
            {
                var m = ATag.Match(html, a);
                if (m.Success)
                {
                    var attrs = ParseAttrs(m.Groups[1].Value);
                    attrs.TryGetValue("HREF", out var href);
                    if (!string.IsNullOrWhiteSpace(href))
                    {
                        var e = new Entry
                        {
                            Url = href!,
                            Title = Strip(m.Groups[2].Value),
                            Folder = stack.Where(s => !string.IsNullOrEmpty(s)).Select(s => s!).ToList(),
                            Source = "netscape-html"
                        };
                        if (attrs.TryGetValue("TAGS", out var tags)) e.Tags = TextUtil.SplitTags(tags);
                        if (attrs.TryGetValue("ADD_DATE", out var ad) && long.TryParse(ad, out var unix) && unix > 100000)
                            e.CreatedAt = TextUtil.Iso(DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime);
                        entries.Add(e);
                    }
                    i = m.Index + m.Length;
                }
                else i = a + 3;
            }
            else if (next == dlOpen)
            {
                stack.Add(pendingFolder);
                pendingFolder = null;
                i = dlOpen + 3;
            }
            else
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                i = dlClose + 4;
            }
        }
        return entries;
    }

    private static int IndexOf(string s, string needle, int from) =>
        s.IndexOf(needle, from, StringComparison.OrdinalIgnoreCase);

    private static int Min(params int[] values)
    {
        int best = -1;
        foreach (var v in values) if (v >= 0 && (best < 0 || v < best)) best = v;
        return best;
    }

    private static Dictionary<string, string> ParseAttrs(string raw)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Attr.Matches(raw)) d[m.Groups[1].Value] = m.Groups[2].Value;
        return d;
    }

    public static string Strip(string html)
    {
        var s = Regex.Replace(html, "<[^>]+>", "");
        s = System.Net.WebUtility.HtmlDecode(s);
        return TextUtil.Clean(s);
    }
}

internal static class JsonImport
{
    public static List<Entry> Parse(string json, ImportResult result)
    {
        var entries = new List<Entry>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("roots", out var roots))
        {
            // Chrome / Edge / Brave / Vivaldi
            foreach (var prop in roots.EnumerateObject())
                WalkChrome(prop.Value, new List<string>(), entries);
            return entries;
        }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("children", out _) && root.TryGetProperty("type", out _))
        {
            WalkFirefox(root, new List<string>(), entries);
            return entries;
        }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("bookmarks", out var bms) && bms.ValueKind == JsonValueKind.Array)
        {
            ParseGenericArray(bms, entries);
            return entries;
        }
        if (root.ValueKind == JsonValueKind.Array)
        {
            ParseGenericArray(root, entries);
            return entries;
        }
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in root.EnumerateObject())
                if (prop.Value.ValueKind == JsonValueKind.Array) ParseGenericArray(prop.Value, entries);
        }
        return entries;
    }

    private static void WalkChrome(JsonElement node, List<string> folder, List<Entry> entries)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        var type = node.TryGetProperty("type", out var t) ? t.GetString() : null;
        var name = node.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        if (type == "url")
        {
            var url = node.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            if (url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)) return;
            entries.Add(new Entry
            {
                Url = url,
                Title = name,
                Folder = folder.ToList(),
                CreatedAt = ChromeDate(node),
                Source = "chrome-json"
            });
        }
        else if (node.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array)
        {
            var next = new List<string>(folder);
            if (!string.IsNullOrWhiteSpace(name)) next.Add(name);
            foreach (var k in kids.EnumerateArray()) WalkChrome(k, next, entries);
        }
    }

    private static void WalkFirefox(JsonElement node, List<string> folder, List<Entry> entries)
    {
        var type = node.TryGetProperty("type", out var t) ? t.GetString() : null;
        var title = node.TryGetProperty("title", out var ti) ? ti.GetString() ?? "" : "";
        if (type == "text/x-moz-place")
        {
            var uri = node.TryGetProperty("uri", out var u) ? u.GetString() ?? "" : "";
            var e = new Entry
            {
                Url = uri,
                Title = title,
                Folder = folder.ToList(),
                CreatedAt = FirefoxDate(node),
                Source = "firefox-json"
            };
            if (node.TryGetProperty("tags", out var tg) && tg.ValueKind == JsonValueKind.String)
                e.Tags = TextUtil.SplitTags(tg.GetString() ?? "");
            entries.Add(e);
        }
        else if (node.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array)
        {
            var next = new List<string>(folder);
            if (!string.IsNullOrWhiteSpace(title)) next.Add(title);
            foreach (var k in kids.EnumerateArray()) WalkFirefox(k, next, entries);
        }
    }

    private static void ParseGenericArray(JsonElement arr, List<Entry> entries)
    {
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string Get(params string[] names)
            {
                foreach (var nm in names)
                    if (item.TryGetProperty(nm, out var v))
                        return v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString();
                return "";
            }
            var url = Get("url", "link", "href", "uri");
            if (string.IsNullOrWhiteSpace(url)) continue;
            var e = new Entry
            {
                Url = url,
                Title = Get("title", "name", "text"),
                Note = Get("note", "notes", "description"),
                Excerpt = Get("excerpt", "summary"),
                Source = "json"
            };
            var tags = Get("tags", "tag");
            if (!string.IsNullOrWhiteSpace(tags))
            {
                if (tags.TrimStart().StartsWith("["))
                {
                    try
                    {
                        using var d = JsonDocument.Parse(tags);
                        foreach (var tg in d.RootElement.EnumerateArray()) e.Tags.Add(tg.GetString() ?? "");
                    }
                    catch { e.Tags.AddRange(TextUtil.SplitTags(tags)); }
                }
                else e.Tags.AddRange(TextUtil.SplitTags(tags));
            }
            var folder = Get("folder", "collection", "path");
            if (!string.IsNullOrWhiteSpace(folder)) e.Folder = folder.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
            var created = Get("created", "created_at", "dateAdded");
            if (!string.IsNullOrWhiteSpace(created))
            {
                if (long.TryParse(created, out var ms))
                    e.CreatedAt = TextUtil.Iso(ms > 1000000000000 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime : DateTimeOffset.FromUnixTimeSeconds(ms).UtcDateTime);
                else if (DateTime.TryParse(created, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                    e.CreatedAt = TextUtil.Iso(dt);
            }
            entries.Add(e);
        }
    }

    private static string? ChromeDate(JsonElement node)
    {
        if (!node.TryGetProperty("date_added", out var d)) return null;
        var raw = d.ValueKind == JsonValueKind.String ? d.GetString() : d.GetRawText();
        if (!long.TryParse(raw, out var us) || us <= 0) return null;
        try { return TextUtil.Iso(DateTime.FromFileTimeUtc(us * 10)); }
        catch { return null; }
    }

    private static string? FirefoxDate(JsonElement node)
    {
        if (!node.TryGetProperty("dateAdded", out var d)) return null;
        if (!long.TryParse(d.ToString(), out var us) || us <= 0) return null;
        return TextUtil.Iso(DateTimeOffset.FromUnixTimeMilliseconds(us / 1000).UtcDateTime);
    }
}

internal static class CsvBookmarks
{
    public static List<Entry> Parse(string text, ImportResult result)
    {
        var rows = ReadRows(text);
        var entries = new List<Entry>();
        if (rows.Count == 0) return entries;
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(params string[] names)
        {
            foreach (var n in names)
            {
                var idx = header.IndexOf(n);
                if (idx >= 0) return idx;
            }
            return -1;
        }
        var cUrl = Col("url", "link", "href", "address");
        var cTitle = Col("title", "name");
        var cFolder = Col("folder", "collection", "path");
        var cTags = Col("tags", "tag", "labels");
        var cNote = Col("note", "notes", "comment");
        var cExcerpt = Col("excerpt", "description", "summary");
        var cCreated = Col("created", "date", "created_at", "added");
        if (cUrl < 0) return entries;

        for (int r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            string At(int idx) => idx >= 0 && idx < row.Count ? row[idx] : "";
            var url = At(cUrl).Trim();
            if (string.IsNullOrWhiteSpace(url)) continue;
            var e = new Entry
            {
                Url = url,
                Title = At(cTitle),
                Note = At(cNote),
                Excerpt = At(cExcerpt),
                Tags = TextUtil.SplitTags(At(cTags)),
                Source = "csv"
            };
            var folder = At(cFolder);
            if (!string.IsNullOrWhiteSpace(folder)) e.Folder = folder.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
            var created = At(cCreated).Trim();
            if (long.TryParse(created, out var unix) && unix > 100000)
                e.CreatedAt = TextUtil.Iso(DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime);
            else if (DateTime.TryParse(created, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                e.CreatedAt = TextUtil.Iso(dt);
            entries.Add(e);
        }
        return entries;
    }

    public static List<List<string>> ReadRows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        char delim = DetectDelimiter(text);
        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else sb.Append(ch);
            }
            else if (ch == '"') inQuotes = true;
            else if (ch == delim) { row.Add(sb.ToString()); sb.Clear(); }
            else if (ch == '\n')
            {
                row.Add(sb.ToString()); sb.Clear();
                rows.Add(row); row = new List<string>();
            }
            else if (ch == '\r') { }
            else sb.Append(ch);
        }
        if (sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); rows.Add(row); }
        return rows;
    }

    private static char DetectDelimiter(string text)
    {
        var firstLine = text.Split('\n').FirstOrDefault() ?? "";
        int commas = firstLine.Count(c => c == ',');
        int semis = firstLine.Count(c => c == ';');
        int tabs = firstLine.Count(c => c == '\t');
        if (tabs > commas && tabs > semis) return '\t';
        if (semis > commas) return ';';
        return ',';
    }
}

internal static class TxtList
{
    public static List<Entry> Parse(string text, ImportResult result)
    {
        var list = new List<Entry>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            if (!UrlUtil.TryParse(line, out _)) continue;
            list.Add(new Entry { Url = line, Title = UrlUtil.TitleFromUrl(line), Source = "txt" });
        }
        return list;
    }
}

public static class Exporter
{
    public static string ToNetscapeHtml(Store store, string filePath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
        sb.AppendLine("<!-- This is an automatically generated file. It will be read and overwritten. -->");
        sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
        sb.AppendLine("<TITLE>Bookmarks</TITLE>");
        sb.AppendLine("<H1>Bookmarks</H1>");
        sb.AppendLine("<DL><p>");
        var tree = store.CollectionTree();
        var all = store.Search(new SearchRequest { Scope = "all", Limit = 1_000_000 }, out _);
        var unsorted = all.Where(b => b.CollectionId == null).ToList();
        foreach (var c in tree) WriteCollection(sb, store, c, 1);
        foreach (var b in unsorted) WriteItem(sb, b, 1);
        sb.AppendLine("</DL><p>");
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
        return filePath;
    }

    private static void WriteCollection(StringBuilder sb, Store store, Collection c, int depth)
    {
        var pad = new string(' ', depth * 4);
        sb.AppendLine($"{pad}<DT><H3 ADD_DATE=\"{(int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\">{Esc(c.Title)}</H3>");
        sb.AppendLine($"{pad}<DL><p>");
        var items = store.Search(new SearchRequest { CollectionId = c.Id, IncludeChildren = false, Scope = "all", Limit = 1_000_000 }, out _);
        foreach (var b in items) WriteItem(sb, b, depth + 1);
        foreach (var child in c.Children) WriteCollection(sb, store, child, depth + 1);
        sb.AppendLine($"{pad}</DL><p>");
    }

    private static void WriteItem(StringBuilder sb, Bookmark b, int depth)
    {
        var pad = new string(' ', depth * 4);
        var created = TextUtil.ParseIso(b.CreatedAt);
        var unix = new DateTimeOffset(created).ToUnixTimeSeconds();
        var tags = b.Tags.Count > 0 ? $" TAGS=\"{Esc(string.Join(',', b.Tags))}\"" : "";
        sb.AppendLine($"{pad}<DT><A HREF=\"{Esc(b.Url)}\" ADD_DATE=\"{unix}\"{tags}>{Esc(b.Title)}</A>");
    }

    private static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");

    public static string ToChromeJson(Store store, string filePath)
    {
        using var fs = File.Create(filePath);
        using var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        w.WriteObject("roots", () =>
        {
            w.WriteObject("bookmark_bar", () =>
            {
                w.WriteString("type", "folder");
                w.WriteString("name", "Bookmarks bar");
                w.WriteArray("children", () =>
                {
                    foreach (var c in store.CollectionTree()) WriteFolder(w, store, c);
                    foreach (var b in store.Search(new SearchRequest { Scope = "unsorted", Limit = 1_000_000 }, out _)) WriteUrl(w, b);
                });
            });
            w.WriteObject("other", () => { w.WriteString("type", "folder"); w.WriteString("name", "Other bookmarks"); w.WriteArray("children", () => { }); });
        });
        w.WriteEndObject();
        return filePath;
    }

    private static void WriteFolder(Utf8JsonWriter w, Store store, Collection c)
    {
        w.WriteStartObject();
        w.WriteString("type", "folder");
        w.WriteString("name", c.Title);
        w.WriteArray("children", () =>
        {
            foreach (var b in store.Search(new SearchRequest { CollectionId = c.Id, IncludeChildren = false, Scope = "all", Limit = 1_000_000 }, out _)) WriteUrl(w, b);
            foreach (var k in c.Children) WriteFolder(w, store, k);
        });
        w.WriteEndObject();
    }

    private static void WriteUrl(Utf8JsonWriter w, Bookmark b)
    {
        w.WriteStartObject();
        w.WriteString("type", "url");
        w.WriteString("name", b.Title);
        w.WriteString("url", b.Url);
        var created = new DateTimeOffset(TextUtil.ParseIso(b.CreatedAt));
        w.WriteString("date_added", (created.UtcDateTime.ToFileTimeUtc() * 10).ToString(CultureInfo.InvariantCulture));
        w.WriteEndObject();
    }

    public static string ToCsv(Store store, string filePath)
    {
        var items = store.Search(new SearchRequest { Scope = "all", Limit = 1_000_000 }, out _);
        var sb = new StringBuilder();
        sb.AppendLine("folder,url,title,note,tags,created,excerpt");
        foreach (var b in items)
        {
            var created = new DateTimeOffset(TextUtil.ParseIso(b.CreatedAt)).ToUnixTimeSeconds();
            sb.AppendLine(string.Join(",",
                Q(b.CollectionTitle), Q(b.Url), Q(b.Title), Q(b.Note), Q(string.Join(", ", b.Tags)),
                created.ToString(CultureInfo.InvariantCulture), Q(b.Excerpt)));
        }
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
        return filePath;
    }

    private static string Q(string s)
    {
        s ??= "";
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    public static string ToTxt(Store store, string filePath)
    {
        var items = store.Search(new SearchRequest { Scope = "all", Limit = 1_000_000 }, out _);
        File.WriteAllLines(filePath, items.Select(i => i.Url), new UTF8Encoding(false));
        return filePath;
    }

    public static string ToBackupZip(Store store, string filePath, string dataDir)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "kanz-backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        ToCsv(store, Path.Combine(tmp, "bookmarks.csv"));
        ToNetscapeHtml(store, Path.Combine(tmp, "bookmarks.html"));
        ToChromeJson(store, Path.Combine(tmp, "bookmarks-chrome.json"));
        var items = store.Search(new SearchRequest { Scope = "all", Limit = 1_000_000 }, out _);
        var json = JsonSerializer.Serialize(items.Select(b => new
        {
            b.Url, b.Title, b.Excerpt, b.Note, b.CollectionTitle, b.Tags, b.CreatedAt, b.Favorite, b.Status,
            b.ThumbPath, b.ArchivePath, b.TextPath
        }), new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(tmp, "library.json"), json);
        var filesDir = Path.Combine(tmp, "files");
        Directory.CreateDirectory(filesDir);
        foreach (var dir in new[] { "thumbs", "archive", "snapshots" })
        {
            var src = Path.Combine(dataDir, dir);
            if (!Directory.Exists(src)) continue;
            var dst = Path.Combine(filesDir, dir);
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        }
        if (File.Exists(filePath)) File.Delete(filePath);
        System.IO.Compression.ZipFile.CreateFromDirectory(tmp, filePath);
        Directory.Delete(tmp, true);
        return filePath;
    }
}

internal static class JsonWriterExt
{
    public static void WriteObject(this Utf8JsonWriter w, string name, Action body)
    {
        w.WriteStartObject(name);
        body();
        w.WriteEndObject();
    }

    public static void WriteArray(this Utf8JsonWriter w, string name, Action body)
    {
        w.WriteStartArray(name);
        body();
        w.WriteEndArray();
    }
}
