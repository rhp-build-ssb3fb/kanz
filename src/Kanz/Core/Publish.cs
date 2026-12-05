using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using Kanz.UI;
using System.Text;

namespace Kanz.Core;

/// <summary>
/// Publishes one collection as a single self-contained HTML file: thumbnails are embedded
/// as data URIs, so the file opens in any browser and can be sent to anyone with no server,
/// no account and no network.
/// </summary>
public static class Publish
{
    public static string CollectionHtml(Store store, long collectionId, string filePath, bool arabic)
    {
        var title = store.Collections().FirstOrDefault(c => c.Id == collectionId)?.Title ?? "Kanz";
        var items = store.Search(new SearchRequest
        {
            CollectionId = collectionId, IncludeChildren = true, Scope = "all", Limit = 5000
        }, out _);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine($"<html lang=\"{(arabic ? "ar" : "en")}\" dir=\"{(arabic ? "rtl" : "ltr")}\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"utf-8\">");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.AppendLine($"<title>{Esc(title)}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine(@"*{box-sizing:border-box}
body{margin:0;background:#f4f6f9;color:#111827;font-family:'Segoe UI','Noto Kufi Arabic',Tahoma,sans-serif;line-height:1.6}
header{background:#11161b;color:#fff;padding:28px 32px}
header h1{margin:0 0 6px;font-size:26px}
header .meta{color:#9fb0bd;font-size:13px}
main{max-width:1180px;margin:0 auto;padding:26px 20px 60px;display:grid;gap:18px;grid-template-columns:repeat(auto-fill,minmax(280px,1fr))}
article{background:#fff;border:1px solid #dce2ea;border-radius:14px;overflow:hidden;display:flex;flex-direction:column}
article img{width:100%;height:158px;object-fit:cover;background:#e9eef5;display:block}
.body{padding:14px 16px 16px}
h2{font-size:15px;margin:0 0 6px;line-height:1.45}
h2 a{color:#111827;text-decoration:none}
h2 a:hover{text-decoration:underline}
.domain{color:#6b7280;font-size:12px;direction:ltr;text-align:start;unicode-bidi:isolate}
.excerpt{color:#4b5563;font-size:13px;margin:8px 0 0}
.tags{margin:10px 0 0;display:flex;flex-wrap:wrap;gap:6px}
.tag{background:#e4edff;color:#1d4ed8;border-radius:999px;padding:2px 9px;font-size:11.5px}
.note{margin:10px 0 0;padding:10px 12px;background:#fbf6ea;border-inline-start:3px solid #c58b2c;border-radius:8px;font-size:13px;white-space:pre-wrap}
.hl{margin:8px 0 0;padding:8px 12px;background:#fff6d9;border-radius:8px;font-size:13px;white-space:pre-wrap}
.hl .hn{display:block;color:#7a6a44;font-size:12px;margin-top:4px}
.files{margin:10px 0 0;font-size:12px;color:#4b5563}
footer{max-width:1180px;margin:0 auto;padding:0 20px 40px;color:#6b7280;font-size:12px}
@media print{body{background:#fff}article{break-inside:avoid}}");
        sb.AppendLine("</style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<header>");
        sb.AppendLine($"<h1>{Esc(title)}</h1>");
        sb.AppendLine($"<div class=\"meta\">{items.Count} {Esc(arabic ? "رابطاً" : "bookmarks")} · {DateTime.Now:yyyy-MM-dd} · Kanz</div>");
        sb.AppendLine("</header>");
        sb.AppendLine("<main>");

        foreach (var b in items)
        {
            sb.AppendLine("<article>");
            var img = DataUri(b.ThumbPath) ?? DataUri(b.ImagePath);
            if (img != null) sb.AppendLine($"<img src=\"{img}\" alt=\"\">");

            var dir = TextDirection.IsRtl(b.Title) ? "rtl" : "ltr";
            sb.AppendLine("<div class=\"body\">");
            sb.AppendLine($"<h2 dir=\"{dir}\"><a href=\"{Esc(b.Url)}\" target=\"_blank\" rel=\"noopener\">{Esc(string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title)}</a></h2>");
            sb.AppendLine($"<div class=\"domain\">{Esc(UrlUtil.DisplayDomain(b.Url))}</div>");

            if (!string.IsNullOrWhiteSpace(b.Excerpt))
                sb.AppendLine($"<p class=\"excerpt\" dir=\"{dir}\">{Esc(TextUtil.Excerpt(b.Excerpt, 160))}</p>");

            if (b.Tags.Count > 0)
            {
                sb.AppendLine("<div class=\"tags\">");
                foreach (var t in b.Tags) sb.AppendLine($"<span class=\"tag\">{Esc(t)}</span>");
                sb.AppendLine("</div>");
            }

            if (!string.IsNullOrWhiteSpace(b.Note))
            {
                var nd = TextDirection.IsRtl(b.Note) ? "rtl" : "ltr";
                sb.AppendLine($"<div class=\"note\" dir=\"{nd}\">{Esc(b.Note)}</div>");
            }

            foreach (var h in store.Highlights(b.Id))
            {
                var hd = TextDirection.IsRtl(h.Text) ? "rtl" : "ltr";
                sb.AppendLine($"<div class=\"hl\" dir=\"{hd}\">{Esc(h.Text)}");
                if (!string.IsNullOrWhiteSpace(h.Note)) sb.AppendLine($"<span class=\"hn\">{Esc(h.Note)}</span>");
                sb.AppendLine("</div>");
            }

            var files = store.Files(b.Id);
            if (files.Count > 0)
                sb.AppendLine($"<div class=\"files\">📎 {Esc(string.Join(" · ", files.Select(f => f.Name)))}</div>");

            sb.AppendLine("</div>");
            sb.AppendLine("</article>");
        }

        sb.AppendLine("</main>");
        sb.AppendLine($"<footer>{Esc(arabic ? "صفحة واحدة مكتفية بذاتها، تعمل بلا إنترنت. صُنعت بـ Kanz." : "One self-contained page. Works offline. Made with Kanz.")}</footer>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
        return filePath;
    }

    private static string? DataUri(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0 || bytes.Length > 4_000_000) return null;
            var mime = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".webp" => "image/webp",
                _ => "image/png"
            };
            return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
        }
        catch { return null; }
    }

    public static string Esc(string? s) => WebUtility.HtmlEncode(s ?? "");
}
