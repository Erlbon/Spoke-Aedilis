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
    IReadOnlyList<string> HardwareIds)
{
    /// <summary>The number Windows gives a device that somebody switched off.</summary>
    public const int DisabledProblem = 22;

    public bool Disabled => Problem == DisabledProblem;

    /// <summary>A device that does not work and was not switched off on purpose.</summary>
    public bool Faulty => Problem != 0 && !Disabled;
}
