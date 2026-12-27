using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Aedilis.Engine.Devices;
using Aedilis.Engine.Services;

namespace Aedilis.Engine.Rights;

/// <summary>The few lines of Windows PowerShell that run with administrator rights: one fixed script for each change the pages can
/// make. Nothing else of this Spoke ever runs with rights (card 4284, answer A).
///
/// A script is constant text. Whatever varies (a service's name, a file's path, a query) is put in as base64 between single quotes, so
/// it reaches the script as data and never as code, whatever characters it holds. The text holds no double quote and no backslash, so
/// Windows' reading of a command line cannot change it either. Services are started and stopped through .NET's service class, not
/// through PowerShell's commands, because those read a name as a pattern (a service named "*" would match all of them).
/// A script ends with the Windows error number as its exit code (0 is done); the pages turn it into words (<see cref="RightsOutcomes"/>).</summary>
public static class RightsScripts
{
    /// <summary>Longest command line Spoke-Aedilis hands to Windows. Windows 11 (build 26200) started a program with rights from a
    /// line of 2000, 8000 and 32000 characters; older Windows was not tried at 8000 or 32000. Raised from 2000 to 8000 (owner's
    /// decision, 25 Dec 2026). A change that needs more than 8000 is refused with <see cref="RightsTooBigException"/> and left to Windows' own tool.</summary>
    public const int MaxCommandLine = 8000;

    // no command that PowerShell loads from a module (Add-Type was one): it looks through the PATH and the user's own module folders,
    // where a user can plant a program or a module of that name
    private const string Strict = "$ErrorActionPreference='Stop';";
    private const string Decoder = "$d={[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($args[0]))};try{";
    private const string Head =
        Strict + "$null=[Reflection.Assembly]::Load('System.ServiceProcess, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a');" + Decoder;

    // Task Scheduler's own COM object, made through .NET (no command to look up); $r is the root folder's name, a backslash that the text may not hold
    private const string TaskHead =
        Strict + Decoder + "$r=[string][char]92;$s=[Activator]::CreateInstance([Type]::GetTypeFromProgID('Schedule.Service'));$s.Connect();";

    // the Windows error number out of whatever went wrong (15007: the log is not there; 1460: timed out); 1 means PowerShell gave none
    private const string Tail =
        "}catch{$e=$_.Exception;while($e.InnerException){$e=$e.InnerException};" +
        "if($e -is [ComponentModel.Win32Exception]){$n=$e.NativeErrorCode}" +
        "elseif($e -is [UnauthorizedAccessException]){$n=5}" +
        "elseif($e -is [Diagnostics.Eventing.Reader.EventLogNotFoundException]){$n=15007}" +
        "elseif($e -is [ServiceProcess.TimeoutException]){$n=1460}" +
        "else{$n=1};if(-not $n){$n=1};exit $n};exit 0";

    // Task Scheduler answers with an HRESULT, which PowerShell may turn into a .NET exception that still holds it (a missing file, access
    // denied): a Windows error number inside it (0x8007xxxx) is given as that number, any other whole (0x80041326: disabled)
    private const string TaskTail =
        "}catch{$e=$_.Exception;while($e.InnerException){$e=$e.InnerException};$n=$e.HResult;" +
        "if(($n -band 0xFFFF0000) -eq 0x80070000){$n=$n -band 0xFFFF};if(-not $n){$n=1};exit $n};exit 0";

    // the text that was compressed (Deflate) and then put in base64, so that a whole task fits the command line
    internal const string Inflater =
        "$z={[IO.StreamReader]::new([IO.Compression.DeflateStream]::new([IO.MemoryStream]::new([Convert]::FromBase64String($args[0])),[IO.Compression.CompressionMode]::Decompress),[Text.Encoding]::UTF8).ReadToEnd()};";

    // pnputil.exe, Windows' own tool, by its full name so that nothing of the user's can stand in for it
    private const string DeviceHead = Strict + Decoder + "$p=[IO.Path]::Combine([Environment]::SystemDirectory,'pnputil.exe');";

