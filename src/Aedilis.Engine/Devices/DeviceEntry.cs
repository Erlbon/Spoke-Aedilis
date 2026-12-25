using System.Text.RegularExpressions;

namespace Aedilis.Engine.Devices;

/// <summary>One device as Device Manager lists it. <see cref="Problem"/> is the number Windows gives a device that does not work
/// (0 when it works); a device that is not connected right now has none.</summary>
public sealed record DeviceEntry(
    string InstanceId,
    string Name,
    string Class,
    string Manufacturer,
    bool Present,
    int Problem,
    string DriverVersion,
    DateTime? DriverDate,
    string DriverProvider,
    IReadOnlyList<string> HardwareIds,
    string DriverInf = "")
{
    /// <summary>The number Windows gives a device that somebody switched off.</summary>
    public const int DisabledProblem = 22;

    // setup classes (the names are the same in every language of Windows): keyboards, mice, disks and their controllers, display adapters,
    // network adapters, USB (a USB keyboard or mouse can show as its own hub or host controller), human interface devices, Bluetooth
    // (a Bluetooth keyboard or mouse needs its radio), and System (chipset and bus devices a PC needs to keep working at all)
    private static readonly string[] LockOutClasses =
        ["Keyboard", "Mouse", "DiskDrive", "SCSIAdapter", "HDC", "NvmeDisk", "Display", "Net", "USB", "HIDClass", "Bluetooth", "System"];

    public bool Disabled => Problem == DisabledProblem;

    /// <summary>A device that does not work and was not switched off on purpose.</summary>
    public bool Faulty => Problem != 0 && !Disabled;

    /// <summary>Switching it off or removing it can leave the user without a keyboard, a mouse, a disk, a screen or a network (card 4294A:
    /// the page warns and does not refuse). A network adapter counts only while it works.</summary>
    public bool CanLockYouOut => Present && LockOutClasses.Contains(Class, StringComparer.OrdinalIgnoreCase) && (!Class.Equals("Net", StringComparison.OrdinalIgnoreCase) || Problem == 0);

    /// <summary>The driver comes from a package that was added to the driver store (oem12.inf), which can be deleted; Windows' own
    /// drivers (display.inf) cannot.</summary>
    public bool HasOwnDriverPackage => IsOwnPackage(DriverInf);

    public static bool IsOwnPackage(string inf) => Regex.IsMatch(inf, @"^oem[0-9]+\.inf\z", RegexOptions.IgnoreCase);
}
