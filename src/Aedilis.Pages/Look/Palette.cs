using System.Windows;
using Roda.Common;

namespace Aedilis.Pages.Look;

/// <summary>Roda's look for the pages: Metal Light or Dark colours, Roda's buttons, fields and scroll bar, and the pages' own styles.</summary>
public static class Palette
{
    /// <summary>Puts the look into a control's resources. Called before the control's markup is loaded, so the markup finds the keys.</summary>
    public static void Apply(ResourceDictionary into, bool dark)
    {
        into.MergedDictionaries.Add(RodaSettings.Colours(dark));
        foreach (var file in new[] { "Roda-Look/Window", "Roda-Look/Inputs", "Roda-Look/ScrollBar", "Look/Page" })
            into.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/Aedilis.Pages;component/{file}.xaml", UriKind.Relative) });
        if (Texts.Language == "nb") WindowFrame.InNorwegian(into);
    }

    /// <summary>Roda's settings file, when Roda says where it is as it starts this Spoke.</summary>
    public static string? SettingsFile { set => RodaSettings.SettingsFile = value; }

    public static bool IsDark => RodaSettings.IsDark;

    /// <summary>"nb" when Roda's language is Norwegian and "en" for any other language of Roda, which starts in English; null when
    /// there is no settings file to follow, and the Spoke follows Windows' own language.</summary>
    public static string? RodaLanguage => RodaSettings.Saved("Language") is { } language ? (language == "nb_NO" ? "nb" : "en") : null;
}
