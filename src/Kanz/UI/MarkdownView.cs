using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Kanz.Core;

namespace Kanz.UI;

/// <summary>Renders a Markdown note as Avalonia text: headings, bullets, bold, italic, code, links.</summary>
public static class MarkdownView
{
    public static Control Build(string? markdown, double fontSize = 13, bool rtl = false)
    {
        var host = new StackPanel { Spacing = 6 };
        foreach (var block in Markdown.Parse(markdown))
        {
            var tb = new SelectableTextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = block.Kind == "h" ? fontSize + 1.5 : fontSize,
                FontWeight = block.Kind == "h" ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = Dlg.Brush(block.Kind == "quote" ? "Muted" : "Ink"),
                LineHeight = Math.Round(fontSize * 1.7, 1),
                FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            };

            if (block.Kind == "li")
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("18,*") };
                row.Children.Add(new TextBlock { Text = "•", Foreground = Dlg.Brush("Muted"), FontSize = fontSize });
                Grid.SetColumn(tb, 1);
                row.Children.Add(tb);
                Fill(tb, block.Text, fontSize);
                host.Children.Add(row);
                continue;
            }

            Fill(tb, block.Text, fontSize);
            host.Children.Add(tb);
        }
        return host;
    }

    private static void Fill(SelectableTextBlock tb, string text, double fontSize)
    {
        foreach (var (run, bold, italic, code, link) in Markdown.Inline(text))
        {
            var r = new Run(run)
            {
                FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
                FontStyle = italic ? FontStyle.Italic : FontStyle.Normal,
                FontFamily = code ? new FontFamily("Consolas, DejaVu Sans Mono") : FontFamily.Default,
                Foreground = code ? Dlg.Brush("Accent") : link != null ? Dlg.Brush("Accent") : Dlg.Brush("Ink"),
                FontSize = code ? fontSize - 1 : fontSize,
            };
            tb.Inlines?.Add(r);
        }
    }
}
