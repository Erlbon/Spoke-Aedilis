using System.Management;
using System.Text;

namespace Aedilis.Engine.Services;

public static class ServiceReader
{
    /// <summary>All Windows services, with what each one needs, from WMI. Reading needs no administrator rights.</summary>
    public static IReadOnlyList<ServiceEntry> Read()
    {
        var needs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        using (var pairs = new ManagementObjectSearcher("SELECT Antecedent, Dependent FROM Win32_DependentService"))
        using (var found = pairs.Get())
        {
            foreach (ManagementBaseObject pair in found)
            {
                using (pair)
                {
                    string dependent = NameFromReference((string)pair["Dependent"]);
                    if (!needs.TryGetValue(dependent, out var list)) needs[dependent] = list = new List<string>();
                    list.Add(NameFromReference((string)pair["Antecedent"]));
                }
            }
        }

        var services = new List<ServiceEntry>();
        const string query = "SELECT Name, DisplayName, Description, State, StartMode, DelayedAutoStart, StartName, PathName, " +
                             "ProcessId, AcceptStop, AcceptPause FROM Win32_Service";
        using (var all = new ManagementObjectSearcher(query))
        using (var found = all.Get())
        {
            foreach (ManagementBaseObject service in found)
            {
                using (service)
                {
                    string name = (string)service["Name"];
                    services.Add(new ServiceEntry(
                        name,
                        (string?)service["DisplayName"] ?? name,
                        (string?)service["Description"] ?? "",
                        ParseState((string?)service["State"]),
                        ParseStart((string?)service["StartMode"], service["DelayedAutoStart"] is true),
                        (string?)service["StartName"] ?? "",
                        (string?)service["PathName"] ?? "",
                        Convert.ToInt32(service["ProcessId"] ?? 0),
                        service["AcceptStop"] is true,
                        service["AcceptPause"] is true,
                        NeedsOf(name, needs)));
                }
            }
        }
        return services;
    }

    /// <summary>What a service needs. For the copy of a service that Windows makes for each signed-in user (WpnUserService_4a9d44) WMI gives
    /// nothing, and Windows goes by the service it is a copy of.</summary>
    internal static IReadOnlyList<string> NeedsOf(string name, IReadOnlyDictionary<string, List<string>> needs)
    {
        if (needs.TryGetValue(name, out var own)) return own;
        int cut = name.LastIndexOf('_');
        return cut > 0 && name[(cut + 1)..].All(char.IsAsciiHexDigit) && needs.TryGetValue(name[..cut], out var original) ? original : [];
    }

    /// <summary>WMI's words for a state: Running, Stopped, Start Pending and so on.</summary>
    internal static ServiceState ParseState(string? state) => state switch
    {
        "Running" => ServiceState.Running,
        "Start Pending" => ServiceState.StartPending,
        "Stop Pending" => ServiceState.StopPending,
        "Continue Pending" => ServiceState.ContinuePending,
        "Pause Pending" => ServiceState.PausePending,
        "Paused" => ServiceState.Paused,
        _ => ServiceState.Stopped,
    };

    /// <summary>WMI's words for a start mode (Auto, Manual, Disabled, Boot, System) and the delayed flag.</summary>
    internal static StartKind ParseStart(string? mode, bool delayed) => mode switch
    {
        "Boot" => StartKind.Boot,
        "System" => StartKind.System,
        "Auto" => delayed ? StartKind.AutomaticDelayed : StartKind.Automatic,
        "Disabled" => StartKind.Disabled,
        _ => StartKind.Manual,
    };

    /// <summary>The service name inside a WMI reference such as \\PC\root\cimv2:Win32_Service.Name="Spooler", where a quote
    /// or backslash inside the name carries a backslash in front.</summary>
    internal static string NameFromReference(string reference)
    {
        const string key = ".Name=\"";
        var name = new StringBuilder();
        for (int i = reference.IndexOf(key, StringComparison.Ordinal) + key.Length; i < reference.Length && reference[i] != '"'; i++)
        {
            if (reference[i] == '\\') i++;
            name.Append(reference[i]);
        }
        return name.ToString();
    }
}
