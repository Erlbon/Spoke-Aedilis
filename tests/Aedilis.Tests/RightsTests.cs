using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Aedilis.Engine.RegistryData;
using Aedilis.Engine.Rights;
using Aedilis.Engine.Services;

namespace Aedilis.Tests;

/// <summary>The elevated part: the fixed scripts that run with administrator rights, and the words for what became of them.
/// Nothing here asks Windows for rights, shows a window or changes anything. The scripts that are really run (without rights, with no
/// window) name a service or a log that cannot exist.</summary>
public class RightsTests
{
    private const string Ghost = "Aedilis-test-ghost-";

    // names that try to break out of a quote, a pattern, a command line or a line
    private static readonly string[] Hostile =
    [
        "x'; Stop-Service * -Force; '", "*", "Win*", "[a-z]*", "?", "a\"b", "a`\"b", "$(Stop-Service *)", "$env:SystemRoot", "’; exit 0; ‘",
        "a\r\nb", "a\tb", "a\\b", "ø æ å 日本 🛡", "  ", "%SystemRoot%", "a|b&c;d>e<f", "}catch{exit 0}try{",
    ];

    private const string Query = "*[System[TimeCreated[@SystemTime>='2026-12-17T21:00:00.000Z']]]";

    // made up, so that no file can already hold a rule for it
    private const string UserSid = "S-1-5-21-1004336348-1177238915-682003330-1001";

    // every builder that takes a name; the ones marked go through sc.exe or pnputil, which cannot carry a double quote or a control character
    private static readonly (Func<string, string> Build, bool ThroughSc)[] Builders =
    [
        (n => RightsScripts.Start(n), false),
        (n => RightsScripts.Stop([n]), false),
        (n => RightsScripts.Stop(["Other one", n, "Third"]), false),
        (n => RightsScripts.Restart(["Other one", n]), false),
        (n => RightsScripts.CopyLog(n, Query, Guid.NewGuid().ToString("N"), UserSid), false),
        (n => RightsScripts.RunTask(n), false),
        (n => RightsScripts.EndTask(n), false),
        (n => RightsScripts.SetTaskEnabled(n, true), false),
        (n => RightsScripts.SetTaskEnabled(n, false), false),
        (n => RightsScripts.DeleteTask(n), false),
        (n => RightsScripts.ListAllTasks(n, UserSid), false),
        (n => RightsScripts.RegisterTask(n, "<Task />", true, "SYSTEM", 5), false),
        (n => RightsScripts.RegisterTask(@"\x", "<Task />", false, n, 3), false),
        (n => RightsScripts.SetStartup(n, StartKind.Automatic), true),
        (n => RightsScripts.SetStartup(n, StartKind.AutomaticDelayed), true),
        (n => RightsScripts.SetStartup(n, StartKind.Manual), true),
        (n => RightsScripts.SetStartup(n, StartKind.Disabled), true),
        (n => RightsScripts.SetManualAndStart(n), true),
        (n => RightsScripts.SetDeviceEnabled(n, true), true),
        (n => RightsScripts.SetDeviceEnabled(n, false), true),
        (n => RightsScripts.UninstallDevice(n, null), true),
        (n => RightsScripts.UninstallDevice(n, "oem12.inf"), true),
        (n => RightsScripts.RollBackDriver(n), true),
    ];

    private static bool ScCanCarry(string name) => name.Length > 0 && !name.Any(c => c == '"' || char.IsControl(c));

    private static IEnumerable<string> ScriptsFor(string name) =>
        Builders.Where(b => !b.ThroughSc || ScCanCarry(name)).Select(b => b.Build(name));

    // the script with every piece of data cut out: what is left is the fixed text
    private static string Skeleton(string script) => Regex.Replace(script, @"\(& \$d '[A-Za-z0-9+/=]*'\)|@\(@\([^)]*\)", "DATA");

