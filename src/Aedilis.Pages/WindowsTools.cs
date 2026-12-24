using System.ComponentModel;
using System.Diagnostics;

namespace Aedilis.Pages;

/// <summary>Windows' own tools, one click from every page: for what a page does not do, and for the tools whose page is not built yet.
/// They start as they would from the Start menu, and ask for their own rights where they need them.</summary>
public static class WindowsTools
{
    public const string Services = "services.msc";
    public const string EventViewer = "eventvwr.msc";
    public const string TaskScheduler = "taskschd.msc";
    public const string DeviceManager = "devmgmt.msc";
    public const string RegistryEditor = "regedit.exe";

    public static void Open(string file)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            // the user answered No to Windows' own question, or policy blocks the tool: Windows has said so, and nothing else is left to do
        }
    }
}
