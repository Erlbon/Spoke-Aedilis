namespace Aedilis.Engine.Tasks;

/// <summary>The kinds of trigger the form offers. <see cref="None"/> is a task that only runs when it is started by hand.</summary>
public enum FormTrigger { None, Daily, Weekly, Logon, Boot }

/// <summary>The account that is signed in, as Task Scheduler's XML names it: by name or by SID.</summary>
public sealed record TaskUser(string Name, string Sid)
{
    public static TaskUser Current()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new TaskUser(identity.Name, identity.User!.Value);
    }
}

public enum FormProblem { None, Name, Folder, Program, Characters, Days }

/// <summary>Everything the form asks for. A task that the form made is exactly this, so a task of that shape can be put back in the form.</summary>
public sealed record TaskForm(
    string Folder, string Name, string Program, string Arguments, string StartIn, bool AsSystem, FormTrigger When, TimeOnly At, IReadOnlyList<DayOfWeek> Days)
{
    private const string Forbidden = "\\/:*?\"<>|";

    /// <summary>The folder and name together, \Folder\Name.</summary>
    public string Path => Folder.TrimEnd('\\') + "\\" + Name;

    /// <summary>The first thing that Task Scheduler would refuse, or none.</summary>
    public FormProblem Problem()
    {
        if (!GoodName(Name)) return FormProblem.Name;
        if (!Folder.StartsWith('\\') || (Folder != "\\" && !Folder[1..].Split('\\').All(GoodName))) return FormProblem.Folder;
        if (Program.Trim().Length == 0) return FormProblem.Program;
        if (!XmlText(Program) || !XmlText(Arguments) || !XmlText(StartIn)) return FormProblem.Characters;
        return When == FormTrigger.Weekly && Days.Count == 0 ? FormProblem.Days : FormProblem.None;
    }

    // the task's XML cannot hold a control character other than tab and line breaks, so such text would end the program when the XML is written
    private static bool XmlText(string text) => text.All(c => !char.IsControl(c) || c is '\t' or '\r' or '\n') && !text.Contains('\uFFFE') && !text.Contains('\uFFFF');

    private static bool GoodName(string name) =>
        name.Length > 0 && name == name.Trim() && name.IndexOfAny(Forbidden.ToCharArray()) < 0 && !name.Any(char.IsControl) && name is not ("." or "..");
}
