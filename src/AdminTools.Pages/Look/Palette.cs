using System.IO;
using System.Text.RegularExpressions;
using System.Windows;

namespace AdminTools.Pages.Look;

/// <summary>Roda's look for the pages: Metal Light or Dark colours, Roda's buttons and inputs, and the pages' own styles.</summary>
public static class Palette
{
    /// <summary>Puts the look into a control's resources. Called before the control's markup is loaded, so the markup finds the keys.</summary>
    public static void Apply(ResourceDictionary into, bool dark)
    {
        foreach (var file in new[] { dark ? "Dark" : "MetalLight", "Buttons", "Inputs", "Page" })
            into.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/AdminTools.Pages;component/Look/{file}.xaml", UriKind.Relative) });
    }

    // Roda's light themes (Roda.Common/ThemeNames.cs, read 24 Dec 2026), and Light's old saved name, which Roda still writes.
    private static readonly HashSet<string> LightThemes = new(["Light", "Ianitor Light", "Metal Light", "Wood Light"], StringComparer.OrdinalIgnoreCase);

    /// <summary>True when Roda's chosen theme is a dark one. Roda keeps its theme's name as "Theme" in its settings.json; no Roda,
    /// no file or no name means Roda's own default, Dark. This Spoke has two looks: Metal Light for Roda's light themes, Dark for
    /// every other (Metal Dark, Glass, Wood Dark and the rest).</summary>
    public static bool RodaIsDark()
    {
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda", "settings.json");
        return File.Exists(file) ? IsDark(ThemeFromJson(File.ReadAllText(file))) : true;
    }

    internal static bool IsDark(string? savedThemeName) => !LightThemes.Contains((savedThemeName ?? "").Trim());

    /// <summary>The "Theme" value in a settings.json text, or null.</summary>
    internal static string? ThemeFromJson(string json)
    {
        var match = Regex.Match(json, "\"Theme\"\\s*:\\s*\"([^\"]*)\"");
        return match.Success ? match.Groups[1].Value : null;
    }
}
