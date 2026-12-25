using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Aedilis.Pages;

/// <summary>Windows' own tools, one click from every page: for what a page does not do.
/// They start as they would from the Start menu, and ask for their own rights where they need them.</summary>
public static class WindowsTools
{
    public const string Services = "services.msc";
    public const string EventViewer = "eventvwr.msc";
    public const string TaskScheduler = "taskschd.msc";
    public const string DeviceManager = "devmgmt.msc";
    public const string RegistryEditor = "regedit.exe";

    /// <summary>The tool's full path. By its name alone, Windows could find a program that someone has planted in a folder of the user's
    /// own, and a tool such as regedit.exe asks for administrator rights.</summary>
    internal static string PathOf(string file) => Path.Combine(
        file == RegistryEditor ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : Environment.SystemDirectory, file);

    public static void Open(string file)
    {
        try
        {
            Process.Start(new ProcessStartInfo(PathOf(file)) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            // the user answered No to Windows' own question, or policy blocks the tool: Windows has said so, and nothing else is left to do
        }
    }
}
