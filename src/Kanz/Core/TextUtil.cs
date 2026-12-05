using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Kanz.Core;

public static class TextUtil
{
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex TagChars = new(@"[\r\n\t]+", RegexOptions.Compiled);

    /// <summary>Arabic-aware fold: diacritics, tatweel, alef/ya/ta-marbuta variants, latin case and accents.</summary>
    public static string Fold(string? input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input.Normalize(NormalizationForm.FormD))
        {
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            var c = ch;
            switch (c)
            {
                case '\u0640': continue;                       // tatweel
                case '\u0623': case '\u0625': case '\u0622': case '\u0671': c = '\u0627'; break; // alef forms
                case '\u0649': c = '\u064A'; break;            // alef maqsura
                case '\u0626': c = '\u064A'; break;            // ya hamza
                case '\u0624': c = '\u0648'; break;            // waw hamza
                case '\u0629': c = '\u0647'; break;            // ta marbuta
                case '\u06CC': c = '\u064A'; break;            // farsi yeh
                case '\u0643': break;                          // keep kaf
            }
            if (c >= 'A' && c <= 'Z') c = (char)(c + 32);
            if (c == '\u064B' || c == '\u064C' || c == '\u064D' || c == '\u064E' ||
                c == '\u064F' || c == '\u0650' || c == '\u0651' || c == '\u0652' || c == '\u0670') continue;
            sb.Append(c);
        }
        var s = Spaces.Replace(sb.ToString().Normalize(NormalizationForm.FormC), " ").Trim();
        return s;
    }

    public static string Clean(string? s) => Spaces.Replace(TagChars.Replace(s ?? "", " "), " ").Trim();

    public static string Excerpt(string? body, int max = 220)
    {
        var t = Clean(body);
        if (t.Length <= max) return t;
        var cut = t.LastIndexOf(' ', Math.Min(max, t.Length - 1));
        if (cut < max / 2) cut = max;
        return t[..cut].TrimEnd(' ', ',', '.', '،') + "…";
    }

    public static int WordCount(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        return s.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    /// <summary>Builds an FTS5 MATCH expression: every token AND-ed, last token prefix-matched for as-you-type search.</summary>
    public static string FtsQuery(string? text)
    {
        var folded = Fold(text);
        if (folded.Length == 0) return "";
        var tokens = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                           .Select(t => t.Replace("\"", ""))
                           .Where(t => t.Length > 0)
                           .ToList();
        if (tokens.Count == 0) return "";
        var parts = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Length == 0) continue;
            var quoted = "\"" + t + "\"";
            parts.Add(i == tokens.Count - 1 && tokens.Count > 0 ? quoted + "*" : quoted);
        }
        return string.Join(" AND ", parts);
    }

    public static List<string> SplitTags(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
        return raw.Split(new[] { ',', '،', ';', '|' }, StringSplitOptions.RemoveEmptyEntries)
                  .Select(t => Clean(t).Trim('#'))
                  .Where(t => t.Length > 0)
                  .Distinct(StringComparer.OrdinalIgnoreCase)
                  .ToList();
    }

    public static string Iso(DateTime dt) => dt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
    public static DateTime ParseIso(string? s) =>
        DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt)
            ? dt : DateTime.UnixEpoch;
}
