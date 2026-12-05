using System;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace Kanz.Core;

public static class Thumbs
{
    public const int Width = 640;
    public const int Height = 360;

    /// <summary>Crops to 16:9, resizes, encodes JPEG. Returns null when the bytes are not a usable image.</summary>
    public static byte[]? Normalize(byte[] input)
    {
        try
        {
            using var original = SKBitmap.Decode(input);
            if (original == null) return null;
            if (original.Width < 80 || original.Height < 60) return null;
            using var surface = SKSurface.Create(new SKImageInfo(Width, Height));
            var canvas = surface.Canvas;
            canvas.Clear(new SKColor(0xF1, 0xEE, 0xE8));
            var targetRatio = (float)Width / Height;
            var srcRatio = (float)original.Width / original.Height;
            SKRect src;
            if (srcRatio > targetRatio)
            {
                var w = original.Height * targetRatio;
                var x = (original.Width - w) / 2f;
                src = new SKRect(x, 0, x + w, original.Height);
            }
            else
            {
                var h = original.Width / targetRatio;
                var y = Math.Max(0, (original.Height - h) / 3f);
                src = new SKRect(0, y, original.Width, Math.Min(original.Height, y + h));
            }
            using var image = SKImage.FromBitmap(original);
            canvas.DrawImage(image, src, new SKRect(0, 0, Width, Height));
            using var snap = surface.Snapshot();
            using var data = snap.Encode(SKEncodedImageFormat.Jpeg, 84);
            return data.ToArray();
        }
        catch { return null; }
    }

    public static byte[] Placeholder(string domain, string title)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        var hash = (uint)(domain ?? "").Aggregate(17u, (acc, c) => acc * 31u + c);
        var hue = hash % 360;
        var c1 = SKColor.FromHsl(hue, 42, 34);
        var c2 = SKColor.FromHsl((hue + 26) % 360, 48, 20);
        using (var shader = SKShader.CreateLinearGradient(
                   new SKPoint(0, 0), new SKPoint(Width, Height),
                   new[] { c1, c2 }, null, SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = shader })
            canvas.DrawRect(new SKRect(0, 0, Width, Height), paint);

        var letter = string.IsNullOrWhiteSpace(domain) ? "K" : char.ToUpperInvariant(domain![0]).ToString();
        using var typeface = SKTypeface.FromFamilyName("DejaVu Sans", SKFontStyle.Bold) ?? SKTypeface.Default;
        using (var circle = new SKPaint { Color = new SKColor(255, 255, 255, 34), IsAntialias = true })
            canvas.DrawCircle(Width / 2f, Height / 2f - 18, 74, circle);
        using (var big = new SKPaint { Color = SKColors.White, TextSize = 74, IsAntialias = true, Typeface = typeface, TextAlign = SKTextAlign.Center })
            canvas.DrawText(letter, Width / 2f, Height / 2f + 10, big);
        using (var small = new SKPaint { Color = new SKColor(255, 255, 255, 205), TextSize = 24, IsAntialias = true, Typeface = typeface, TextAlign = SKTextAlign.Center })
            canvas.DrawText(Truncate(domain ?? "", 34), Width / 2f, Height - 40, small);

        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>Renders the saved readable copy into a page image, so a bookmark always has a picture even offline.</summary>
    public static byte[] PageSnapshot(string title, string domain, string url, string text)
    {
        const int W = 1000;
        const int H = 1400;
        using var surface = SKSurface.Create(new SKImageInfo(W, H));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xFB, 0xFA, 0xF7));
        using var latin = SKTypeface.FromFamilyName("DejaVu Sans") ?? SKTypeface.Default;
        using var bold = SKTypeface.FromFamilyName("DejaVu Sans", SKFontStyle.Bold) ?? latin;

        using (var bar = new SKPaint { Color = new SKColor(0x0F, 0x76, 0x6E) })
            canvas.DrawRect(new SKRect(0, 0, W, 8), bar);

        float y = 70;
        using (var chip = new SKPaint { Color = new SKColor(0xE7, 0xEF, 0xED) })
            canvas.DrawRoundRect(new SKRect(56, y - 26, 56 + 12 + domain.Length * 10, y + 10), 8, 8, chip);
        using (var small = new SKPaint { Color = new SKColor(0x0B, 0x5A, 0x55), TextSize = 20, Typeface = latin, IsAntialias = true })
            canvas.DrawText(Truncate(domain, 40), 68, y, small);

        y += 62;
        using (var head = new SKPaint { Color = new SKColor(0x14, 0x1C, 0x24), TextSize = 42, Typeface = bold, IsAntialias = true })
        {
            foreach (var line in Wrap(title, head, W - 112, 2)) { canvas.DrawText(line, 56, y, head); y += 52; }
        }

        y += 14;
        using (var rule = new SKPaint { Color = new SKColor(0xDD, 0xD6, 0xC8), StrokeWidth = 1 })
            canvas.DrawLine(56, y, W - 56, y, rule);
        y += 44;

        using (var body = new SKPaint { Color = new SKColor(0x2B, 0x33, 0x3B), TextSize = 26, Typeface = latin, IsAntialias = true })
        {
            foreach (var para in (text ?? "").Split('\n'))
            {
                if (y > H - 90) break;
                foreach (var line in Wrap(para, body, W - 112, 40))
                {
                    canvas.DrawText(line, 56, y, body);
                    y += 38;
                    if (y > H - 90) break;
                }
                y += 12;
            }
        }

        using (var foot = new SKPaint { Color = new SKColor(0x8A, 0x8F, 0x96), TextSize = 18, Typeface = latin })
            canvas.DrawText(Truncate(url, 90), 56, H - 40, foot);

        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Png, 88);
        return data.ToArray();
    }

    private static System.Collections.Generic.IEnumerable<string> Wrap(string text, SKPaint paint, float maxWidth, int maxLines)
    {
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var line = "";
        int lines = 0;
        foreach (var w in words)
        {
            var candidate = line.Length == 0 ? w : line + " " + w;
            if (paint.MeasureText(candidate) > maxWidth)
            {
                if (line.Length > 0) { yield return line; lines++; }
                line = w;
                if (lines >= maxLines - 1) break;
            }
            else line = candidate;
        }
        if (line.Length > 0 && lines < maxLines) yield return line;
    }
}
