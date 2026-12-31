using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace Aedilis.Pages.Look;

/// <summary>Roda's look for the pages: Metal Light or Dark colours, Roda's buttons and inputs, and the pages' own styles.</summary>
public static class Palette
{
    /// <summary>Puts the look into a control's resources. Called before the control's markup is loaded, so the markup finds the keys.</summary>
    public static void Apply(ResourceDictionary into, bool dark)
    {
        foreach (var file in new[] { dark ? "Dark" : "MetalLight", "../Roda-Look/Buttons", "../Roda-Look/Inputs", "Page" })
            into.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/Aedilis.Pages;component/Look/{file}.xaml", UriKind.Relative) });
    }

    // Roda's light themes (Roda.Common/ThemeNames.cs, read 24 Dec 2026), and Light's old saved name, which Roda still writes.
    private static readonly HashSet<string> LightThemes = new(["Light", "Ianitor Light", "Metal Light", "Wood Light"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Roda's settings file. Roda says where it is when it starts this Spoke (an installed Roda keeps it in its Home folder);
    /// started alone, the Spoke looks where a Roda without a Home folder keeps it.</summary>
    public static string SettingsFile { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda", "settings.json");

    /// <summary>True when Roda's chosen theme is a dark one. Roda keeps its theme's name as "Theme" in its settings.json; no name
    /// means Roda's own default, Dark. Without Roda's file, Windows' own choice for programs counts. This Spoke has two looks: Metal Light for Roda's light themes, Dark for
    /// every other (Metal Dark, Glass, Wood Dark and the rest).</summary>
    public static bool IsDark() => SettingsText() is { } json ? IsDark(ThemeFromJson(json)) : WindowsIsDark();

    internal static bool WindowsIsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    /// <summary>"nb" when Roda's language is Norwegian (Roda's "Language" is nb_NO) and "en" for any other language of Roda, which
    /// starts in English; null when there is no settings file to follow, and the Spoke follows Windows' own language.</summary>
    public static string? RodaLanguage() => SettingsText() is { } json ? (ValueOf(json, "Language") == "nb_NO" ? "nb" : "en") : null;

    private static string? SettingsText()
    {
        try
        {
            return File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)   // Roda has it open for writing: as if it were not there
        {
            return null;
        }
    }

    internal static bool IsDark(string? savedThemeName) => !LightThemes.Contains((savedThemeName ?? "").Trim());

    /// <summary>The "Theme" value in a settings.json text, or null.</summary>
    internal static string? ThemeFromJson(string json) => ValueOf(json, "Theme");

    private static string? ValueOf(string json, string key)
    {
        var match = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
        return match.Success ? match.Groups[1].Value : null;
    }
}
