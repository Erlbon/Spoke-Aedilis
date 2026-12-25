using System.IO;
using System.Text.Json;

namespace Aedilis.Engine;

/// <summary>What this Spoke keeps between two runs, in a small file in the user's own profile. A file that is missing or cannot be
/// read is the same as an empty one.</summary>
public sealed class SpokeSettings
{
    private sealed record Data(string? TaskBackupFolder = null, string? RegistryBackupFolder = null, List<string>? RegistryFavourites = null);

    private readonly string _file;
    private Data _data = new();

    public SpokeSettings(string file)
    {
        _file = file;
        if (!File.Exists(file)) return;
        try
        {
            _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(file)) ?? new Data();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // the user's own file, edited by hand or cut off: start again from nothing
        }
    }

    public static SpokeSettings Default { get; } =
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spoke-Aedilis", "settings.json"));

    /// <summary>The folder where the Tasks page saves a task's XML before it deletes the task.</summary>
    public string? TaskBackupFolder
    {
        get => _data.TaskBackupFolder;
        set => Save(_data with { TaskBackupFolder = value });
    }

    /// <summary>The folder where the Registry page saves what a change would write over or delete, as a .reg file.</summary>
    public string? RegistryBackupFolder
    {
        get => _data.RegistryBackupFolder;
        set => Save(_data with { RegistryBackupFolder = value });
    }

    /// <summary>The key paths that the user keeps on the Registry page, in the order they were added.</summary>
    public IReadOnlyList<string> RegistryFavourites
    {
        get => _data.RegistryFavourites ?? [];
        set => Save(_data with { RegistryFavourites = value.ToList() });
    }

    private void Save(Data data)
    {
        _data = data;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_data));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // kept until the program ends and asked for again at the next start
        }
    }
}
