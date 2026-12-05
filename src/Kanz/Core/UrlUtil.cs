using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Kanz.Core;

public static class UrlUtil
{
    private static readonly HashSet<string> Tracking = new(StringComparer.OrdinalIgnoreCase)
    {
        "utm_source","utm_medium","utm_campaign","utm_term","utm_content","utm_id","utm_name",
        "fbclid","gclid","dclid","msclkid","yclid","twclid","igshid","mc_cid","mc_eid",
        "_hsenc","_hsmi","ref","ref_src","ref_url","spm","scm","vero_id","oly_anon_id","oly_enc_id",
        "wickedid","__hssc","__hstc","hsCtaTracking","mkt_tok","trk","trkCampaign"
    };

    public static bool TryParse(string raw, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim().Trim('"', '\'', '<', '>');
        if (!s.Contains("://", StringComparison.Ordinal))
        {
            if (!s.StartsWith("www.", StringComparison.OrdinalIgnoreCase) &&
                !s.Contains('.') ) return false;
            s = "https://" + s;
        }
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != "http" && u.Scheme != "https") return false;
        if (string.IsNullOrWhiteSpace(u.Host) || !u.Host.Contains('.')) return false;
        uri = u;
        return true;
    }

    public static bool IsLikelyUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (t.Length < 8 || t.Contains('\n') || t.Contains(' ')) return false;
        return TryParse(t, out _);
    }

    /// <summary>Canonical form used for de-duplication: no www, no tracking params, no fragment, no trailing slash.</summary>
    public static string Normalize(string raw)
    {
        if (!TryParse(raw, out var u))
            return (raw ?? "").Trim().ToLowerInvariant();

        var host = u.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
                var port = u.IsDefaultPort ? "" : ":" + u.Port;

        var path = u.AbsolutePath;
        if (path.Length > 1 && path.EndsWith('/')) path = path.TrimEnd('/');
        if (path == "/") path = "";

        var pairs = new List<string>();
        if (!string.IsNullOrEmpty(u.Query))
        {
            foreach (var part in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=', 2);
                var key = Uri.UnescapeDataString(kv[0]);
                if (Tracking.Contains(key)) continue;
                pairs.Add(part);
            }
            pairs.Sort(StringComparer.Ordinal);
        }
        var query = pairs.Count > 0 ? "?" + string.Join("&", pairs) : "";
        return $"{host}{port}{path}{query}";
    }

    public static string Domain(string raw)
    {
        if (!TryParse(raw, out var u)) return "";
        var h = u.Host.ToLowerInvariant();
        return h.StartsWith("www.") ? h[4..] : h;
    }

    public static string DisplayDomain(string raw)
    {
        var d = Domain(raw);
        return d;
    }

    public static string TitleFromUrl(string raw)
    {
        if (!TryParse(raw, out var u)) return raw ?? "";
        var seg = u.Segments.LastOrDefault()?.Trim('/') ?? "";
        if (string.IsNullOrWhiteSpace(seg)) seg = Domain(raw);
        seg = Uri.UnescapeDataString(seg).Replace('-', ' ').Replace('_', ' ');
        return seg.Length == 0 ? Domain(raw) : char.ToUpperInvariant(seg[0]) + seg[1..];
    }

    public static string FileNameFor(string urlNorm, string ext)
    {
        using var sha = System.Security.Cryptography.SHA1.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(urlNorm));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant() + ext;
    }
}
