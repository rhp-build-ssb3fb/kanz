using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Kanz.UI;

public sealed record ThemeDef(
    string Key, string Ar, string En, bool IsDark,
    string Bg, string Surface, string SurfaceAlt, string Line, string Ink, string Muted,
    string Accent, string AccentSoft, string OnAccent, string ChipBg, string Warn, string Danger);

/// <summary>Five distinct themes. First launch is dark.</summary>
public static class Theming
{
    public static readonly ThemeDef[] All =
    {
        new("dark", "داكن", "Dark", true,
            "#11161B", "#1A2129", "#151B22", "#2A333D", "#E9EEF4", "#93A0AE",
            "#3FD3BF", "#14312F", "#08221F", "#232C36", "#F0A868", "#F97066"),

        new("light", "فاتح", "Light", false,
            "#F4F6F9", "#FFFFFF", "#EDF1F6", "#DCE2EA", "#111827", "#6B7280",
            "#2563EB", "#E4EDFF", "#FFFFFF", "#EFF3F8", "#B45309", "#B42318"),

        new("paper", "ورقي", "Paper", false,
            "#F2E7D3", "#FCF6EA", "#EFE2CB", "#DAC8A9", "#2B2118", "#7B6A54",
            "#9A5B25", "#F0DCC0", "#FFF8EC", "#E9DBC2", "#A85410", "#A32B1B"),

        new("contrast", "تباين عالٍ", "High contrast", true,
            "#000000", "#000000", "#0B0B0B", "#FFFFFF", "#FFFFFF", "#E8E8E8",
            "#FFD400", "#2A2200", "#000000", "#141414", "#FFD400", "#FF6B6B"),

        new("nile", "النيل", "Nile", true,
            "#0B1F24", "#123037", "#0E272D", "#1E4650", "#E8F5F2", "#8FB3B0",
            "#F2C46B", "#1B3A3B", "#171207", "#16363C", "#F2C46B", "#FF8A7A"),
    };

    private static readonly Dictionary<string, ThemeVariant> Variants = new()
    {
        ["dark"] = new ThemeVariant("Dark", ThemeVariant.Dark),
        ["light"] = ThemeVariant.Light,
        ["paper"] = new ThemeVariant("Paper", ThemeVariant.Light),
        ["contrast"] = new ThemeVariant("Contrast", ThemeVariant.Dark),
        ["nile"] = new ThemeVariant("Nile", ThemeVariant.Dark),
    };

    private static ResourceDictionary? _current;

    public static ThemeDef Find(string key) => All.FirstOrDefault(t => t.Key == key) ?? All[0];

    public static void Apply(string key)
    {
        var t = Find(key);
        var app = Application.Current;
        if (app is null) return;

        var d = new ResourceDictionary();
        void Brush(string k, string hex) => d[k] = new SolidColorBrush(Color.Parse(hex));
        Brush("Bg", t.Bg); Brush("Surface", t.Surface); Brush("SurfaceAlt", t.SurfaceAlt);
        Brush("Line", t.Line); Brush("Ink", t.Ink); Brush("Muted", t.Muted);
        Brush("Accent", t.Accent); Brush("AccentSoft", t.AccentSoft); Brush("OnAccent", t.OnAccent);
        Brush("ChipBg", t.ChipBg);
        Brush("Warn", t.Warn); Brush("Danger", t.Danger);

        var variant = t.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;

        var merged = app.Resources.MergedDictionaries;
        if (_current is not null) merged.Remove(_current);
        merged.Insert(0, d);
        _current = d;

        app.RequestedThemeVariant = variant;


        // A dictionary swap does not mark every control dirty (the top bar kept its old brush),
        // so ask each window to repaint.
        if (app.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desk)
        {
            foreach (var w in desk.Windows)
            {
                try { w.InvalidateMeasure(); w.InvalidateVisual(); } catch { }
            }
        }
    }
}
