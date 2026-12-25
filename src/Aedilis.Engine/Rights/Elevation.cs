using System.ComponentModel;
using System.Diagnostics;

namespace Aedilis.Engine.Rights;

/// <summary>Runs one script of <see cref="RightsScripts"/> in Windows' own PowerShell, with administrator rights. Windows asks its
/// own question first (a standard user is asked for an administrator's name and password), once for each script. This Spoke never
/// sees the answer and never runs any code of its own with rights.</summary>
public static class Elevation
{
    /// <summary>What Windows reports when the question is answered No.</summary>
    public const int Cancelled = 1223;

    internal static string PowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>Runs a script as the user is, with no rights and no question, for a change in the user's own part of the registry. The
    /// exit code is the script's; Windows' error number when PowerShell would not start.</summary>
    public static Task<int> RunPlainAsync(string script)
    {
        var info = new ProcessStartInfo(PowerShell, RightsScripts.CommandLine(script))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        return Task.Run(() =>
        {
            try
            {
                using var process = Process.Start(info)!;
                process.WaitForExit();
                return process.ExitCode;
            }
            catch (Win32Exception e)
            {
                return e.NativeErrorCode == 0 ? 1 : e.NativeErrorCode;
            }
        });
    }

    /// <summary>The script's exit code (0 is done, otherwise a Windows error number), or <see cref="Cancelled"/> when the question was
    /// answered No, or the error number when Windows would not start PowerShell at all.</summary>
    /// <exception cref="RightsTooBigException">The change needs a longer command line than <see cref="RightsScripts.MaxCommandLine"/>.</exception>
    public static Task<int> RunAsync(string script)
    {
        var info = new ProcessStartInfo(PowerShell, RightsScripts.CommandLine(script))
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Environment.SystemDirectory,
        };
        return Task.Run(() =>
        {
            try
            {
                using var process = Process.Start(info)!;
                process.WaitForExit();
                return process.ExitCode;
            }
            catch (Win32Exception e)   // No at Windows' question is error 1223; a program blocked by policy and the like come the same way
            {
                return e.NativeErrorCode == 0 ? 1 : e.NativeErrorCode;
            }
        });
    }
}