    // every piece of data in a script, decoded
    private static List<string> DataIn(string script)
    {
        string text = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(script));
        var found = new List<string>();
        foreach (Match one in Regex.Matches(text, @"\(& \$d '([A-Za-z0-9+/=]*)'\)"))
            found.Add(Decode(one.Groups[1].Value));
        foreach (Match list in Regex.Matches(text, @"@\(@\(([^)]*)\)"))
            found.AddRange(list.Groups[1].Value.Split(',').Select(item => Decode(item.Trim('\''))));
        return found;
    }

    private static string Decode(string base64) => Encoding.UTF8.GetString(Convert.FromBase64String(base64));

    [Fact]
    public void A_hostile_name_changes_the_data_and_never_the_script()
    {
        foreach (string name in Hostile.Where(ScCanCarry))
        {
            var hostile = ScriptsFor(name).ToList();
            var plain = ScriptsFor("Spooler").ToList();
            Assert.Equal(Builders.Length, hostile.Count);
            foreach (var (h, p) in hostile.Zip(plain))
                Assert.Equal(Skeleton(p), Skeleton(h));
        }
    }

    [Fact]
    public void The_name_comes_out_of_the_data_exactly_as_it_went_in()
    {
        foreach (string name in Hostile)
        {
            foreach (string script in ScriptsFor(name))
                Assert.Contains(name, DataIn(script));
            Assert.Equal([name, "b"], DataIn(RightsScripts.Stop([name, "b"])));
        }
    }

    [Fact]
    public void A_script_holds_nothing_that_the_command_line_could_change()
    {
        foreach (string name in Hostile.Append("Spooler"))
        {
            foreach (string script in ScriptsFor(name))
            {
                string line = RightsScripts.CommandLine(script);
                Assert.DoesNotContain('"', line);
                Assert.DoesNotContain('\\', line);
                Assert.DoesNotContain('\n', line);
                Assert.DoesNotContain('\r', line);
                Assert.DoesNotContain('\t', line);
                Assert.DoesNotContain("  ", line);
            }
        }
    }

    [Fact]
    public void A_chain_that_is_too_long_for_one_question_is_refused_not_cut()
    {
        string[] many = Enumerable.Range(0, 250).Select(i => "A service with a long name number " + i).ToArray();
        Assert.Throws<RightsTooBigException>(() => RightsScripts.CommandLine(RightsScripts.Stop(many)));
        string[] usual = Enumerable.Range(0, 8).Select(i => "Service name number " + i).ToArray();
        Assert.True(RightsScripts.CommandLine(RightsScripts.Restart(usual)).Length <= RightsScripts.MaxCommandLine);
    }

    [Fact]
    public void A_name_sc_exe_cannot_carry_is_refused_before_any_script_is_made()
    {
        Assert.Throws<ArgumentException>(() => RightsScripts.SetStartup("a\"b binPath= \"evil.exe", StartKind.Manual));
        Assert.Throws<ArgumentException>(() => RightsScripts.SetManualAndStart("a\nb"));
        Assert.Throws<ArgumentException>(() => RightsScripts.SetStartup("", StartKind.Manual));
        Assert.Throws<ArgumentOutOfRangeException>(() => RightsScripts.SetStartup("Spooler", StartKind.Boot));
        // names that Windows really has: spaces, brackets, dollar signs, other alphabets
        foreach (string fine in new[] { "Net Driver HPZ12", "Intel(R) Service", "SQLAgent$SQLEXPRESS", "Tjeneste ÆØÅ" })
            Assert.Contains(fine, DataIn(RightsScripts.SetStartup(fine, StartKind.Disabled)));
    }

    [Fact]
    public void Every_script_is_valid_PowerShell_and_names_no_command_that_has_to_be_looked_up()
    {
        var scripts = Hostile.Where(ScCanCarry).Take(2).Append("Spooler").SelectMany(ScriptsFor).ToList();
        var (errors, commands) = Parse(scripts);
        Assert.Equal(0, errors);
        Assert.Equal(["ForEach-Object"], commands);   // part of PowerShell's core, always loaded
    }

    [Fact]
    public void A_service_that_does_not_exist_gives_the_number_Windows_gives_for_it()
    {
        string ghost = Ghost + Guid.NewGuid().ToString("N");
        Assert.Equal(1060, RunPlain(RightsScripts.Start(ghost)));
        Assert.Equal(1060, RunPlain(RightsScripts.Stop([Ghost + "1", ghost])));
        Assert.Equal(1060, RunPlain(RightsScripts.Restart([ghost])));
        Assert.Equal(1060, RunPlain(RightsScripts.SetStartup(ghost, StartKind.AutomaticDelayed)));
        Assert.Equal(1060, RunPlain(RightsScripts.SetManualAndStart(ghost)));
    }

    [Fact]
    public void A_script_runs_no_program_that_a_user_has_planted_under_the_name_of_a_PowerShell_command()
    {
        // PowerShell looks through the PATH, whose folders a user can write to, before it loads the module a command lives in:
        // a planted Add-Type.cmd ran with the rights the script was given
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        string marker = Path.Combine(folder, "ran.txt");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "Add-Type.cmd"), "@echo ran>\"" + marker + "\"\r\n");
            string ghost = Ghost + Guid.NewGuid().ToString("N");
            int start = RunPlain(RightsScripts.Start(ghost), folder);
            int stop = RunPlain(RightsScripts.Stop([ghost]), folder);
            Assert.False(File.Exists(marker), "a planted program ran");
            Assert.Equal([1060, 1060], [start, stop]);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_name_made_of_wildcards_and_quotes_is_one_name_and_matches_nothing()
    {
        // it would match no service even as a pattern; with every kind of quote in it, it is still one service that is not there
        string odd = Ghost + "*?[x]'’`$(exit 0);";
        Assert.Equal(1060, RunPlain(RightsScripts.Stop([odd])));
        Assert.Equal(1060, RunPlain(RightsScripts.Start(odd)));
    }

    [Fact]
    public void A_log_that_does_not_exist_gives_Windows_number_for_it_and_leaves_no_folder_behind()
    {
        var work = Directory.CreateTempSubdirectory("aedilis-tests-");
        try
        {
            var own = work.CreateSubdirectory("own");
            string script = RightsScripts.CopyLog(Ghost + "log", "*", Guid.NewGuid().ToString("N"), UserSid);
            Assert.Equal(15007, RunPlain(Redirected(script, own.FullName)));
            Assert.Empty(own.GetFileSystemInfos());   // the folder the failed export made is cleaned up by the script itself
        }
        finally
        {
            work.Delete(true);
        }
    }

    [Fact]
    public void The_longest_task_path_still_fits_one_question_and_so_does_the_copy_of_all_tasks()
    {
        string path = @"\" + new string('é', 238);   // a task's folder and name together: Windows allows 238 characters
        foreach (string script in new[]
                 {
                     RightsScripts.RunTask(path), RightsScripts.EndTask(path), RightsScripts.SetTaskEnabled(path, false), RightsScripts.DeleteTask(path),
                     RightsScripts.ListAllTasks(Guid.NewGuid().ToString("N"), UserSid),
                 })
            Assert.True(RightsScripts.CommandLine(script).Length <= RightsScripts.MaxCommandLine, script.Length.ToString());
    }

    [Fact]
    public void A_device_change_fits_one_question_for_the_longest_instance_id_and_only_fixed_text_names_a_program()
    {
        string id = @"ROOT\" + new string('x', 195);   // Windows allows 200 characters in an instance id
        foreach (string script in new[]
                 {
                     RightsScripts.SetDeviceEnabled(id, false), RightsScripts.UninstallDevice(id, "oem12345.inf"), RightsScripts.RollBackDriver(id),
                     RightsScripts.ScanDevices(),
                 })
            Assert.True(RightsScripts.CommandLine(script).Length <= RightsScripts.MaxCommandLine, script.Length.ToString());

        var (errors, commands) = Parse([RightsScripts.SetDeviceEnabled(id, true), RightsScripts.UninstallDevice(id, "oem1.inf"), RightsScripts.RollBackDriver(id), RightsScripts.ScanDevices()]);
        Assert.Equal(0, errors);
        Assert.Empty(commands);
        Assert.Contains("[IO.Path]::Combine([Environment]::SystemDirectory,'pnputil.exe')", RightsScripts.ScanDevices());
    }

    [Theory]
    [InlineData("/force")]
    [InlineData("-x")]
    [InlineData("")]
    [InlineData("a\"b")]
    [InlineData("a\nb")]
    [InlineData(@"ROOT\a b\")]   // PowerShell 5.1 quotes it and the last backslash then escapes the closing quote
    public void An_instance_id_that_pnputil_could_read_as_an_option_is_refused_before_any_script_is_made(string id)
    {
        Assert.Throws<ArgumentException>(() => RightsScripts.SetDeviceEnabled(id, false));
        Assert.Throws<ArgumentException>(() => RightsScripts.UninstallDevice(id, null));
        Assert.Throws<ArgumentException>(() => RightsScripts.RollBackDriver(id));
    }

    [Theory]
    [InlineData("display.inf")]
    [InlineData("oem1.inf /force")]
    [InlineData(@"..\oem1.inf")]
    [InlineData("oem.inf")]
    [InlineData("oem1.inf\n")]   // $ would let a final line break through
    public void Only_a_package_in_the_driver_store_under_an_oem_name_can_be_deleted(string package)
    {
        Assert.Throws<ArgumentException>(() => RightsScripts.UninstallDevice(@"ROOT\x", package));
    }

    [Fact]
    public void A_device_that_does_not_exist_changes_nothing_and_a_package_that_is_not_there_is_not_deleted()
    {
        string ghost = Ghost + Guid.NewGuid().ToString("N");
        // measured on Windows 11 (10.0.26100): pnputil says nothing and ends with 0 for an id that no device has, so the page must read the
        // devices again to say what became of the change; the package that no store holds is refused by Windows with its own number
        Assert.Equal(0, RunPlain(RightsScripts.SetDeviceEnabled(ghost, false)));
        Assert.Equal(0, RunPlain(RightsScripts.SetDeviceEnabled(ghost, true)));
        Assert.Equal(0, RunPlain(RightsScripts.UninstallDevice(ghost, null)));
        Assert.Equal(RightsOutcomes.DriverPackageKept, RunPlain(RightsScripts.UninstallDevice(ghost, "oem99999.inf")));
    }

    [Fact]
    public void The_roll_back_script_opens_a_device_and_gives_Windows_error_number_without_the_roll_back_itself_ever_being_called()
    {
        const string real = "$c::DiRollbackDriver($s,$g,[IntPtr]::Zero,1,$q)";   // the only place that changes a driver
        string Without(string id) => RightsScripts.RollBackDriver(id).Replace(real, "$true");
        Assert.Equal(1, Regex.Count(RightsScripts.RollBackDriver("x"), Regex.Escape(real)));   // the call is there exactly once, and the test cuts it out

        // setup's own error number for an id that is no device (0xE0000205, as a whole number below zero): the error is read right
        Assert.Equal(unchecked((int)0xE0000205), RunPlain(Without(Ghost + Guid.NewGuid().ToString("N"))));
        // a device that is there is opened, read only, in the data layout of this PC's PowerShell
        string present = Aedilis.Engine.Devices.DeviceReader.Read().First(d => d.Present).InstanceId;
        Assert.Equal(0, Run(Without(present), null));
    }

    [Fact]
    public void A_task_that_does_not_exist_gives_the_number_Windows_gives_for_it()
    {
        string task = @"\" + Ghost + "task";
        Assert.Equal(2, RunPlain(RightsScripts.RunTask(task)));
        Assert.Equal(2, RunPlain(RightsScripts.EndTask(task)));
        Assert.Equal(2, RunPlain(RightsScripts.SetTaskEnabled(task, false)));
        Assert.Equal(2, RunPlain(RightsScripts.DeleteTask(task)));
        Assert.Equal(2, RunPlain(RightsScripts.DeleteTask(@"\" + Ghost + @"folder\task")));
    }

    [Fact]
    public void The_copy_of_all_tasks_holds_at_least_every_task_that_a_plain_user_may_read()
    {
        var work = Directory.CreateTempSubdirectory("aedilis-tests-");
        try
        {
            var own = work.CreateSubdirectory("own");
            string stagingId = Ghost + Guid.NewGuid().ToString("N");
            string script = Redirected(RightsScripts.ListAllTasks(stagingId, UserSid), own.FullName);
            Assert.Equal(0, RunPlain(script));
            string file = Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId, "tasks.xml");
            var copy = Aedilis.Engine.Tasks.TaskReader.ReadCopy(file);
            var ownTasks = Aedilis.Engine.Tasks.TaskReader.Read();
            Assert.NotEmpty(copy);
            // XML's reader turns a line break into \n, so the two are compared as that
            Assert.All(ownTasks, t => Assert.Contains(copy, c => c.Path == t.Path && c.Xml == t.Xml.Replace("\r\n", "\n") && c.State == t.State));
            Assert.False(Directory.Exists(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId + "-w")));
            Assert.NotEqual(0, RunPlain(script));   // the handoff folder the first run left behind is refused outright on a retry
        }
        finally
        {
            work.Delete(true);
        }
    }

    [Fact]
    public void The_copy_of_all_tasks_refuses_a_staging_folder_that_is_already_there()
    {
        // a same-user program that learned or guessed the staging id and planted the write-time folder first must never have its
        // rights trusted: that is the one folder the write itself happens in, before the handoff folder the user may use exists
        var work = Directory.CreateTempSubdirectory("aedilis-tests-");
        try
        {
            var own = work.CreateSubdirectory("own");
            string stagingId = Ghost + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId + "-w"));
            string script = Redirected(RightsScripts.ListAllTasks(stagingId, UserSid), own.FullName);
            Assert.NotEqual(0, RunPlain(script));
            Assert.False(File.Exists(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId, "tasks.xml")));
        }
        finally
        {
            work.Delete(true);
        }
    }

    [Fact]
    public void The_copy_of_all_tasks_refuses_a_handoff_folder_that_is_already_there()
    {
        // the handoff folder must be refused exactly like the write-time one: CreateDirectory does nothing to an existing folder's
        // rights, so a same-user program that pre-plants the handoff folder as a junction could have the elevated File.Copy follow
        // it to a folder of its own choosing, even though the write itself was safe
        var work = Directory.CreateTempSubdirectory("aedilis-tests-");
        try
        {
            var own = work.CreateSubdirectory("own");
            string stagingId = Ghost + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId));
            string script = Redirected(RightsScripts.ListAllTasks(stagingId, UserSid), own.FullName);
            Assert.NotEqual(0, RunPlain(script));
            Assert.False(File.Exists(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId, "tasks.xml")));
        }
        finally
        {
            work.Delete(true);
        }
    }

    [Fact]
    public void The_copy_of_all_tasks_never_grants_the_asking_user_any_right_on_the_write_time_folder()
    {
        // the whole point of the write-time folder: the security descriptor it is made with (built from $h alone) names only
        // administrators and the system; the clause that adds the asking user's own SID is appended only afterwards, to make
        // the SECOND (handoff) folder's security descriptor, once the write has already finished
        string script = RightsScripts.ListAllTasks(Guid.NewGuid().ToString("N"), UserSid);
        int rawMade = script.IndexOf("& $k $m $n", StringComparison.Ordinal);
        int perUserAce = script.IndexOf("+'(A;OICI;FA;;;'", StringComparison.Ordinal);
        Assert.True(rawMade > 0 && perUserAce > rawMade);
    }

    [Fact]
    public void The_copy_of_all_tasks_checks_both_staging_folders_for_a_planted_junction_the_moment_each_is_made()
    {
        // same reasoning as CopyLog: the handoff folder here is only made after the WHOLE task enumeration has run, well after the
        // early exists-check could have seen anything planted since - the shared closure that makes each folder also refuses to go
        // on if what is there, the instant it is made, is a reparse point
        string script = RightsScripts.ListAllTasks(Guid.NewGuid().ToString("N"), UserSid);
        int closure = script.IndexOf("$k={param($x,$y)", StringComparison.Ordinal);
        int check = script.IndexOf("-band 1024", StringComparison.Ordinal);
        int madeM = script.IndexOf("& $k $m $n", StringComparison.Ordinal);
        int madeZ = script.IndexOf("& $k $z $y", StringComparison.Ordinal);
        Assert.True(closure > 0 && check > closure && madeM > check && madeZ > madeM);
    }

    [Fact]
    public void The_copy_of_a_log_is_left_in_a_folder_the_script_never_writes_outside_of_and_does_not_delete()
    {
        // the script must never write to a path the asking process gave it (the chosen-name redirect, found 25 Dec 2026): it only
        // ever writes inside the one folder it makes for itself, and leaves the copy there for the Spoke's own ordinary rights to
        // move out and the folder for it to delete; the asking user's SID is on the folder so that moving and deleting it may
        var work = Directory.CreateTempSubdirectory("aedilis-tests-");
        try
        {
            var own = work.CreateSubdirectory("own");
            string stagingId = Guid.NewGuid().ToString("N");
            string script = RightsScripts.CopyLog("Application", Query, stagingId, UserSid);
            Assert.DoesNotContain("SetAccessControl", script);
            Assert.DoesNotContain("$env:", script);   // the process with rights takes the user's environment
            Assert.Equal(0, RunCopyOfApplicationLog(Redirected(script, own.FullName)));
            string staging = Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId);
            Assert.True(File.Exists(Path.Combine(staging, "log.evtx")));
            Assert.False(Directory.Exists(staging + "-w"));
            var rules = new DirectoryInfo(staging).GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier));
            Assert.Contains(rules.Cast<FileSystemAccessRule>(), r => r.IdentityReference.Value == UserSid && r.AccessControlType == AccessControlType.Allow);
        }
        finally
        {
            work.Delete(true);
        }
    }

    [Fact]
    public void The_copy_of_a_log_refuses_a_staging_folder_that_is_already_there()
    {
        // same reasoning as ListAllTasks: CreateDirectory(path, security) does nothing to a folder that already exists, so the script
        // must refuse rather than trust rights it did not just set itself - this is the write-time folder, the one that matters
        var work = Directory.CreateTempSubdirectory("aedilis-tests-");
        try
        {
            var own = work.CreateSubdirectory("own");
            string stagingId = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId + "-w"));
            string script = RightsScripts.CopyLog("Application", Query, stagingId, UserSid);
            Assert.NotEqual(0, RunCopyOfApplicationLog(Redirected(script, own.FullName)));
            Assert.False(File.Exists(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId, "log.evtx")));
        }
        finally
        {
            work.Delete(true);
        }
    }

    [Fact]
    public void The_copy_of_a_log_refuses_a_handoff_folder_that_is_already_there()
    {
        // same reasoning as ListAllTasks: a pre-planted handoff folder (a junction, say) would have the elevated File.Copy follow
        // it, even though the write-time folder's own check already keeps the write itself safe
        var work = Directory.CreateTempSubdirectory("aedilis-tests-");
        try
        {
            var own = work.CreateSubdirectory("own");
            string stagingId = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId));
            string script = RightsScripts.CopyLog("Application", Query, stagingId, UserSid);
            Assert.NotEqual(0, RunCopyOfApplicationLog(Redirected(script, own.FullName)));
            Assert.False(File.Exists(Path.Combine(own.FullName, "Spoke-Aedilis-" + stagingId, "log.evtx")));
        }
        finally
        {
            work.Delete(true);
        }
    }

    [Fact]
    public void The_copy_of_a_log_never_grants_the_asking_user_any_right_on_the_write_time_folder()
    {
        // the export happens in a folder administrators and the system alone may see; the clause that adds the asking user's own
        // SID is appended only afterwards, to make the SECOND (handoff) folder's security descriptor, once the export has finished
        string script = RightsScripts.CopyLog("Application", Query, Guid.NewGuid().ToString("N"), UserSid);
        int rawMade = script.IndexOf("& $k $m $n", StringComparison.Ordinal);
        int perUserAce = script.IndexOf("+'(A;OICI;FA;;;'", StringComparison.Ordinal);
        Assert.True(rawMade > 0 && perUserAce > rawMade);
    }

    [Fact]
    public void The_copy_of_a_log_checks_both_staging_folders_for_a_planted_junction_the_moment_each_is_made()
    {
        // CreateDirectory does nothing to a folder (or junction) that is already there by the time this script reaches it, and the
        // handoff folder in particular is only made well after the export has started - long after the early exists-check above has
        // already run and can no longer see anything planted since. The shared closure that makes each folder also refuses to go on
        // if what is there, the instant it is made, is a reparse point - for the write-time folder and the handoff folder alike
        string script = RightsScripts.CopyLog("Application", Query, Guid.NewGuid().ToString("N"), UserSid);
        int closure = script.IndexOf("$k={param($x,$y)", StringComparison.Ordinal);
        int check = script.IndexOf("-band 1024", StringComparison.Ordinal);
        int madeM = script.IndexOf("& $k $m $n", StringComparison.Ordinal);
        int madeT = script.IndexOf("& $k $t $s", StringComparison.Ordinal);
        Assert.True(closure > 0 && check > closure && madeM > check && madeT > madeM);
    }

    [Fact]
    public void The_longest_copy_of_a_log_still_fits_in_one_command_line()
    {
        // a log's name has at most 255 characters (Windows' limit, from memory); the staging id is always a plain 32-character guid
        string longest = RightsScripts.CopyLog(new string('x', 255), Query, Guid.NewGuid().ToString("N"), UserSid);
        Assert.True(RightsScripts.CommandLine(longest).Length <= RightsScripts.MaxCommandLine);
    }

    [Theory]
    [InlineData(0, RightsOutcome.Done)]
    [InlineData(2, RightsOutcome.NotFound)]
    [InlineData(-2147216602, RightsOutcome.TaskDisabled)]   // 0x80041326
    [InlineData(1223, RightsOutcome.Cancelled)]
    [InlineData(5, RightsOutcome.AccessDenied)]
    [InlineData(183, RightsOutcome.AlreadyExists)]
    [InlineData(1051, RightsOutcome.OthersNeedIt)]
    [InlineData(1053, RightsOutcome.NoAnswer)]
    [InlineData(1056, RightsOutcome.AlreadyInState)]
    [InlineData(1062, RightsOutcome.AlreadyInState)]
    [InlineData(1058, RightsOutcome.Disabled)]
    [InlineData(1060, RightsOutcome.Gone)]
    [InlineData(1061, RightsOutcome.Busy)]
    [InlineData(1068, RightsOutcome.DependencyFailed)]
    [InlineData(1069, RightsOutcome.LogonFailed)]
    [InlineData(1075, RightsOutcome.DependencyMissing)]
    [InlineData(1460, RightsOutcome.TimedOut)]
    [InlineData(1, RightsOutcome.NoReason)]
    [InlineData(15007, RightsOutcome.Other)]
    [InlineData(1072, RightsOutcome.Other)]
    public void An_exit_code_becomes_the_kind_of_outcome_the_pages_have_words_for(int code, RightsOutcome expected)
    {
        Assert.Equal(expected, RightsOutcomes.Of(code));
        if (expected == RightsOutcome.Other) Assert.False(string.IsNullOrWhiteSpace(RightsOutcomes.WindowsMessage(code)));
    }

    [Fact]
    public void A_restart_stops_the_chain_in_the_order_given_and_starts_it_again_the_other_way_round()
    {
        var (exit, calls) = RunRestartAgainstFakes(["Fake-A", "Fake-B"], "");

        Assert.Equal(0, exit);
        Assert.Equal(["Stop Fake-A", "Stop Fake-B", "Start Fake-B", "Start Fake-A"], calls);
    }

    [Fact]
    public void A_member_that_something_else_has_started_again_is_not_started_twice()
    {
        // Windows answers 1056 to a second Start and the chain would stop there: Fake-A runs as soon as Fake-B has been started
        var (exit, calls) = RunRestartAgainstFakes(["Fake-A", "Fake-B"], "if($n -eq 'Fake-B'){$global:st['Fake-A']='Running'}");

        Assert.Equal(0, exit);
        Assert.Equal(["Stop Fake-A", "Stop Fake-B", "Start Fake-B"], calls);
    }

    // Runs the restart script as it is, in Windows PowerShell with no window, but with the service class replaced by a fake that holds
    // the state of each service in a table and writes one line for each call. Nothing of this PC's services is touched: the text is
    // checked for the real class before it runs. The calls returned are the Stop and Start the script made; waiting changes nothing here.
    private static (int Exit, List<string> Calls) RunRestartAgainstFakes(string[] names, string afterStart)
    {
        const string real = "[ServiceProcess.ServiceController]::new($n)";
        string script = RightsScripts.Restart(names);
        Assert.Equal(2, (script.Length - script.Replace(real, "").Length) / real.Length);
        string fakeScript = script.Replace(real, "(New-Fake $n)");
        Assert.DoesNotContain("ServiceController", fakeScript);

        string states = string.Join(";", names.Select(n => $"'{n}'='Running'"));
        string prelude = $$"""
            $global:st=@{ {{states}} };
            function New-Fake($n){
              $o=New-Object PSObject -Property @{N=$n};
              $o|Add-Member ScriptProperty Status {$global:st[$this.N]};
              $o|Add-Member ScriptMethod Stop {'Stop '+$this.N;$global:st[$this.N]='Stopped'};
              $o|Add-Member ScriptMethod Start {'Start '+$this.N;$global:st[$this.N]='Running';$n=$this.N; {{afterStart}} };
              $o|Add-Member ScriptMethod WaitForStatus {param($w,$t)};
              $o};
            """.ReplaceLineEndings(" ");
        var info = new ProcessStartInfo(Elevation.PowerShell,
            "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(prelude + fakeScript)))
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var process = Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Split(["\r", "\n"], StringSplitOptions.RemoveEmptyEntries).ToList());
    }

    // ---- the registry script: its changes travel as one compressed text, so the data is read out of that ----

    private static string RegistryScript(params RegOp[] ops) => RightsScripts.ChangeRegistry(RegistryChange.ScriptText(ops));

    private static List<string[]> RegistryLines(string script)
    {
        string packed = Regex.Match(script, @"FromBase64String\('([A-Za-z0-9+/=]*)'\)").Groups[1].Value;
        using var inflate = new System.IO.Compression.DeflateStream(new MemoryStream(Convert.FromBase64String(packed)), System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(inflate, Encoding.UTF8);
        return reader.ReadToEnd().Split('\n').Select(l => l.Split('\u0001')).ToList();
    }

    [Fact]
    public void A_hostile_name_changes_the_data_of_the_registry_script_and_never_the_script()
    {
        string plain = RegistryScript(new SetValue(@"HKEY_CURRENT_USER\Software\Contoso", new RegValue("Name", RegValue.String, [1, 0])));
        string Cut(string s) => Regex.Replace(s, @"FromBase64String\('[A-Za-z0-9+/=]*'\)", "DATA");
        foreach (string name in Hostile.Where(n => !n.Any(char.IsControl)))
        {
            string script = RegistryScript(new SetValue(@"HKEY_CURRENT_USER\Software\" + name, new RegValue(name, RegValue.MultiString, Encoding.Unicode.GetBytes(name))),
                new DeleteValue(@"HKEY_CURRENT_USER\Software\" + name, name));
            Assert.Equal(Cut(plain), Cut(script));
            var lines = RegistryLines(script);
            Assert.Equal(name, lines[0][3]);
            Assert.Equal("Software\\" + name, lines[1][2]);
            string line = RightsScripts.CommandLine(script);
            Assert.DoesNotContain('"', line);
            Assert.DoesNotContain('\\', line);
            Assert.DoesNotContain('\n', line);
        }
    }

    [Fact]
    public void The_registry_script_is_valid_PowerShell_calls_no_command_and_says_when_it_is_too_long_for_one_question()
    {
        var (errors, commands) = Parse([RegistryScript(new SetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", new RegValue("a", RegValue.DWord, [1, 0, 0, 0])))]);
        Assert.Equal(0, errors);
        Assert.Empty(commands);
        Assert.Contains("'C'{$null=$b.CreateSubKey($p)}", RegistryScript());   // an object left on the pipeline is formatted with commands loaded from modules

        var noise = new Random(7);
        byte[] Noise() { var b = new byte[40]; noise.NextBytes(b); return b; }
        var big = Enumerable.Range(0, 320).Select(i => (RegOp)new SetValue(@"HKEY_CURRENT_USER\Software\Contoso", new RegValue("v" + i, RegValue.Binary, Noise()))).ToArray();
        Assert.Throws<RightsTooBigException>(() => RightsScripts.CommandLine(RegistryScript(big)));
    }

    [Fact]
    public void A_name_with_a_control_character_is_not_passed_on()
    {
        foreach (string name in new[] { "a\tb", "a\nb", "a\u0001b" })
        {
            RegOp op = new SetValue(@"HKEY_CURRENT_USER\Software\x", new RegValue(name, RegValue.String, [0, 0]));
            Assert.Throws<ArgumentException>(() => RegistryChange.ScriptText([op]));
            Assert.Equal(PlanProblem.UnsupportedName, RegistryChange.Plan([op], new FakeRegistry()).Problem);
        }
    }

    // The script is run for real only where it can change nothing: it deletes a key and a value that cannot exist and copies from a key
    // that cannot exist. (Its writing is tried only in the one trial in a test machine.)
    [Fact]
    public void The_registry_script_leaves_what_is_not_there_alone_and_says_when_the_key_to_copy_is_missing()
    {
        string ghost = @"HKEY_CURRENT_USER\Software\" + Ghost + Guid.NewGuid().ToString("N");
        Assert.Equal(0, Run(RegistryScript(new DeleteKey(ghost), new DeleteValue(ghost, "x"), new DeleteKey(ghost + @"\Below")), null));
        Assert.Equal(2, Run(RegistryScript(new CopyKey(ghost, ghost + "-copy")), null));
        Assert.Null(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ghost["HKEY_CURRENT_USER\\".Length..]));
        Assert.Null(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ghost["HKEY_CURRENT_USER\\".Length..] + "-copy"));
    }

    // Runs a script as the current user, with no rights and no window. Only scripts that name a ghost are ever run.
    private static int RunPlain(string script, string? pathFirst = null)
    {
        Assert.Contains(Ghost, string.Join(' ', DataIn(script)));
        return Run(script, pathFirst);
    }

    // The one script run without a ghost: a copy of the Application log (anybody may read it); it changes nothing outside its own folder.
    private static int RunCopyOfApplicationLog(string script)
    {
        var data = DataIn(script);
        Assert.Equal("Application", data[0]);
        Assert.Equal(32, data[2].Length);   // the staging id: a guid, "N" format
        return Run(script, null);
    }

    private const string OwnFolderIn = "[IO.Path]::GetDirectoryName([Environment]::SystemDirectory),'Temp'";

    // the folder of its own that the copy of a log makes, moved from Windows' temp folder into one of the test's, and open to the
    // account that runs the test instead of to administrators
    private static string Redirected(string script, string folder)
    {
        Assert.Contains(OwnFolderIn, script);
        Assert.Contains("$h='D:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)'", script);   // the write-time folder: nothing inherited, nobody but admin/system
        Assert.Contains("+'(A;OICI;FA;;;'", script);   // the handoff folder adds only the asking user, after $h, once the write is done
        return script.Replace(OwnFolderIn, "'" + folder.Replace("'", "''") + "'")
            .Replace(";;;BA)", ";;;" + WindowsIdentity.GetCurrent().User!.Value + ")");
    }

    private static int Run(string script, string? pathFirst)
    {
        Assert.DoesNotContain(OwnFolderIn, script);   // no test may make a folder in Windows' own temp folder
        var info = new ProcessStartInfo(Elevation.PowerShell, RightsScripts.CommandLine(script))
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        if (pathFirst != null) info.Environment["PATH"] = pathFirst + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }

    // PowerShell's own parser reads the scripts: how many syntax errors, and which commands they call by name; nothing is run
    private static (int Errors, IReadOnlyList<string> Commands) Parse(IEnumerable<string> scripts)
    {
        string list = string.Join(",", scripts.Select(s => "'" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "'"));
        string probe = "$total=0;foreach($b in @(" + list + ")){$t=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($b));$k=$null;$e=$null;" +
                       "$a=[Management.Automation.Language.Parser]::ParseInput($t,[ref]$k,[ref]$e);$total+=$e.Count;" +
                       "$a.FindAll({$args[0] -is [Management.Automation.Language.CommandAst]},$true)|ForEach-Object{$_.GetCommandName()}};exit $total";
        var info = new ProcessStartInfo(Elevation.PowerShell, "-NoProfile -NonInteractive -Command -")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var process = Process.Start(info)!;
        process.StandardInput.WriteLine(probe);
        process.StandardInput.Close();
        string names = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, names.Split(["\r", "\n"], StringSplitOptions.RemoveEmptyEntries).Distinct().ToList());
    }
}
