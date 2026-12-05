using System;
using System.Collections.Generic;
using System.Text;

namespace Kanz.Core;

/// <summary>Tiny Markdown reader: headings, bullets, bold, italic, code and links.</summary>
public static class Markdown
{
    public sealed record Block(string Kind, string Text); // h | p | li | quote | code

    public static List<Block> Parse(string? text)
    {
        var blocks = new List<Block>();
        if (string.IsNullOrWhiteSpace(text)) return blocks;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var para = new StringBuilder();

        void Flush()
        {
            if (para.Length == 0) return;
            blocks.Add(new Block("p", para.ToString().Trim()));
            para.Clear();
        }

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            var t = line.TrimStart();
            if (t.Length == 0) { Flush(); continue; }
            if (t.StartsWith("### ")) { Flush(); blocks.Add(new Block("h", t[4..])); continue; }
            if (t.StartsWith("## ")) { Flush(); blocks.Add(new Block("h", t[3..])); continue; }
            if (t.StartsWith("# ")) { Flush(); blocks.Add(new Block("h", t[2..])); continue; }
            if (t.StartsWith("> ")) { Flush(); blocks.Add(new Block("quote", t[2..])); continue; }
            if (t.StartsWith("- ") || t.StartsWith("* ") || t.StartsWith("• "))
            {
                Flush();
                blocks.Add(new Block("li", t[2..]));
                continue;
            }
            if (t.StartsWith("```")) { Flush(); continue; }
            if (para.Length > 0) para.Append(' ');
            para.Append(t);
        }
        Flush();
        return blocks;
    }

    /// <summary>Inline runs: (text, bold, italic, code, link).</summary>
    public static List<(string Text, bool Bold, bool Italic, bool Code, string? Link)> Inline(string line)
    {
        var runs = new List<(string, bool, bool, bool, string?)>();
        int i = 0;
        var buf = new StringBuilder();

        void FlushBuf()
        {
            if (buf.Length == 0) return;
            runs.Add((buf.ToString(), false, false, false, null));
            buf.Clear();
        }

        while (i < line.Length)
        {
            if (i + 1 < line.Length && line[i] == '*' && line[i + 1] == '*')
            {
                var end = line.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i)
                {
                    FlushBuf();
                    runs.Add((line[(i + 2)..end], true, false, false, null));
                    i = end + 2;
                    continue;
                }
            }
            if (line[i] == '`')
            {
                var end = line.IndexOf('`', i + 1);
                if (end > i)
                {
                    FlushBuf();
                    runs.Add((line[(i + 1)..end], false, false, true, null));
                    i = end + 1;
                    continue;
                }
            }
            if (line[i] == '[')
            {
                var close = line.IndexOf(']', i + 1);
                if (close > i && close + 1 < line.Length && line[close + 1] == '(')
                {
                    var end = line.IndexOf(')', close + 2);
                    if (end > close)
                    {
                        FlushBuf();
                        runs.Add((line[(i + 1)..close], false, false, false, line[(close + 2)..end]));
                        i = end + 1;
                        continue;
                    }
                }
            }
            if (line[i] == '*')
            {
                var end = line.IndexOf('*', i + 1);
                if (end > i + 1)
                {
                    FlushBuf();
                    runs.Add((line[(i + 1)..end], false, true, false, null));
                    i = end + 1;
                    continue;
                }
            }
            buf.Append(line[i]);
            i++;
        }
        FlushBuf();
        return runs;
    }
}
