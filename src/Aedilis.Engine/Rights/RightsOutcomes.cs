using System.ComponentModel;

namespace Aedilis.Engine.Rights;

/// <summary>What became of a change, in the kinds the pages have words for.</summary>
public enum RightsOutcome
{
    Done,
    /// <summary>The service already was as asked (already running, already stopped): not an error.</summary>
    AlreadyInState,
    /// <summary>The question was answered No: nothing was changed, and that is not an error.</summary>
    Cancelled,
    AccessDenied,
    /// <summary>Other running services need the one to stop.</summary>
    OthersNeedIt,
    NoAnswer,
    /// <summary>Windows would not start the service because its startup type is Disabled: the page offers "Set to Manual and start".</summary>
    Disabled,
    Gone,
    /// <summary>The service is starting or stopping and takes no request yet.</summary>
    Busy,
    DependencyFailed,
    LogonFailed,
    DependencyMissing,
    /// <summary>The service did not reach the wanted state within 30 seconds.</summary>
    TimedOut,
    /// <summary>The task or its folder is not there (any more): Windows error 2.</summary>
    NotFound,
    /// <summary>Task Scheduler will not start a task that is switched off (0x80041326).</summary>
    TaskDisabled,
    /// <summary>A task of that name is there already (Windows error 183): making a task never writes over one.</summary>
    AlreadyExists,
    /// <summary>Done, but Windows needs a restart to finish it (3010).</summary>
    RestartNeeded,
    /// <summary>The device has no earlier driver to go back to (259, ERROR_NO_MORE_ITEMS): nothing was changed.</summary>
    NoEarlierDriver,
    /// <summary>The device was removed, but Windows would not delete its driver package (another device uses it).</summary>
    DriverPackageKept,
    /// <summary>Nothing was stopped: a running service that the user was not shown needs one of them.</summary>
    OthersStarted,
    /// <summary>Nothing was done: the task is no longer the one that the page read.</summary>
    TaskChanged,
    /// <summary>PowerShell stopped without a Windows error number (exit code 1): nothing more is known.</summary>
    NoReason,
    /// <summary>Anything else: the page tells Windows' own message for the number.</summary>
    Other,
}

public static class RightsOutcomes
{
    /// <summary>Not a Windows error number (those stop at 65535): what the uninstall script ends with when the device was removed and
    /// the driver package was not.</summary>
    public const int DriverPackageKept = 99999;

    /// <summary>As <see cref="DriverPackageKept"/>, and Windows needs a restart to finish removing the device.</summary>
    public const int DriverPackageKeptRestart = 99998;

    /// <summary>What the stop and restart scripts end with, before they stop anything, when a running service they were not given needs one of theirs.</summary>
    public const int OthersStarted = 99997;

    /// <summary>What the scripts that replace or delete a task end with when it has changed since the page read it.</summary>
    public const int TaskChanged = 99996;

    /// <summary>What pnputil and DiRollbackDriver end with when the change is made and a restart is needed to finish it.</summary>
    public const int RestartNeeded = 3010;

    /// <summary>The kind of outcome for a script's exit code (Windows error numbers, as winerror.h lists them).</summary>
    public static RightsOutcome Of(int code) => code switch
    {
        0 => RightsOutcome.Done,
        Elevation.Cancelled => RightsOutcome.Cancelled,
        1 => RightsOutcome.NoReason,
        2 => RightsOutcome.NotFound,
        5 => RightsOutcome.AccessDenied,
        183 => RightsOutcome.AlreadyExists,
        259 => RightsOutcome.NoEarlierDriver,
        RestartNeeded => RightsOutcome.RestartNeeded,
        DriverPackageKept or DriverPackageKeptRestart => RightsOutcome.DriverPackageKept,
        OthersStarted => RightsOutcome.OthersStarted,
        TaskChanged => RightsOutcome.TaskChanged,
        unchecked((int)0x80041326) => RightsOutcome.TaskDisabled,
        1051 => RightsOutcome.OthersNeedIt,
        1053 => RightsOutcome.NoAnswer,
        1056 or 1062 => RightsOutcome.AlreadyInState,
        1058 => RightsOutcome.Disabled,
        1060 => RightsOutcome.Gone,
        1061 => RightsOutcome.Busy,
        1068 => RightsOutcome.DependencyFailed,
        1069 => RightsOutcome.LogonFailed,
        1075 => RightsOutcome.DependencyMissing,
        1460 => RightsOutcome.TimedOut,
        _ => RightsOutcome.Other,
    };

    /// <summary>Windows' own words for an error number, in the language of the user's Windows.</summary>
    public static string WindowsMessage(int code) => new Win32Exception(code).Message;
}
