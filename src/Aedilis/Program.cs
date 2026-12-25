using System.Runtime.InteropServices;
using System.Windows;
using Aedilis.Engine;
using Aedilis.Pages;
using Aedilis.Pages.Look;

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
            return single.Send(StartOptions.NameOf(options.Page)) ? 0 : 1;
        }

        if (options.SettingsFile != null) Palette.SettingsFile = options.SettingsFile;
        Texts.Language = Palette.RodaLanguage() ?? Texts.Language;
        EventsPage.DeleteLeftoverCopies(EventsPage.DefaultCopyFolder);
        TasksPage.DeleteLeftoverCopies(EventsPage.DefaultCopyFolder);
        EventsPage.DeleteLeftoverStagingFolders();

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = new MainWindow(Palette.RodaIsDark(), options.Page);
        single.Listen(name => app.Dispatcher.InvokeAsync(() => window.Bring(StartOptions.PageNamed(name))));
        return app.Run(window);
    }
}
