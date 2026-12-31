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

    [Fact]
    public void Roda_s_settings_file_gives_the_language_and_without_one_Windows_does()
    {
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "settings.json");
        try
        {
            Palette.SettingsFile = file;
            Assert.Null(Palette.RodaLanguage);   // no file: Windows' own language

            File.WriteAllText(file, "{ \"Language\": \"nb_NO\" }");
            Assert.Equal("nb", Palette.RodaLanguage);

            File.WriteAllText(file, "{ \"Language\": \"de_DE\" }");
            Assert.Equal("en", Palette.RodaLanguage);   // a language this program has no words for
            File.WriteAllText(file, "{ }");
            Assert.Equal("en", Palette.RodaLanguage);   // Roda starts in English
        }
        finally
        {
            Palette.SettingsFile = null;
        }
        Directory.Delete(folder, true);
    }
}
