using System.Runtime.InteropServices;
using System.Windows;
using Aedilis.Engine;
using Aedilis.Pages;
using Aedilis.Pages.Look;
using Roda.Common;

namespace Aedilis;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [STAThread]
    private static int Main(string[] args)
    {
        var options = StartOptions.Parse(args);
        using var single = new SingleInstance("Spoke-Aedilis");
        if (!single.IsFirst)
        {
            AllowSetForegroundWindow(-1);   // ASFW_ANY: the click that started this program lets the first one come to the front
            if (single.Send(StartOptions.NameOf(options.Page))) return 0;
            // the first one does not answer, or its window is stuck: a window of its own is better than a click that opens nothing
        }

        if (options.SettingsFile != null) Palette.SettingsFile = options.SettingsFile;
        Texts.Language = Palette.RodaLanguage ?? Texts.Language;
        if (single.IsFirst)
        {
            EventsPage.DeleteLeftoverCopies(EventsPage.DefaultCopyFolder);
            TasksPage.DeleteLeftoverCopies(EventsPage.DefaultCopyFolder);
            EventsPage.DeleteLeftoverStagingFolders();
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        RodaErrors.Catch(app, "Aedilis", Texts.Language == "nb");
        SpokeSettings.Default = new(System.IO.Path.Combine(RodaSettings.ProgramFolder("Aedilis", SpokeSettings.WindowsFolder), SpokeSettings.FileName));
        var window = new MainWindow(Palette.IsDark, options.Page);
        WindowPlace.Remember(window, "Aedilis");
        RodaAbout.AddTo(window, "Aedilis", "ae·di·lis", Texts.Say(Phrase.AboutOrigin), Texts.Say(Phrase.AboutMeaning), Texts.Say(Phrase.AboutWhat), null, Texts.Language == "nb",
            (Texts.Say(Phrase.AboutBuiltWith), null), (".NET 10", "https://dotnet.microsoft.com/"), (Texts.Say(Phrase.AboutAnd), null), ("WPF", "https://github.com/dotnet/wpf"), (".", null));
        single.Listen(name => app.Dispatcher.Invoke(() => window.Bring(StartOptions.PageNamed(name))));
        return app.Run(window);
    }
}
