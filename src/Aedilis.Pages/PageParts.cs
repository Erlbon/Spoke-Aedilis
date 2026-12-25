using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Aedilis.Pages.Look;
using Microsoft.Win32;

namespace Aedilis.Pages;

/// <summary>What the window needs from a page.</summary>
public interface IToolPage
{
    /// <summary>Reads what the page shows, the first time it is shown.</summary>
    Task LoadAsync();

    void FocusSearch();
}

/// <summary>What the pages with a list do alike.</summary>
internal static class PageParts
{
    /// <summary>In the search box, Esc empties it and Down goes to the list.</summary>
    public static void OnSearchKey(TextBox search, ListBox list, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && search.Text.Length > 0)
        {
            search.Clear();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && list.Items.Count > 0)
        {
            if (list.SelectedIndex < 0) list.SelectedIndex = 0;
            (list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    public static void Copy(string text, WaitLine status)
    {
        try
        {
            Clipboard.SetDataObject(text, true);
            status.End(Texts.Say(Phrase.Copied));
        }
        catch (COMException)   // another program holds the clipboard open
        {
            status.End(Texts.Say(Phrase.CopyFailed));
        }
    }

    /// <summary>Asks where to save; null when the user cancels.</summary>
    public static string? AskSaveFile(Phrase title, Phrase filter, string name)
    {
        var dialog = new SaveFileDialog
        {
            Title = Texts.Say(title), Filter = Texts.Say(filter), AddExtension = true, OverwritePrompt = true,
            FileName = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)),
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    /// <summary>Asks which file to open; null when the user cancels.</summary>
    public static string? AskOpenFile(Phrase title, Phrase filter)
    {
        var dialog = new OpenFileDialog { Title = Texts.Say(title), Filter = Texts.Say(filter), CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public static string? AskFolder(Phrase title)
    {
        var dialog = new OpenFolderDialog { Title = Texts.Say(title) };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public static async Task SaveAsync(string file, string text, Encoding encoding, WaitLine status)
    {
        try
        {
            await File.WriteAllTextAsync(file, text, encoding);
            status.End(Texts.Say(Phrase.SavedTo, Path.GetFileName(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.End(Texts.Say(Phrase.CouldNotSave, e.Message));
        }
    }

    /// <summary>Marks one of a row of buttons as the picked one, for the eye and for a screen reader.</summary>
    public static void Select(Button button, bool on)
    {
        button.Tag = on ? "sel" : null;
        AutomationProperties.SetItemStatus(button, on ? Texts.Say(Phrase.Selected) : "");
    }
}

/// <summary>The headings of a list as buttons: a click sorts by that column, a second click turns the order round.</summary>
internal sealed class ColumnSort
{
    private readonly Button[] _headings;
    private readonly string[] _names;

    /// <param name="changed">Called after a click.</param>
    /// <param name="headings">The headings, left to right. The list starts sorted by the first.</param>
    public ColumnSort(Action changed, params Button[] headings)
    {
        _headings = headings;
        _names = headings.Select(h => (string)h.Content).ToArray();
        for (int i = 0; i < headings.Length; i++)
        {
            int column = i;
            AutomationProperties.SetName(headings[i], _names[i]);
            headings[i].Click += (_, _) =>
            {
                Descending = Column == column && !Descending;
                Column = column;
                Mark();
                changed();
            };
        }
        Mark();
    }

    public int Column { get; private set; }

    public bool Descending { get; private set; }

    public IEnumerable<T> Apply<T, TKey>(IEnumerable<T> rows, Func<T, TKey> key, IComparer<TKey>? comparer = null) =>
        Descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);

    private void Mark()
    {
        for (int i = 0; i < _headings.Length; i++)
        {
            bool mine = i == Column;
            _headings[i].Content = mine ? _names[i] + (Descending ? " ▼" : " ▲") : _names[i];
            AutomationProperties.SetItemStatus(_headings[i], mine ? Texts.Say(Descending ? Phrase.SortedDown : Phrase.SortedUp) : "");
        }
    }
}