    // shared by CopyLog and ListAllTasks: makes the one folder the write happens in, straight under Windows' own folder (never
    // its Temp folder, where any program may create something of its own) -- owned by Administrators, with the asking user's own
    // share of its rights (0x1300e9) limited to looking inside it and deleting it and what is in it, never to writing into it
    private static string OwnFolder(string stagingId, string userSid) =>
        "$m=[IO.Path]::Combine([IO.Path]::GetDirectoryName([Environment]::SystemDirectory),'Spoke-Aedilis-'+" + Data(stagingId) + ");" +
        "$u=" + Data(userSid) + ";if([IO.Directory]::Exists($m)){exit 5};" +
        "$n=[Security.AccessControl.DirectorySecurity]::new();$n.SetSecurityDescriptorSddlForm('O:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;;0x1300e9;;;'+$u+')');" +
        "$null=[IO.Directory]::CreateDirectory($m,$n);";

    // gives rights on the finished file itself, never the folder, so nothing else that might be in the folder is touched; the one
    // single step that hands anything over to the asking user
    private const string HandOver =
        "$n=[Security.AccessControl.FileSecurity]::new();$n.SetSecurityDescriptorSddlForm('D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FA;;;'+$u+')','Access');" +
        "[IO.File]::SetAccessControl($p,$n)";

    // a failure once the folder exists: the script deletes it itself, while it still holds an administrator's own rights to do so
    // $o is the all-tasks copy's open file, which would keep the folder from being deleted; CopyLog has none
    private const string DropFolder = "}catch{try{$o.Close()}catch{};try{[IO.Directory]::Delete($m,$true)}catch{};throw}";

