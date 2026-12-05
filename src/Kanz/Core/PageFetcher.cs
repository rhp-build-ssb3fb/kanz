using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Kanz.Core;

public sealed class PageInfo
{
    public string Url { get; set; } = "";
    public string FinalUrl { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string SiteName { get; set; } = "";
    public string Text { get; set; } = "";
    public string Html { get; set; } = "";
    public List<string> Images { get; set; } = new();
    public string Favicon { get; set; } = "";
}

public sealed class PageFetcher : IDisposable
{
    private readonly HttpClient _http;

    public PageFetcher()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 8
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 Kanz/1.0");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept",
            "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "ar,en;q=0.9");
    }

    public async Task<PageInfo?> FetchAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct);
            var info = new PageInfo { Url = url, FinalUrl = resp.RequestMessage?.RequestUri?.ToString() ?? url };
            var media = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (!resp.IsSuccessStatusCode) return info;
            if (media.Contains("pdf") || media.Contains("image") || media.Contains("octet"))
            {
                info.Title = UrlUtil.TitleFromUrl(url);
                return info;
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length > 4_000_000) bytes = bytes.Take(4_000_000).ToArray();
            var html = Decode(bytes, resp.Content.Headers.ContentType?.CharSet);
            info.Html = html;
            Parse(html, info);
            return info;
        }
        catch
        {
            return null;
        }
    }

    private static string Decode(byte[] bytes, string? charset)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(charset))
            {
                var enc = Encoding.GetEncoding(charset.Trim('"'));
                return enc.GetString(bytes);
            }
        }
        catch { }
        return new UTF8Encoding(false, false).GetString(bytes);
    }

    private static readonly Regex MetaTag = new(@"<meta\s+[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LinkTag = new(@"<link\s+[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ImgTag = new(@"<img\s+[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Attr = new(@"([A-Za-z:_-]+)\s*=\s*(""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.Compiled);

    private static Dictionary<string, string> Attrs(string tag)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Attr.Matches(tag))
        {
            var v = m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Success ? m.Groups[4].Value : m.Groups[5].Value;
            d[m.Groups[1].Value] = WebUtility.HtmlDecode(v);
        }
        return d;
    }

    public static void Parse(string html, PageInfo info)
    {
        var baseUri = Uri.TryCreate(info.FinalUrl, UriKind.Absolute, out var bu) ? bu : null;

        string Abs(string? src)
        {
            if (string.IsNullOrWhiteSpace(src)) return "";
            if (src.StartsWith("data:")) return "";
            if (Uri.TryCreate(src, UriKind.Absolute, out var abs)) return abs.ToString();
            if (baseUri != null && Uri.TryCreate(baseUri, src, out var rel)) return rel.ToString();
            return "";
        }

        var titleMatch = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (titleMatch.Success) info.Title = Netscape.Strip(titleMatch.Groups[1].Value);

        var images = new List<string>();
        foreach (Match m in MetaTag.Matches(html))
        {
            var a = Attrs(m.Value);
            var key = (a.GetValueOrDefault("property") ?? a.GetValueOrDefault("name") ?? "").ToLowerInvariant();
            var content = a.GetValueOrDefault("content") ?? "";
            switch (key)
            {
                case "og:title":
                    if (string.IsNullOrWhiteSpace(info.Title)) info.Title = content;
                    break;
                case "og:description":
                case "description":
                case "twitter:description":
                    if (string.IsNullOrWhiteSpace(info.Description)) info.Description = content;
                    break;
                case "og:site_name":
                    info.SiteName = content;
                    break;
                case "og:image":
                case "og:image:url":
                case "og:image:secure_url":
                case "twitter:image":
                case "twitter:image:src":
                    var u = Abs(content);
                    if (u.Length > 0) images.Insert(0, u);
                    break;
            }
        }

        foreach (Match m in LinkTag.Matches(html))
        {
            var a = Attrs(m.Value);
            var rel = (a.GetValueOrDefault("rel") ?? "").ToLowerInvariant();
            if ((rel.Contains("icon") || rel == "shortcut icon") && info.Favicon.Length == 0)
            {
                var href = Abs(a.GetValueOrDefault("href"));
                if (href.Length > 0) info.Favicon = href;
            }
            if (rel.Contains("image_src"))
            {
                var href = Abs(a.GetValueOrDefault("href"));
                if (href.Length > 0) images.Add(href);
            }
        }

        foreach (Match m in ImgTag.Matches(html))
        {
            var a = Attrs(m.Value);
            var src = Abs(a.GetValueOrDefault("src"));
            if (src.Length == 0) src = Abs(a.GetValueOrDefault("data-src"));
            if (src.Length == 0 || src.StartsWith("data:")) continue;
            var w = a.GetValueOrDefault("width") ?? "";
            if (w.Length > 0 && int.TryParse(w, out var wi) && wi > 0 && wi < 120) continue;
            if (Regex.IsMatch(src, "(sprite|icon|logo-?small|pixel|blank|spacer|avatar_default)", RegexOptions.IgnoreCase)) continue;
            if (images.Count < 14 && !images.Contains(src)) images.Add(src);
        }
        info.Images = images.Distinct().Take(14).ToList();

        if (info.Favicon.Length == 0 && baseUri != null)
            info.Favicon = baseUri.Scheme + "://" + baseUri.Host + "/favicon.ico";

        info.Text = ExtractText(html);
        if (string.IsNullOrWhiteSpace(info.Title)) info.Title = UrlUtil.TitleFromUrl(info.FinalUrl);
        if (string.IsNullOrWhiteSpace(info.Description)) info.Description = TextUtil.Excerpt(info.Text, 200);
    }

    private static readonly Regex DropBlocks = new(
        @"<(script|style|noscript|svg|header|footer|nav|aside|form|iframe|template)\b[^>]*>.*?</\1>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    public static string ExtractText(string html)
    {
        var s = DropBlocks.Replace(html, " ");
        s = Regex.Replace(s, @"<!--.*?-->", " ", RegexOptions.Singleline);
        s = Regex.Replace(s, @"</(p|div|h1|h2|h3|h4|h5|h6|li|tr|section|article|blockquote)>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<(br|hr)\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<[^>]+>", " ");
        s = WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, "[ \t\u00A0]+", " ");
        s = Regex.Replace(s, @"\n\s*\n+", "\n\n");
        return s.Trim();
    }

    public async Task<byte[]?> DownloadImageAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var media = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (!media.StartsWith("image/")) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            return bytes.Length is > 512 and < 12_000_000 ? bytes : null;
        }
        catch { return null; }
    }

    public async Task<(int status, string detail)> ProbeAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            return ((int)resp.StatusCode, resp.RequestMessage?.RequestUri?.ToString() ?? url);
        }
        catch (Exception ex)
        {
            return (0, ex.GetType().Name);
        }
    }

    public void Dispose() => _http.Dispose();
}
