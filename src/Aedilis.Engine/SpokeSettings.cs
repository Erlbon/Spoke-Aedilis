using System.IO;
using System.Text.Json;

namespace Aedilis.Engine;

/// <summary>What this Spoke keeps between two runs, in a small file. A file that is missing or cannot be
/// read is the same as an empty one. It is read each time: a second window (one with administrator rights) can have changed it.</summary>
public sealed class SpokeSettings
{
    private sealed record Data(string? TaskBackupFolder = null, string? RegistryBackupFolder = null, List<string>? RegistryFavourites = null);

    public const string FileName = "settings.json";

    private readonly string _file;
    private Data _last = new();
    private Func<Data, Data> _unsaved = d => d;   // what could not be written: kept until the program ends

    public SpokeSettings(string file) => _file = file;

    private Data Current
    {
        get
        {
            try
            {
                _last = JsonSerializer.Deserialize<Data>(File.ReadAllText(_file)) ?? new Data();
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                // not there yet, edited by hand or cut off: go on from what was read last
            }
            return _unsaved(_last);
        }
    }

    public static string WindowsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spoke-Aedilis");

    /// <summary>The program puts the one in Roda's folder here before it opens its window.</summary>
    public static SpokeSettings Default { get; set; } = new(Path.Combine(WindowsFolder, FileName));

    /// <summary>The folder where the Tasks page saves a task's XML before it deletes the task.</summary>
    public string? TaskBackupFolder
    {
        get => Current.TaskBackupFolder;
        set => Save(d => d with { TaskBackupFolder = value });
    }

    /// <summary>The folder where the Registry page saves what a change would write over or delete, as a .reg file.</summary>
    public string? RegistryBackupFolder
    {
        get => Current.RegistryBackupFolder;
        set => Save(d => d with { RegistryBackupFolder = value });
    }

    /// <summary>The key paths that the user keeps on the Registry page, in the order they were added.</summary>
    public IReadOnlyList<string> RegistryFavourites
    {
        get => (Current.RegistryFavourites ?? []).OfType<string>().ToList();   // a null among them can come from a hand-edited file
        set => Save(d => d with { RegistryFavourites = value.ToList() });
    }

    private void Save(Func<Data, Data> change)
    {
        var data = change(Current);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            // written beside it first, so that the other window never reads half a file
            string temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(data));
            File.Move(temp, _file, true);
            _last = data;
            _unsaved = d => d;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var before = _unsaved;
            _unsaved = d => change(before(d));
        }
    }
}
