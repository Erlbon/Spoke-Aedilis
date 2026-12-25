using System.Globalization;

namespace Aedilis.Engine.Devices;

public enum DeviceGroup { All, Faulty, Disabled }

public static class DeviceFilter
{
    /// <summary>The devices in the chosen group whose name, class, maker, driver provider, instance id or hardware ids hold the text, in any case.</summary>
    /// <param name="withHidden">False leaves out the devices that are not connected now (Device Manager's "Show hidden devices").</param>
    public static IReadOnlyList<DeviceEntry> Apply(IEnumerable<DeviceEntry> devices, string text, DeviceGroup group, bool withHidden = true) => devices
        .Where(d => withHidden || d.Present)
        .Where(d => group switch
        {
            DeviceGroup.Faulty => d.Faulty,
            DeviceGroup.Disabled => d.Disabled,
            _ => true,
        })
        .Where(d => Holds(d.Name, text) || Holds(d.Class, text) || Holds(d.Manufacturer, text) || Holds(d.DriverProvider, text)
                    || Holds(d.InstanceId, text) || d.HardwareIds.Any(id => Holds(id, text)))
        .ToList();

    /// <summary>The devices as CSV with a header line, in the order given.</summary>
    public static string ToCsv(IEnumerable<DeviceEntry> devices) =>
        Csv.Line("Name", "Class", "Manufacturer", "Connected", "Problem code", "Driver version", "Driver date", "Driver provider", "Instance id", "Hardware ids")
        + string.Concat(devices.Select(d => Csv.Line(d.Name, d.Class, d.Manufacturer, d.Present ? "yes" : "no", d.Problem.ToString(CultureInfo.InvariantCulture),
            d.DriverVersion, d.DriverDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", d.DriverProvider, d.InstanceId, string.Join("; ", d.HardwareIds))));

    private static bool Holds(string field, string text) => field.Contains(text, StringComparison.CurrentCultureIgnoreCase);
}
