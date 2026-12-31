using System.Windows;
using Aedilis.Pages;

namespace Aedilis;

/// <summary>The window: the strip of pages and the page that is shown (<see cref="ShellView"/>) and nothing else.</summary>
internal sealed class MainWindow : Window
{
    private readonly ShellView _shell;

    public MainWindow(bool dark, AedilisPage page)
    {
        Title = Texts.Say(Phrase.AppTitle);
        Width = 1120;
        Height = 780;
        MinWidth = 900;
        MinHeight = 560;
        Content = _shell = new ShellView(dark);
        Resources = _shell.Resources;
        SetResourceReference(StyleProperty, "RodaWindow");
        SetResourceReference(BackgroundProperty, "SettingsWindowBackground");
        Loaded += async (_, _) => await _shell.ShowPageAsync(page);
        Closed += (_, _) => _shell.Dispose();
    }

    /// <summary>A second program asked for a page: show it and bring the window to the front.</summary>
    public void Bring(AedilisPage page)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        _ = _shell.ShowPageAsync(page);
        Activate();
    }
}
