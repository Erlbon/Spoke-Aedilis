using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Aedilis.Engine.Devices;

public static class DeviceReader
{
    private const uint PresentOnly = 0x2, AllClasses = 0x4;   // DIGCF_PRESENT, DIGCF_ALLCLASSES
    private const int InsufficientBuffer = 122;
    private const uint Filetime = 0x10;                       // DEVPROP_TYPE_FILETIME

    private static readonly Guid Device = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    private static readonly Guid Driver = new("a8b865dd-2e3d-4094-ad97-e593a70c75d6");
    private static readonly DevPropKey Name = new(new Guid("b725f130-47ef-101a-a5f1-02608c9eebac"), 10);
    private static readonly DevPropKey InstanceId = new(new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), 256);
    private static readonly DevPropKey HardwareIds = new(Device, 3);
    private static readonly DevPropKey Class = new(Device, 9);
    private static readonly DevPropKey Manufacturer = new(Device, 13);
    private static readonly DevPropKey DriverDate = new(Driver, 2);
    private static readonly DevPropKey DriverVersion = new(Driver, 3);
    private static readonly DevPropKey DriverProvider = new(Driver, 9);
    private static readonly DevPropKey DriverInf = new(Driver, 5);

    /// <summary>Every device Windows knows, the ones that are not connected now too, from the same source as Device Manager. Reading
    /// needs no administrator rights.</summary>
    public static IReadOnlyList<DeviceEntry> Read()
    {
        var connected = Enumerate(PresentOnly | AllClasses, (set, data) => Text(set, data, InstanceId)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Enumerate(AllClasses, (set, data) =>
        {
            string id = Text(set, data, InstanceId);
            bool present = connected.Contains(id);
            return new DeviceEntry(id, Text(set, data, Name), Text(set, data, Class), Text(set, data, Manufacturer), present,
                present ? Problem(data.DevInst) : 0, Text(set, data, DriverVersion), Date(set, data), Text(set, data, DriverProvider), Lines(set, data, HardwareIds),
                Text(set, data, DriverInf));
        }).ToList();
    }

    private static IEnumerable<T> Enumerate<T>(uint flags, Func<IntPtr, DevInfoData, T> read)
    {
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, flags);
        if (set == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var data = new DevInfoData { Size = (uint)Marshal.SizeOf<DevInfoData>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++) yield return read(set, data);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static int Problem(uint devInst) => CM_Get_DevNode_Status(out _, out uint problem, devInst, 0) == 0 ? (int)problem : 0;

    private static byte[]? Property(IntPtr set, DevInfoData data, DevPropKey key, out uint type)
    {
        var buffer = new byte[512];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out type, buffer, (uint)buffer.Length, out uint needed, 0))
        {
            if (Marshal.GetLastWin32Error() != InsufficientBuffer) return null;
            buffer = new byte[needed];
            if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out type, buffer, (uint)buffer.Length, out needed, 0)) return null;
        }
        return buffer[..(int)needed];
    }

    private static string Text(IntPtr set, DevInfoData data, DevPropKey key) =>
        Property(set, data, key, out _) is { } bytes ? Encoding.Unicode.GetString(bytes).TrimEnd('\0') : "";

    private static IReadOnlyList<string> Lines(IntPtr set, DevInfoData data, DevPropKey key) =>
        Property(set, data, key, out _) is { } bytes ? Encoding.Unicode.GetString(bytes).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];

    private static DateTime? Date(IntPtr set, DevInfoData data) =>
        Property(set, data, DriverDate, out uint type) is { Length: 8 } bytes && type == Filetime && BitConverter.ToInt64(bytes) > 0
            ? DateTime.FromFileTimeUtc(BitConverter.ToInt64(bytes)) : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct DevInfoData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint DevInst;
        public UIntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DevPropKey(Guid format, uint property)
    {
        public readonly Guid Format = format;
        public readonly uint Property = property;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DevInfoData data);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref DevInfoData data, ref DevPropKey key, out uint type,
        byte[] buffer, uint size, out uint needed, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);
}
