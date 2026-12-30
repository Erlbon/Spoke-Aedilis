using System.Text.RegularExpressions;
using Aedilis.Pages;
using Aedilis.Pages.Look;

namespace Aedilis.Tests;

public class TextsAndLookTests
{
    [Fact]
    public void Every_phrase_is_there_in_English_and_Norwegian_with_the_same_blanks_to_fill_in()
    {
        foreach (var phrase in Enum.GetValues<Phrase>())
        {
            Assert.True(Texts.Table.TryGetValue(phrase, out var text), $"{phrase} has no text");
            Assert.False(string.IsNullOrWhiteSpace(text.En), $"{phrase} has no English");
            Assert.False(string.IsNullOrWhiteSpace(text.Nb), $"{phrase} has no Norwegian");
            Assert.Equal(Blanks(text.En), Blanks(text.Nb));
        }
        Assert.Equal(Enum.GetValues<Phrase>().Length, Texts.Table.Count);   // no text left over for a phrase that is gone
    }

    private static string Blanks(string text) => string.Join(",", Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Order());

    [Theory]
    [InlineData("Metal Light", false)]
    [InlineData("Ianitor Light", false)]   // what Roda saves for its Light theme
    [InlineData("Wood Light", false)]
    [InlineData("Default", true)]          // what Roda saves for its Dark theme
    [InlineData("Metal Dark", true)]
    [InlineData("Glass", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    public void Roda_s_light_themes_get_the_light_look_and_every_other_theme_gets_Dark(string? savedName, bool dark) =>
        Assert.Equal(dark, Palette.IsDark(savedName));

    [Fact]
    public void The_theme_is_read_out_of_Roda_s_settings_file_and_a_file_without_one_gives_none()
    {
        Assert.Equal("Wood Light", Palette.ThemeFromJson("{ \"Language\": \"nb\", \"Theme\" : \"Wood Light\", \"Volume\": 3 }"));
        Assert.Null(Palette.ThemeFromJson("{ \"Language\": \"nb\" }"));
    }

    [Fact]
    public void Roda_s_settings_file_gives_the_look_and_the_language_and_a_file_Roda_holds_open_counts_as_missing()
    {
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "settings.json");
        string before = Palette.SettingsFile;
        try
        {
            Palette.SettingsFile = file;
            Assert.Equal(Palette.WindowsIsDark(), Palette.IsDark());   // no file: Windows' own look
            Assert.Null(Palette.RodaLanguage());   // no file: Windows' own language

            File.WriteAllText(file, "{ \"Language\": \"nb_NO\", \"Theme\": \"Metal Light\" }");
            Assert.False(Palette.IsDark());
            Assert.Equal("nb", Palette.RodaLanguage());

            File.WriteAllText(file, "{ \"Language\": \"de_DE\" }");
            Assert.Equal("en", Palette.RodaLanguage());   // a language this program has no words for
            File.WriteAllText(file, "{ }");
            Assert.Equal("en", Palette.RodaLanguage());   // Roda starts in English

            File.WriteAllText(file, "{ \"Theme\": \"Metal Light\" }");
            using var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);   // Roda is writing it
            Assert.Equal(Palette.WindowsIsDark(), Palette.IsDark());
            Assert.Null(Palette.RodaLanguage());
        }
        finally
        {
            Palette.SettingsFile = before;
        }
        Directory.Delete(folder, true);
    }
}