    // ends the script when the task $t is no longer the one that the page read: saving or deleting it would lose what changed since.
    // Line ends are left out, because the copy of all tasks holds them as XML does
    private static string OnlyIfStill(string xml) =>
        "if([Convert]::ToBase64String([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($t.Xml.Replace([string][char]13,''))))" +
        " -cne '" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(xml.Replace("\r", "")))) + "'){exit " + RightsOutcomes.TaskChanged + "};";

    // the task whose path was given, found from the root folder
    private const string FindTask = "$t=$s.GetFolder($r).GetTask(";

    private const string ScTool = "& ([IO.Path]::Combine([Environment]::SystemDirectory,'sc.exe')) config $n 'start=' ";
    // Stop() of .NET's service class itself stops every running service that needs this one: when one is not among those the user was
    // shown, the script ends before it has stopped anything
    private static readonly string OnlyThese =
        "foreach($n in $l){foreach($c in [ServiceProcess.ServiceController]::new($n).DependentServices){if($c.Status -ne 'Stopped' -and $l -notcontains $c.ServiceName){exit " + RightsOutcomes.OthersStarted + "}}};";
    private const string StopEach =
        "foreach($n in $l){$c=[ServiceProcess.ServiceController]::new($n);if($c.Status -ne 'Stopped'){$c.Stop();$c.WaitForStatus('Stopped','0:0:30')}};";
    // a member that something else has started again is waited for, not started twice (Windows answers 1056 and the chain would stop there)
    private const string StartEach =
        "foreach($n in $l){$c=[ServiceProcess.ServiceController]::new($n);if($c.Status -eq 'Stopped'){$c.Start()};$c.WaitForStatus('Running','0:0:30')}";

    /// <summary>Starts one service and waits until it runs.</summary>
    public static string Start(string name) =>
        Head + "$c=[ServiceProcess.ServiceController]::new(" + Data(name) + ");$c.Start();$c.WaitForStatus('Running','0:0:30')" + Tail;

    /// <summary>Stops the services in the order given and waits for each. The caller gives the running services that need the one
    /// to stop first, each before what it needs, and that one last, exactly as the user was shown them. When another service that runs needs
    /// one of them, nothing is stopped and the script ends with <see cref="RightsOutcomes.OthersStarted"/>.</summary>
    public static string Stop(IReadOnlyList<string> names) => Head + List(names) + OnlyThese + StopEach + Tail;

    /// <summary>Stops the services as <see cref="Stop"/> does, then starts them again in the opposite order.</summary>
    public static string Restart(IReadOnlyList<string> names) =>
        Head + List(names) + OnlyThese + StopEach + "[array]::Reverse($l);" + StartEach + Tail;

    /// <summary>Sets a service's startup type with Windows' own sc.exe, which is the only tool that can set Automatic (delayed start).</summary>
    /// <exception cref="ArgumentException">The name holds a double quote or a control character, which sc.exe's command line cannot carry.</exception>
    public static string SetStartup(string name, StartKind kind)
    {
        RequireNameForSc(name);
        string word = kind switch
        {
            StartKind.Automatic => "auto",
            StartKind.AutomaticDelayed => "delayed-auto",
            StartKind.Manual => "demand",
            StartKind.Disabled => "disabled",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only Automatic, Automatic (delayed), Manual and Disabled can be set."),
        };
        return Head + "$n=" + Data(name) + ";$o=" + ScTool + "'" + word + "';exit $LASTEXITCODE" + Tail;
    }

    /// <summary>Sets the startup type to Manual and starts the service: the way out of Windows' "disabled" refusal (error 1058).</summary>
    /// <exception cref="ArgumentException">As for <see cref="SetStartup"/>.</exception>
    public static string SetManualAndStart(string name)
    {
        RequireNameForSc(name);
        return Head + "$n=" + Data(name) + ";$o=" + ScTool + "'demand';if($LASTEXITCODE -ne 0){exit $LASTEXITCODE};" +
               "$c=[ServiceProcess.ServiceController]::new($n);$c.Start();$c.WaitForStatus('Running','0:0:30')" + Tail;
    }

    /// <summary>Copies the events of a log that match a query into a new .evtx file. The folder the export happens in is made straight
    /// under Windows' own folder, not its Temp folder: in that root folder itself only an administrator may create anything, so
    /// no same-user program can plant a folder of its own first. The folder's owner is Administrators and its rights
    /// name only administrators, the system, and the asking user (<paramref name="userSid"/>) — and that user's own share of the
    /// rights lets them look inside the folder and delete it and what is in it, nothing more: they cannot write into it, replace it, or put anything
    /// beside the file while the export is under way. Only once the export has finished are rights given on the finished file itself
    /// (never the folder, so nothing else that might be in the folder is touched); that is the one single step that hands anything
    /// over. The folder is refused outright if it already exists, rather than trusting
    /// whatever rights it was given by whoever made it first, and is named from <paramref name="stagingId"/> (picked by the asking
    /// process) and Windows' own system directory, never from the caller-supplied path this script does not take. A failure once the
    /// folder exists has the script delete it itself, while it still holds an administrator's own rights to do so; it is the Spoke
    /// itself, with its own now-limited rights, that moves the finished file out and deletes the folder afterwards.</summary>
    public static string CopyLog(string log, string query, string stagingId, string userSid) =>
        Head + "$l=" + Data(log) + ";$q=" + Data(query) + ";" + OwnFolder(stagingId, userSid) +
        "try{" +
        "$p=[IO.Path]::Combine($m,'log.evtx');" +
        "[Diagnostics.Eventing.Reader.EventLogSession]::GlobalSession.ExportLog($l,'LogName',$q,$p);" +
        HandOver +
        DropFolder + Tail;

    /// <summary>Starts a task now. <paramref name="path"/> is its folder and name, \Folder\Name.</summary>
    public static string RunTask(string path) => TaskHead + FindTask + Data(path) + ");$null=$t.Run($null)" + TaskTail;

    /// <summary>Ends a task that is running.</summary>
    public static string EndTask(string path) => TaskHead + FindTask + Data(path) + ");$t.Stop(0)" + TaskTail;

    /// <summary>Switches a task on or off: a disabled task stays, and no trigger starts it.</summary>
    public static string SetTaskEnabled(string path, bool enabled) =>
        TaskHead + FindTask + Data(path) + ");$t.Enabled=" + (enabled ? "$true" : "$false") + TaskTail;

    /// <summary>Deletes a task. There is no way back from Task Scheduler's side: the page saves the task's XML first, and a task that is
    /// no longer <paramref name="xml"/> is left alone (<see cref="RightsOutcomes.TaskChanged"/>).</summary>
    public static string DeleteTask(string path, string xml) =>
        TaskHead + "$p=" + Data(path) + ";$i=$p.LastIndexOf($r,[StringComparison]::Ordinal);" +
        "$f=$s.GetFolder($(if($i -gt 0){$p.Substring(0,$i)}else{$r}));$t=$f.GetTask($p.Substring($i+1));" + OnlyIfStill(xml) +
        "$f.DeleteTask($p.Substring($i+1),0)" + TaskTail;

    /// <summary>Makes a task from its XML, or replaces the one that is there when <paramref name="replaces"/> gives its XML as the page
    /// read it; a task that is no longer that is left alone (<see cref="RightsOutcomes.TaskChanged"/>). The XML travels
    /// compressed on the command line, never in a file that the user could swap between Windows' question and the run; a task that does
    /// not fit is refused with <see cref="RightsTooBigException"/> when the line is made. <paramref name="userId"/> and
    /// <paramref name="logon"/> (3: the signed-in user's session, 5: a service account such as SYSTEM) are what Windows needs besides the XML.
    /// A folder that is not there is made.</summary>
    public static string RegisterTask(string path, string xml, string? replaces, string userId, int logon) =>
        TaskHead + Inflater + "$x=(& $z '" + Deflated(xml) + "');$p=" + Data(path) + ";$i=$p.LastIndexOf($r,[StringComparison]::Ordinal);" +
        "$g=$(if($i -gt 0){$p.Substring(0,$i)}else{$r});try{$f=$s.GetFolder($g)}catch{$f=$s.GetFolder($r).CreateFolder($g)};" +
        (replaces == null ? "" : "$t=$f.GetTask($p.Substring($i+1));" + OnlyIfStill(replaces)) +
        "$null=$f.RegisterTask($p.Substring($i+1),$x," + (replaces == null ? 2 : 4) + "," + Data(userId) + ",$null," + logon + ",$null)" + TaskTail;

    /// <summary>Writes every task of this PC, the ones that only an administrator may see too, into a new XML file that the Spoke reads
    /// without rights: a <c>&lt;Tasks&gt;</c> with a <c>&lt;T&gt;</c> for each, holding in this order the path, state number, last run, last result,
    /// next run, description, author, account, run level and the task's own XML. A task that closes itself off while it is read is left out.
    ///
    /// As <see cref="CopyLog"/>: the folder the write happens in is made straight under Windows' own folder, owned by
    /// Administrators, with the asking user's own share of its rights (<paramref name="userSid"/>) limited to looking inside it and
    /// deleting it — never to writing into it — until rights are given on the finished file itself, the one step that hands anything
    /// over. Named from <paramref name="stagingId"/> (picked by the asking process) and Windows' own system directory; refused
    /// outright if already there, rather than reusing whatever rights it was given by whoever made it first. A failure at either step
    /// — the write itself, or giving rights on the file — has the script delete the folder itself while it still can; it is the
    /// Spoke itself, with its own now-limited rights, that moves the copy out and deletes the folder afterwards.</summary>
    public static string ListAllTasks(string stagingId, string userSid) =>
        TaskHead + OwnFolder(stagingId, userSid) +
        "try{" +
        "$p=[IO.Path]::Combine($m,'tasks.xml');$o=[IO.File]::Open($p,'CreateNew','Write');$w=[Xml.XmlWriter]::Create($o);$w.WriteStartElement('Tasks');" +
        "$q={param($x)try{[Xml.XmlConvert]::VerifyXmlChars([string]$x)}catch{''}};" +
        "$f={param($g)foreach($t in $g.GetTasks(1)){try{$i=$t.Definition;$a=$i.RegistrationInfo;$k=$i.Principal;" +
        "$v=@($t.Path,[int]$t.State,$t.LastRunTime.ToString('o'),$t.LastTaskResult,$t.NextRunTime.ToString('o'),$a.Description,$a.Author,$(if($k.UserId){$k.UserId}else{$k.GroupId}),$k.RunLevel,$t.Xml);" +
        "$w.WriteStartElement('T');foreach($x in $v){$w.WriteElementString('v',(& $q $x))};$w.WriteEndElement()}catch{}};" +
        "foreach($c in $g.GetFolders(0)){& $f $c}};& $f $s.GetFolder($r);$w.WriteEndElement();$w.Close();$o.Close();" +
        HandOver +
        DropFolder + TaskTail;

    /// <summary>Switches a device on or off with Windows' own pnputil.exe. Windows refuses a device that the system cannot do without.</summary>
    /// <exception cref="ArgumentException">The instance id could be read as an option of pnputil, or holds a double quote or control character.</exception>
    public static string SetDeviceEnabled(string instanceId, bool enabled)
    {
        RequireInstanceId(instanceId);
        return DeviceHead + "$n=" + Data(instanceId) + ";$o=& $p '" + (enabled ? "/enable-device" : "/disable-device") + "' $n;exit $LASTEXITCODE" + Tail;
    }

    /// <summary>Removes a device (Device Manager's Uninstall device) and, when <paramref name="driverPackage"/> is given, then deletes that
    /// package from the driver store, which Windows refuses while another device uses it: the device stays removed and the script ends
    /// with <see cref="RightsOutcomes.DriverPackageKept"/>, or <see cref="RightsOutcomes.DriverPackageKeptRestart"/>. A restart that Windows asks for (3010) is the exit code when all else worked.</summary>
    /// <exception cref="ArgumentException">As for <see cref="SetDeviceEnabled"/>, or the package is not a name such as oem12.inf.</exception>
    public static string UninstallDevice(string instanceId, string? driverPackage)
    {
        RequireInstanceId(instanceId);
        if (driverPackage != null && !DeviceEntry.IsOwnPackage(driverPackage))
            throw new ArgumentException("Only a package that was added to the driver store (oem12.inf) can be deleted.", nameof(driverPackage));
        string delete = driverPackage == null ? "" :
            "$o=& $p '/delete-driver' " + Data(driverPackage) + ";$f=$LASTEXITCODE;if($f -ne 0 -and $f -ne 3010){if($e -eq 3010){exit " + RightsOutcomes.DriverPackageKeptRestart + "};exit " + RightsOutcomes.DriverPackageKept + "};$e=[Math]::Max($e,$f);";
        return DeviceHead + "$n=" + Data(instanceId) + ";$o=& $p '/remove-device' $n;$e=$LASTEXITCODE;if($e -ne 0 -and $e -ne 3010){exit $e};" + delete + "exit $e" + Tail;
    }

    /// <summary>Asks Windows to look for hardware that was added or removed (Device Manager's Scan for hardware changes).</summary>
    public static string ScanDevices() => DeviceHead + "$o=& $p '/scan-devices';exit $LASTEXITCODE" + Tail;

    /// <summary>Puts back the driver that a device had before its present one (Device Manager's Roll Back Driver), with Windows' own
    /// DiRollbackDriver and no window. The call is made through a method that the script emits itself, because PowerShell has no command
    /// for it and Add-Type would look through folders that the user may write to. Windows answers 259 (ERROR_NO_MORE_ITEMS) for a device
    /// with no earlier driver, and then changes nothing; a restart that is needed is the exit code 3010.</summary>
    /// <exception cref="ArgumentException">As for <see cref="SetDeviceEnabled"/>.</exception>
    public static string RollBackDriver(string instanceId)
    {
        RequireInstanceId(instanceId);
        return Strict + Decoder +
               "$t=[AppDomain]::CurrentDomain.DefineDynamicAssembly([Reflection.AssemblyName]::new('w'),'Run').DefineDynamicModule('m').DefineType('T','Public');" +
               "$f={param($l,$n,$r,$a)$b=$t.DefinePInvokeMethod($n,$l,'Public,Static,PinvokeImpl','Standard',$r,$a,'Winapi','Unicode');$b.SetImplementationFlags('PreserveSig')};" +
               "$i=[IntPtr];$u=[uint32];$o=[bool];" +
               "& $f 'kernel32.dll' 'GetLastError' ([int]) ([Type[]]@());" +
               "& $f 'setupapi.dll' 'SetupDiCreateDeviceInfoList' $i ([Type[]]@($i,$i));" +
               "& $f 'setupapi.dll' 'SetupDiOpenDeviceInfoW' $o ([Type[]]@($i,[string],$i,$u,$i));" +
               "& $f 'newdev.dll' 'DiRollbackDriver' $o ([Type[]]@($i,$i,$i,$u,$i));" +
               "$c=$t.CreateType();$m=[Runtime.InteropServices.Marshal];$z=$(if([IntPtr]::Size -eq 8){32}else{28});$g=$m::AllocHGlobal($z);$m::WriteInt32($g,0,$z);$q=$m::AllocHGlobal(4);$m::WriteInt32($q,0,0);" +
               "$s=$c::SetupDiCreateDeviceInfoList([IntPtr]::Zero,[IntPtr]::Zero);" +
               // the error is read at once with the real GetLastError: the one that .NET keeps for a call (SetLastError) was not kept for a method made like this
               // a failure whose number was lost (0) must still end as a failure
               "$k=$c::SetupDiOpenDeviceInfoW($s," + Data(instanceId) + ",[IntPtr]::Zero,0,$g);$e=$c::GetLastError();if(-not $e){$e=1};if(-not $k){exit $e};" +
               "$k=$c::DiRollbackDriver($s,$g,[IntPtr]::Zero,1,$q);$e=$c::GetLastError();if(-not $e){$e=1};if(-not $k){exit $e};" +
               "if($m::ReadInt32($q) -ne 0){exit 3010}" + Tail;
    }

    /// <summary>Makes the changes of <see cref="RegistryChange.ScriptText"/> to the registry, in that order, with .NET's own registry
    /// class: every name and value reaches it as data. The text travels compressed on the command line (nothing is read from a file that
    /// the user could swap), so a change that does not fit is refused with <see cref="RightsTooBigException"/>. The script stops at the
    /// first change that fails; 2 is a key that is not there, 183 a key that is there already (a copy never writes over one), 5 is
    /// Windows' refusal and 1 anything else. It is kept short, because the data has to fit in what the script leaves of the 2000 characters.
    /// Nothing may be left on the pipeline (hence <c>$null=</c>): PowerShell would format it with commands that it loads from modules.</summary>
    public static string ChangeRegistry(string changes) =>
        "try{$c={param($s,$t)foreach($n in $s.GetValueNames()){$t.SetValue($n,$s.GetValue($n,$null,'DoNotExpandEnvironmentNames'),$s.GetValueKind($n))};" +
        "foreach($n in $s.GetSubKeyNames()){& $c ($s.OpenSubKey($n)) ($t.CreateSubKey($n))}};" +
        "foreach($l in [IO.StreamReader]::new([IO.Compression.DeflateStream]::new([IO.MemoryStream]::new([Convert]::FromBase64String('" + Deflated(changes) + "')),[IO.Compression.CompressionMode]0)).ReadToEnd().Split([char]10)){" +
        "$f=$l.Split([char]1);$b=[Microsoft.Win32.Registry]::($f[1]);$p=$f[2];$n=$f[3];$t=[int]$f[4];$v=[Convert]::FromBase64String($f[5]);" +
        "$g=[Text.Encoding]::Unicode.GetString($v).TrimEnd([char]0);" +
        "switch($f[0]){'C'{$null=$b.CreateSubKey($p)}'K'{$b.DeleteSubKeyTree($p,$false)}" +
        "'V'{$k=$b.OpenSubKey($p,$true);if($k){$k.DeleteValue($n,$false)}}" +
        "'P'{$s=$b.OpenSubKey($p);if(-not $s){exit 2};if($b.OpenSubKey($n)){exit 183};& $c $s ($b.CreateSubKey($n))}" +
        "default{if($t -eq 4){$o=[BitConverter]::ToInt32($v,0)}elseif($t -eq 11){$o=[BitConverter]::ToInt64($v,0)}elseif($t -eq 7){$o=$g.Split([char]0)}" +
        "elseif($t -in 1,2){$o=$g}else{$o=$v};$b.CreateSubKey($p).SetValue($n,$o,$t)}}}" +
        "}catch{$e=$_.Exception;while($e.InnerException){$e=$e.InnerException};$n=1;if($e -is [UnauthorizedAccessException] -or $e -is [Security.SecurityException]){$n=5};exit $n};exit 0";

    /// <summary>The arguments for Windows PowerShell that run a script above.</summary>
    /// <exception cref="RightsTooBigException">The command line would be longer than <see cref="MaxCommandLine"/>.</exception>
    public static string CommandLine(string script)
    {
        string line = "-NoProfile -NonInteractive -WindowStyle Hidden -Command " + script;
        return line.Length <= MaxCommandLine ? line : throw new RightsTooBigException(line.Length);
    }

    private static string List(IReadOnlyList<string> names) =>
        "$l=@(@(" + string.Join(",", names.Select(n => "'" + Base64(n) + "'")) + ")|ForEach-Object{& $d $_});";

    private static string Data(string value) => "(& $d '" + Base64(value) + "')";

    private static string Base64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static string Deflated(string value)
    {
        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
            deflate.Write(Encoding.UTF8.GetBytes(value));
        return Convert.ToBase64String(packed.ToArray());
    }

    // pnputil takes the instance id as an argument: one that starts with / or - would be read as an option, and one that ends in a
    // backslash and holds a space reaches it as another id (PowerShell 5.1 puts quotes round it, and the backslash then escapes the last one)
    private static void RequireInstanceId(string id)
    {
        if (id.Length == 0 || id[0] is '/' or '-' || id[^1] == '\\' || id.Any(c => c == '"' || char.IsControl(c)))
            throw new ArgumentException("The instance id could be read as an option of pnputil, or holds a character that its command line cannot carry.", nameof(id));
    }

    private static void RequireNameForSc(string name)
    {
        if (name.Length == 0 || name.Any(c => c == '"' || char.IsControl(c)))
            throw new ArgumentException("The service's name holds a character that sc.exe's command line cannot carry.", nameof(name));
    }
}

/// <summary>A change needs a longer command line than this Spoke hands to Windows (many services need the one to stop).</summary>
public sealed class RightsTooBigException(int length) : Exception($"The command line would be {length} characters long.");
