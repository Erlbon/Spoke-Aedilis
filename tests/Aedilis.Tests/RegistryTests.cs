using System.IO.Compression;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Aedilis.Engine;
using Aedilis.Engine.RegistryData;
using Aedilis.Engine.Rights;
using Aedilis.Pages;
using Microsoft.Win32;

namespace Aedilis.Tests;

/// <summary>A registry made up for the tests: keys with values, a key that is closed, and a count of what was read.</summary>
internal sealed class FakeRegistry : IRegistryExact
{
    private readonly Dictionary<string, ValuesRead> _keys = new(StringComparer.OrdinalIgnoreCase) { [""] = new ValuesRead([]) };
    private readonly Dictionary<string, List<RegValue>> _exact = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public KeyPermissions? Permissions { get; set; }

    /// <summary>The exact values of a key, for the changes that count, back up and edit.</summary>
    public FakeRegistry Exact(string path, params RegValue[] values)
    {
        if (!_keys.ContainsKey(path)) Key(path);
        _exact[path] = values.ToList();
        return this;
    }

    public bool KeyExists(string path) => _keys.ContainsKey(path);

    /// <summary>Keys that Windows keeps closed to this program.</summary>
    public HashSet<string> Closed { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Readable(string path) => !Closed.Contains(path);

    public HashSet<string> Links { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsLink(string path) => Links.Contains(path);

    public IReadOnlyList<RegValue> ValuesOf(string path) => _exact.TryGetValue(path, out var v) ? v : [];

    public IReadOnlyList<string> SubKeys(string path) => Children(path).Select(c => c.Name).ToList();

    public KeyPermissions? PermissionsOf(string path) => Permissions;

    public List<string> ChildReads { get; } = [];
    public List<string> ValueReads { get; } = [];

    /// <summary>While it is set, reading the keys below a path that starts with <see cref="HoldAt"/> waits for it.</summary>
    public ManualResetEventSlim? Hold { get; set; }
    public string HoldAt { get; set; } = "";
    public ManualResetEventSlim Waiting { get; } = new(false);

    public FakeRegistry Key(string path, params RegistryValueEntry[] values) => Key(path, new ValuesRead(values));

    public FakeRegistry Key(string path, ValuesRead values)
    {
        for (int cut = path.IndexOf('\\'); cut > 0; cut = path.IndexOf('\\', cut + 1)) _keys.TryAdd(path[..cut], new ValuesRead([]));
        var all = values.Values.ToList();
        if (!values.Refused && !all.Any(v => v.Name.Length == 0)) all.Add(new RegistryValueEntry("", RegistryValueKind.String, "", NotSet: true));   // as Windows' reader does
        _keys[path] = values with { Values = all.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList() };
        return this;
    }

    public IReadOnlyList<RegistryChild> Children(string path)
    {
        lock (_lock) ChildReads.Add(path);
        if (Hold != null && path.StartsWith(HoldAt, StringComparison.OrdinalIgnoreCase))
        {
            Waiting.Set();
            Hold.Wait();
        }
        string prefix = path.Length == 0 ? "" : path + @"\";
        return _keys.Keys.Where(k => k.Length > prefix.Length && k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !k[prefix.Length..].Contains('\\'))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Select(k => new RegistryChild(k[prefix.Length..], _keys.Keys.Any(o => o.StartsWith(k + @"\", StringComparison.OrdinalIgnoreCase)))).ToList();
    }

    public ValuesRead Values(string path)
    {
        lock (_lock) ValueReads.Add(path);
        return _keys.TryGetValue(path, out var read) ? read : new ValuesRead([]);
    }
}

[Collection("UI")]
public class RegistryTests
{
    public RegistryTests() => Texts.Language = "en";

    internal static RegistryValueEntry Value(string name, RegistryValueKind kind, string data) => new(name, kind, data);

    internal static FakeRegistry MadeUp() => new FakeRegistry()
        .Key("HKEY_CURRENT_USER")
        .Key(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso")
        .Key(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Other")
        .Key(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool",
            Value("", RegistryValueKind.String, "The tool"),
            Value("Version", RegistryValueKind.DWord, "0x0000000a (10)"),
            Value("Path", RegistryValueKind.ExpandString, @"%ProgramFiles%\Contoso\Tool"),
            Value("Blob", RegistryValueKind.Binary, "de ad be ef"),
            Value("Names", RegistryValueKind.MultiString, "alpha beta"))
        .Key(@"HKEY_LOCAL_MACHINE\SOFTWARE\Fabrikam")
        .Key(@"HKEY_LOCAL_MACHINE\SAM", new ValuesRead([], Refused: true))
        .Key(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Contoso")
        .Key(@"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet001\Services\Contoso")
        .Key("HKEY_USERS");

    [Theory]
    [InlineData(@"HKEY_LOCAL_MACHINE\SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE")]
    [InlineData(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\", @"HKEY_LOCAL_MACHINE\SOFTWARE")]
    [InlineData(@" hklm\software\Contoso ", @"HKEY_LOCAL_MACHINE\software\Contoso")]
    [InlineData("HKCU", "HKEY_CURRENT_USER")]
    [InlineData("hkcr", "HKEY_CLASSES_ROOT")]
    [InlineData("Computer", null)]
    [InlineData(@"SOFTWARE\Contoso", null)]
    [InlineData("", null)]
    public void A_typed_path_is_turned_into_the_form_the_page_uses_or_refused(string typed, string? path) => Assert.Equal(path, RegistryPath.Normalise(typed));

    [Fact]
    public void Windows_registry_is_read_without_rights_and_a_key_that_is_closed_to_a_plain_user_is_said_to_be()
    {
        var reader = new RegistryReader();
        string version = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        Assert.Equal(RegistryPath.Hives, reader.Children("").Select(c => c.Name));
        Assert.Contains(reader.Children("HKEY_LOCAL_MACHINE"), c => c.Name == "SOFTWARE" && c.HasChildren);
        var values = reader.Values(version).Values;
        Assert.Contains(values, v => v.Name == "ProductName" && v.Kind == RegistryValueKind.String && v.Data.Length > 0);
        Assert.Contains(values, v => v.Kind == RegistryValueKind.DWord && v.Data.StartsWith("0x") && v.Data.EndsWith(")"));
        Assert.Contains(values, v => v.Name == "" && v.NotSet);
        Assert.Equal(values.Select(v => v.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase), values.Select(v => v.Name));

        bool administrator = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        if (!administrator)
        {
            var closed = reader.Values(@"HKEY_LOCAL_MACHINE\SAM\SAM");
            Assert.True(closed.Refused);
            Assert.Empty(closed.Values);
        }
        var hits = new List<RegistryHit>();
        Assert.Equal(FindEnd.Finished, RegistryFinder.Find(reader, [version], "productname", new FindWhere(false, true, false), hits.Add, _ => { }, CancellationToken.None));
        Assert.Contains(hits, h => h.Key == version && h.ValueName == "ProductName");

        Assert.Empty(reader.Children(@"HKEY_LOCAL_MACHINE\SOFTWARE\Aedilis-no-such-key"));
        Assert.False(reader.Values(@"HKEY_LOCAL_MACHINE\SOFTWARE\Aedilis-no-such-key").Refused);
    }

    [Fact]
    public Task Nothing_is_read_until_a_key_is_opened_and_a_path_opens_the_keys_on_the_way_and_shows_the_values() => UiThread.Run(async () =>
    {
        var fake = MadeUp();
        var page = new RegistryPage(false, fake);
        await page.LoadAsync();
        Assert.Equal(new[] { "" }, fake.ChildReads);
        Assert.Empty(fake.ValueReads);
        Assert.Equal(new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE", "HKEY_USERS" }, page.Tree.Items.OfType<TreeViewItem>().Select(i => (string)i.Header));

        Assert.True(await page.GoToAsync(@"HKEY_LOCAL_MACHINE\software\CONTOSO\Tool"));

        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool", page.Picked);   // the key's own spelling
        Assert.Equal(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool", page.AddressBox.Text);
        Assert.DoesNotContain("HKEY_CURRENT_USER", fake.ChildReads);
        Assert.Equal(new[] { "(Default)", "Blob", "Names", "Path", "Version" }, page.ValueList.Items.OfType<RegistryPage.ValueRow>().Select(r => r.Name));
        Assert.Equal("REG_EXPAND_SZ", page.ValueList.Items.OfType<RegistryPage.ValueRow>().Single(r => r.Name == "Path").Type);
        Assert.Equal(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool: 5 values", page.Status.Text);

        page.ValueList.SelectedIndex = 3;
        Assert.Equal(@"%ProgramFiles%\Contoso\Tool", page.DataText.Text);
    });

    [Fact]
    public Task A_key_without_a_default_value_shows_it_as_not_set_and_a_closed_key_says_so_and_a_missing_key_is_said() => UiThread.Run(async () =>
    {
        var page = new RegistryPage(false, MadeUp());
        await page.LoadAsync();

        await page.GoToAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso");
        page.ValueList.SelectedIndex = 0;
        Assert.Equal("(value not set)", page.DataText.Text);

        await page.GoToAsync(@"HKEY_LOCAL_MACHINE\SAM");
        Assert.Empty(page.ShownValues);
        Assert.Contains("keeps this key closed", page.Notice.Text);
        Assert.Equal(@"Computer\HKEY_LOCAL_MACHINE\SAM: closed to this program", page.Status.Text);
        Assert.Equal(Visibility.Visible, page.Notice.Visibility);

        Assert.False(await page.GoToAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Nope\Deeper"));
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE", page.Picked);
        Assert.Equal(@"There is no key Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Nope\Deeper.", page.Status.Text);
    });

    [Fact]
    public Task The_address_box_goes_to_a_typed_path_in_Registry_Editor_s_form_and_says_when_it_is_not_a_path() => UiThread.Run(async () =>
    {
        var page = new RegistryPage(false, MadeUp());
        await page.LoadAsync();

        page.AddressBox.Text = @"Computer\hklm\software\contoso\";
        PageActions.Click(page.GoButton);
        await Until(() => page.Picked != null && page.Status.Text.Contains("values"));
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", page.Picked);

        page.AddressBox.Text = @"SOFTWARE\Contoso";
        PageActions.Click(page.GoButton);
        Assert.StartsWith("A path starts with a hive", page.Status.Text);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", page.Picked);
    });

    [Fact]
    public Task A_search_runs_from_the_picked_key_or_every_hive_and_finds_keys_value_names_and_data_but_not_binary() => UiThread.Run(async () =>
    {
        var page = new RegistryPage(false, MadeUp());
        await page.LoadAsync();

        await page.FindAsync();
        Assert.StartsWith("Type a word to find", page.Status.Text);
        Assert.Equal(Visibility.Collapsed, page.ResultsPane.Visibility);

        page.FindBox.Text = "contoso";
        await page.FindAsync();

        Assert.Equal(new[]
        {
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", HitKind.KeyName),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool", HitKind.ValueData),
            (@"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet001\Services\Contoso", HitKind.KeyName),   // CurrentControlSet is the same keys again
        }, page.Found.Select(h => (h.Key, h.Kind)));
        Assert.Equal(Visibility.Visible, page.ResultsPane.Visibility);
        Assert.Equal("Finished from all hives except HKEY_CLASSES_ROOT and HKEY_CURRENT_CONFIG, which show what the others hold: 3 found.", page.Status.Text);

        await page.GoToAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool");
        page.FindBox.Text = "beef";   // only the binary value holds it
        await page.FindAsync();
        Assert.Empty(page.Found);
        page.FindBox.Text = "ver";
        page.DataToggle.IsChecked = false;
        await page.FindAsync();
        Assert.Equal(new[] { HitKind.ValueName }, page.Found.Select(h => h.Kind));
        Assert.Equal("Version", page.Found[0].ValueName);
    });

    [Fact]
    public Task A_hit_in_the_list_takes_the_tree_to_its_key_and_picks_its_value() => UiThread.Run(async () =>
    {
        var page = new RegistryPage(false, MadeUp());
        await page.LoadAsync();
        page.FindBox.Text = "Names";
        page.KeyNamesToggle.IsChecked = false;
        page.DataToggle.IsChecked = false;
        await page.FindAsync();

        page.ResultList.SelectedIndex = 0;
        await Until(() => page.PickedValue?.Name == "Names");

        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool", page.Picked);
        Assert.Equal("Names", page.PickedValue?.Name);
        Assert.Equal("alpha beta", page.DataText.Text);
    });

    [Fact]
    public Task A_search_can_be_stopped_and_says_how_far_it_got() => UiThread.Run(async () =>
    {
        using var hold = new ManualResetEventSlim(false);
        var fake = MadeUp();
        fake.Hold = hold;
        fake.HoldAt = @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso";
        var page = new RegistryPage(false, fake);
        await page.LoadAsync();
        await page.GoToAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE");
        page.FindBox.Text = "contoso";

        var finding = page.FindAsync();
        Assert.True(await Task.Run(() => fake.Waiting.Wait(TimeSpan.FromSeconds(10))));
        Assert.Equal(Visibility.Visible, page.StopButton.Visibility);
        PageActions.Click(page.StopButton);
        hold.Set();
        await finding;

        Assert.StartsWith("Stopped from Computer", page.Status.Text);
        Assert.Equal(Visibility.Collapsed, page.StopButton.Visibility);
        Assert.True(page.FindButton.IsEnabled);

        PageActions.Click(page.CloseResultsButton);
        Assert.Equal(Visibility.Collapsed, page.ResultsPane.Visibility);
    });

    [Fact]
    public void A_search_stops_by_itself_at_the_most_matches()
    {
        var many = new FakeRegistry();
        for (int i = 0; i < RegistryFinder.MostHits + 50; i++) many.Key($@"HKEY_CURRENT_USER\match{i:D4}");
        var hits = new List<RegistryHit>();

        var end = RegistryFinder.Find(many, ["HKEY_CURRENT_USER"], "match", new FindWhere(), hits.Add, _ => { }, CancellationToken.None);

        Assert.Equal(FindEnd.TooMany, end);
        Assert.Equal(RegistryFinder.MostHits, hits.Count);
    }

    [Fact]
    public Task The_value_and_key_can_be_copied_by_their_buttons_which_wait_for_a_pick() => UiThread.Run(async () =>
    {
        var page = new RegistryPage(false, MadeUp());
        await page.LoadAsync();
        Assert.False(page.CopyPathButton.IsEnabled);
        Assert.False(page.CopyValueButton.IsEnabled);

        await page.GoToAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool");
        Assert.True(page.CopyPathButton.IsEnabled);
        Assert.False(page.CopyValueButton.IsEnabled);
        page.ValueList.SelectedIndex = 1;
        Assert.True(page.CopyNameButton.IsEnabled);
        Assert.True(page.CopyValueButton.IsEnabled);
    });

    [Fact]
    public Task Refresh_reads_the_tree_again_and_goes_back_to_the_picked_key() => UiThread.Run(async () =>
    {
        var fake = MadeUp();
        var page = new RegistryPage(false, fake);
        await page.LoadAsync();
        await page.GoToAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool");
        fake.Key(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Added");

        await page.RefreshAsync();

        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool", page.Picked);
        var contoso = (TreeViewItem)((TreeViewItem)((TreeViewItem)page.Tree.Items[1]).Items[1]).Items[0];   // HKLM, SOFTWARE (after SAM), Contoso
        Assert.Contains(contoso.Items.OfType<TreeViewItem>(), i => (string)i.Header == "Added");
    });

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++) await Task.Delay(50);
        Assert.True(done(), "the page did not get there");
    }

    // ---- changes: the .reg text, the counting and the copy; nothing here touches Windows' registry ----

    private static RegValue Str(string name, string text) => new(name, RegValue.String, Encoding.Unicode.GetBytes(text + "\0"));

    private static RegValue Dword(string name, uint number) => new(name, RegValue.DWord, BitConverter.GetBytes(number));

    private const string Tool = @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool";
    private const string OtherKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Other";

    private static FakeRegistry WithExact() => MadeUp()
        .Exact(Tool, Str("", "The tool"), Dword("Version", 10), Str("Path", @"%ProgramFiles%\Contoso"))
        .Exact(OtherKey, Str("A", "1"), Str("B", "2"))
        .Exact(OtherKey + @"\Deeper", Dword("C", 3));

    private static string Seen(RegValue v) => $"{v.Name}|{v.Type}|{Convert.ToHexString(v.Bytes)}";

    [Fact]
    public void A_reg_file_written_and_read_again_gives_the_same_values_of_every_type()
    {
        RegValue[] values =
        [
            Str("", "default"), Str("with \"quote\" and \\ slash", "C:\\Program Files\\x \"y\""), Str("lines", "a\r\nb"), Dword("d", 0xFFFFFFFE),
            new("q", RegValue.QWord, BitConverter.GetBytes(0x1122334455667788UL)), new("e", RegValue.ExpandString, Encoding.Unicode.GetBytes("%PATH%\0")),
            new("m", RegValue.MultiString, Encoding.Unicode.GetBytes("one\0two\0\0")), new("b", RegValue.Binary, [0xDE, 0xAD, 0, 1]), new("empty", RegValue.Binary, []),
            new("none", RegValue.None, [9]),
        ];
        string text = RegFile.Write([(Tool, values)]);

        var ops = RegFile.Parse(text);

        Assert.Equal(new CreateKey(Tool), ops[0]);
        Assert.Equal(values.Select(Seen).Order(), ops.OfType<SetValue>().Select(o => Seen(o.Value)).Order());
        Assert.All(ops.OfType<SetValue>(), o => Assert.Equal(Tool, o.Key));
        Assert.Equal(text, RegFile.Decode(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray()));
    }

    [Fact]
    public void A_reg_file_from_Registry_Editor_is_read_with_deletes_comments_and_lines_that_go_on()
    {
        string text = "Windows Registry Editor Version 5.00\r\n; a comment\r\n\r\n[HKLM\\SOFTWARE\\Contoso\\Tool]\r\n\"Version\"=dword:0000000b\r\n" +
                      "\"Blob\"=hex:de,ad,\\\r\n  be,ef\r\n\"Old\"=-\r\n@=\"x\"\r\n\r\n[-HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso\\Gone]\r\n";

        var ops = RegFile.Parse(text);

        Assert.Equal(new CreateKey(Tool), ops[0]);
        Assert.Equal([Seen(Dword("Version", 11)), Seen(new RegValue("Blob", RegValue.Binary, [0xDE, 0xAD, 0xBE, 0xEF])), Seen(Str("", "x"))],
            ops.OfType<SetValue>().Select(o => Seen(o.Value)));
        Assert.Contains(new DeleteValue(Tool, "Old"), ops);
        Assert.Equal(new DeleteKey(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Gone"), ops[^1]);
        Assert.Single(RegFile.Parse("REGEDIT4\r\n[HKEY_CURRENT_USER\\Software\\x]\r\n"));

        // the text ends at its own closing quote: the comment behind it is not a part of the value
        var commented = RegFile.Parse("Windows Registry Editor Version 5.00\r\n[HKLM\\SOFTWARE\\Contoso\\Tool]\r\n\"a\"=\"say \\\"x\\\"\" ; the \"old\" one\r\n");
        Assert.Equal(Seen(Str("a", "say \"x\"")), Seen(commented.OfType<SetValue>().Single().Value));
    }

    [Theory]
    [InlineData("[HKEY_CURRENT_USER\\Software\\x]\r\n", 1)]
    [InlineData("Windows Registry Editor Version 5.00\r\n\"v\"=\"x\"\r\n", 2)]
    [InlineData("Windows Registry Editor Version 5.00\r\n[HKEY_CURRENT_USER\\Software\\x]\r\n\"v\"=dword:12\r\n", 3)]
    [InlineData("Windows Registry Editor Version 5.00\r\n[HKEY_CURRENT_USER\\Software\\x]\r\n\"v\"=\"x\" y\r\n", 3)]
    [InlineData("Windows Registry Editor Version 5.00\r\n[HKEY_CURRENT_USER\\Software\\x]\r\n\"v\"=\"x\r\n", 3)]
    [InlineData("Windows Registry Editor Version 5.00\r\n[Elsewhere\\x]\r\n", 2)]
    [InlineData("Windows Registry Editor Version 5.00\r\n[-HKEY_CURRENT_USER]\r\n", 2)]
    [InlineData("Windows Registry Editor Version 5.00\r\n[HKEY_CURRENT_USER\\x]\r\n\"v\"=hex:zz\r\n", 3)]
    public void A_text_that_is_not_a_reg_file_is_refused_with_the_line(string text, int line) =>
        Assert.Equal(line, Assert.Throws<RegFileException>(() => RegFile.Parse(text)).Line);

    [Fact]
    public void The_plan_counts_what_a_change_adds_changes_and_deletes_in_the_registry_as_it_is()
    {
        var plan = RegistryChange.Plan(
        [
            new SetValue(Tool, Dword("Version", 10)), new SetValue(Tool, Dword("Version", 11)), new SetValue(Tool, Dword("New", 1)), new DeleteValue(Tool, "Path"),
            new DeleteValue(Tool, "Missing"), new CreateKey(Tool + @"\Fresh"), new CreateKey(Tool), new DeleteKey(OtherKey),
        ], WithExact());

        Assert.Equal((2, 1, 1 + 5), (plan.Adds, plan.Changes, plan.Deletes));   // the value Path, and the key with its two values and the deeper key with its one value
        Assert.Equal(PlanProblem.None, plan.Problem);
        Assert.Equal(["HKEY_LOCAL_MACHINE"], plan.Hives);
    }

    [Fact]
    public void A_change_that_is_too_big_unsupported_or_at_the_top_of_a_hive_is_left_to_Registry_Editor()
    {
        var big = WithExact().Exact(Tool, Enumerable.Range(0, RegistryChange.MostItems + 1).Select(i => Dword("v" + i, 1)).ToArray());
        Assert.Equal(PlanProblem.TooBig, RegistryChange.Plan([new DeleteKey(Tool)], big).Problem);
        Assert.Equal(PlanProblem.ProtectedKey, RegistryChange.Plan([new DeleteKey(@"HKEY_LOCAL_MACHINE\SOFTWARE")], WithExact()).Problem);
        Assert.Equal(PlanProblem.ProtectedKey, RegistryChange.Plan([new CopyKey(Tool, @"HKEY_LOCAL_MACHINE\Elsewhere")], WithExact()).Problem);
        Assert.Equal(PlanProblem.ProtectedKey, RegistryChange.Plan([new DeleteKey(@"HKEY_LOCAL_MACHINE\SYSTEM\Select")], WithExact()).Problem);   // Windows needs it to start
        Assert.Equal(PlanProblem.ClassesRoot, RegistryChange.Plan([new CreateKey(@"HKEY_CLASSES_ROOT\.txt\x")], WithExact()).Problem);
        var odd = WithExact().Exact(OtherKey, new RegValue("res", 8, [1]));
        Assert.Equal(PlanProblem.UnsupportedType, RegistryChange.Plan([new DeleteKey(OtherKey)], odd).Problem);
        Assert.Equal(PlanProblem.UnsupportedType, RegistryChange.Plan([new SetValue(Tool, new RegValue("x", 8, [1]))], WithExact()).Problem);
        Assert.Null(RegistryChange.Export(Tool, big, out var why));
        Assert.Equal(PlanProblem.TooBig, why);
    }

    [Fact]
    public void A_key_that_is_a_link_or_holds_one_is_never_deleted_or_renamed_because_the_key_it_points_to_would_be_emptied()
    {
        var linked = WithExact();
        linked.Links.Add(OtherKey + @"\Deeper");
        Assert.Equal(PlanProblem.Link, RegistryChange.Plan([new DeleteKey(OtherKey + @"\Deeper")], linked).Problem);
        Assert.Equal(PlanProblem.Link, RegistryChange.Plan([new DeleteKey(OtherKey)], linked).Problem);
        Assert.Equal(PlanProblem.Link, RegistryChange.Plan([new CopyKey(OtherKey, OtherKey + "2"), new DeleteKey(OtherKey)], linked).Problem);
        Assert.Equal(PlanProblem.None, RegistryChange.Plan([new DeleteKey(Tool)], linked).Problem);

        var windows = new RegistryReader();   // links that every Windows has
        Assert.True(windows.IsLink(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet"));
        Assert.True(windows.IsLink(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Hardware Profiles\Current"));
        Assert.False(windows.IsLink(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services"));
    }

    [Fact]
    public void A_key_that_is_closed_to_the_program_or_holds_a_value_of_an_odd_shape_is_never_deleted_written_over_or_saved_from_a_copy_that_would_be_empty()
    {
        var closed = WithExact();
        closed.Closed.Add(OtherKey + @"\Deeper");
        Assert.Equal(PlanProblem.Unreadable, RegistryChange.Plan([new DeleteKey(OtherKey)], closed).Problem);
        Assert.Equal(PlanProblem.Unreadable, RegistryChange.Plan([new SetValue(OtherKey + @"\Deeper", Dword("C", 4))], closed).Problem);
        Assert.Null(RegistryChange.Export(OtherKey, closed, out var why));
        Assert.Equal(PlanProblem.Unreadable, why);

        var odd = WithExact().Exact(Tool, Str("Path", "x"), new RegValue("res", 8, []), new RegValue("short", RegValue.DWord, [1, 0]));
        Assert.Equal(PlanProblem.UnsupportedType, RegistryChange.Plan([new DeleteValue(Tool, "res")], odd).Problem);   // its copy would be empty
        Assert.Equal(PlanProblem.UnsupportedType, RegistryChange.Plan([new SetValue(Tool, Dword("short", 1))], odd).Problem);
        Assert.Equal(PlanProblem.UnsupportedType, RegistryChange.Plan([new SetValue(Tool, new RegValue("x", RegValue.DWord, [1, 0]))], odd).Problem);
    }

    [Fact]
    public void A_change_of_HKEY_CURRENT_USER_together_with_other_parts_is_left_to_Registry_Editor()
    {
        var now = WithExact().Key(@"HKEY_CURRENT_USER\Software\Contoso");
        Assert.Equal(PlanProblem.MixedHome, RegistryChange.Plan([new CreateKey(@"HKEY_CURRENT_USER\Software\x"), new CreateKey(Tool + @"\x")], now).Problem);
        Assert.Equal(PlanProblem.None, RegistryChange.Plan([new CreateKey(@"HKEY_CURRENT_USER\Software\x"), new CreateKey(@"HKEY_CURRENT_USER\Software\y")], now).Problem);
        Assert.Equal(PlanProblem.MixedHome, RegistryChange.Plan([new SetValue("HKEY_CURRENT_USER", Dword("a", 1)), new CreateKey(Tool + @"\x")], now).Problem);   // the hive itself
    }

    [Fact]
    public void A_REGEDIT4_file_holds_ANSI_text_and_key_names_keep_their_spaces_and_a_dword_has_four_bytes()
    {
        var ops = RegFile.Parse("REGEDIT4\r\n[HKEY_CURRENT_USER\\Software\\a ]\r\n\"p\"=hex(2):25,50,41,54,48,25,e5,00\r\n\"n\"=\"\u00e5\"\r\n");

        Assert.Equal(new CreateKey(@"HKEY_CURRENT_USER\Software\a "), ops[0]);
        Assert.Equal(Encoding.Unicode.GetBytes("%PATH%\u00e5\0"), ops.OfType<SetValue>().First(o => o.Value.Name == "p").Value.Bytes);
        Assert.Equal(new DeleteKey(@"HKEY_CURRENT_USER\Software\ x"), RegFile.Parse("REGEDIT4\r\n[-HKEY_CURRENT_USER\\Software\\ x]\r\n")[0]);
        Assert.Equal(3, Assert.Throws<RegFileException>(() => RegFile.Parse("Windows Registry Editor Version 5.00\r\n[HKEY_CURRENT_USER\\x]\r\n\"v\"=hex(4):01,00\r\n")).Line);
    }

    [Fact]
    public void The_copy_holds_what_is_written_over_or_deleted_and_nothing_when_a_change_only_adds()
    {
        var now = WithExact();
        string copy = RegistryChange.Backup([new SetValue(Tool, Dword("Version", 11)), new SetValue(Tool, Dword("New", 1)), new DeleteKey(OtherKey)], now)!;

        var ops = RegFile.Parse(copy);
        var set = ops.OfType<SetValue>().Select(o => (o.Key, Seen(o.Value))).ToList();
        Assert.Contains((Tool, Seen(Dword("Version", 10))), set);   // as it was, not as it will be
        Assert.DoesNotContain(set, s => s.Item2.StartsWith("New|"));
        Assert.DoesNotContain(set, s => s.Key == Tool && s.Item2.StartsWith("Path|"));   // a value that nothing touches is not in it
        Assert.Contains((OtherKey + @"\Deeper", Seen(Dword("C", 3))), set);
        Assert.Contains(new CreateKey(OtherKey), ops);

        Assert.Null(RegistryChange.Backup([new SetValue(Tool, Dword("New", 1)), new CreateKey(Tool + @"\Fresh"), new SetValue(Tool + @"\Fresh", Dword("x", 1))], now));
    }

    [Fact]
    public void A_key_is_saved_as_a_reg_file_with_everything_below_it_in_order()
    {
        var ops = RegFile.Parse(RegistryChange.Export(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", WithExact(), out _)!);

        Assert.Equal([@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", OtherKey, OtherKey + @"\Deeper", Tool], ops.OfType<CreateKey>().Select(c => c.Key));
    }

    [Fact]
    public void Rights_are_asked_for_only_when_a_change_leaves_the_users_own_part_of_the_registry()
    {
        Assert.False(RegistryChange.NeedsRights([new SetValue(@"HKEY_CURRENT_USER\Software\x", Dword("a", 1)), new DeleteKey(@"hkey_current_user\Software\y")]));
        Assert.True(RegistryChange.NeedsRights([new SetValue(@"HKEY_CURRENT_USER\Software\x", Dword("a", 1)), new CreateKey(Tool)]));
        Assert.True(RegistryChange.NeedsRights([new CopyKey(@"HKEY_CURRENT_USER\Software\x", @"HKEY_CURRENT_USER\SoftwareElse\y")]) == false);
        Assert.False(RegistryChange.NeedsRights([new SetValue("HKEY_CURRENT_USER", Dword("a", 1))]));
        Assert.True(RegistryChange.NeedsRights([new DeleteKey(@"HKEY_CURRENT_USERS\Software\x")]));
    }

    [Theory]
    [InlineData(RegValue.String, "hello world", "hello world")]
    [InlineData(RegValue.DWord, "0x10", "16")]
    [InlineData(RegValue.QWord, "18446744073709551615", "18446744073709551615")]
    [InlineData(RegValue.MultiString, "a\r\nb", "a" + "\r\n" + "b")]
    [InlineData(RegValue.Binary, "DE ad,be", "de ad be")]
    public void Data_is_read_from_the_form_and_shown_the_same_way_back(uint type, string typed, string shown)
    {
        var bytes = RegistryDataText.Parse(type, typed)!;
        Assert.Equal(shown, RegistryDataText.Format(type, bytes)!.Replace(Environment.NewLine, "\r\n"));
    }

    [Theory]
    [InlineData(RegValue.DWord, "4294967296")]
    [InlineData(RegValue.DWord, "-1")]
    [InlineData(RegValue.DWord, "ten")]
    [InlineData(RegValue.Binary, "xyz")]
    [InlineData(RegValue.Binary, "100")]
    [InlineData(RegValue.String, "a\0b")]
    public void Data_that_is_not_of_the_type_is_refused(uint type, string typed) => Assert.Null(RegistryDataText.Parse(type, typed));

    // ---- the page: nothing here asks Windows anything; Elevate and RunPlain give made-up answers and record the scripts ----

    private sealed class Edits : IDisposable
    {
        public readonly string Folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        public readonly List<string> Elevated = [], Plain = [];
        public int Answer;
        public string? Chosen, Imported, SavedAs;
        public FakeRegistry Fake;
        public RegistryPage Page;

        public Edits(FakeRegistry? fake = null)
        {
            Directory.CreateDirectory(Backups);
            Fake = fake ?? WithExact().Key(@"HKEY_CURRENT_USER\Software\Contoso", Value("Mine", RegistryValueKind.String, "x")).Exact(@"HKEY_CURRENT_USER\Software\Contoso", Str("Mine", "x"));
            Page = new RegistryPage(false, Fake)
            {
                Elevate = s => { Elevated.Add(s); return Task.FromResult(Answer); },
                RunPlain = s => { Plain.Add(s); return Task.FromResult(Answer); },
                Settings = new SpokeSettings(Path.Combine(Folder, "settings.json")),
                AskFolder = () => Chosen, AskImportFile = () => Imported, AskSaveFile = _ => SavedAs,
            };
        }

        public string Backups => Path.Combine(Folder, "copies");

        public IEnumerable<string> Copies => Directory.GetFiles(Backups, "*.reg");

        public async Task Go(string key, string? value = null)
        {
            await Page.LoadAsync();
            await Page.GoToAsync(key, value);
        }

        public Task Save() { PageActions.Click(Page.FormSaveButton); return Page.Changed; }

        public void Dispose() => Directory.Delete(Folder, true);
    }

    private static List<string[]> Lines(string script)
    {
        string packed = Regex.Match(script, @"FromBase64String\('([A-Za-z0-9+/=]*)'\)").Groups[1].Value;
        using var inflate = new DeflateStream(new MemoryStream(Convert.FromBase64String(packed)), CompressionMode.Decompress);
        return new StreamReader(inflate, Encoding.UTF8).ReadToEnd().Split('\n').Select(l => l.Split('\u0001')).ToList();
    }

    [Fact]
    public Task The_buttons_follow_what_is_picked_and_a_key_at_the_top_of_a_hive_cannot_be_deleted_or_renamed() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        await e.Go("HKEY_LOCAL_MACHINE");
        Assert.True(e.Page.NewKeyButton.IsEnabled);
        Assert.False(e.Page.DeleteKeyButton.IsEnabled);
        Assert.False(e.Page.RenameKeyButton.IsEnabled);
        Assert.False(e.Page.EditValueButton.IsEnabled);

        await e.Go(Tool, "Version");
        Assert.True(e.Page.DeleteKeyButton.IsEnabled && e.Page.EditValueButton.IsEnabled && e.Page.RenameValueButton.IsEnabled && e.Page.DeleteValueButton.IsEnabled);
        await e.Page.GoToAsync(Tool, "");   // the default value
        Assert.True(e.Page.EditValueButton.IsEnabled);
        Assert.False(e.Page.RenameValueButton.IsEnabled);
    });

    [Fact]
    public Task A_value_edited_below_HKEY_CURRENT_USER_is_changed_with_no_question_and_no_rights_after_a_copy_of_the_old_one() => UiThread.Run(async () =>
    {
        using var e = new Edits { Chosen = null };
        e.Chosen = e.Backups;
        await e.Go(@"HKEY_CURRENT_USER\Software\Contoso", "Mine");
        PageActions.Click(e.Page.EditValueButton);
        Assert.Equal("x", e.Page.FormData.Text);
        e.Page.FormData.Text = "new text";

        PageActions.Click(e.Page.FormSaveButton);   // no folder yet: asked once
        await e.Page.Changed;
        Assert.Empty(e.Plain);
        Assert.Contains("Choose a folder", e.Page.Strip.Text);
        PageActions.Click(e.Page.Strip.ShownButtons[0]);
        await e.Page.Changed;

        Assert.Empty(e.Elevated);
        var line = Assert.Single(Lines(Assert.Single(e.Plain)));
        Assert.Equal(["S", "CurrentUser", @"Software\Contoso", "Mine"], [line[0], line[1], line[2], line[3]]);
        Assert.Equal(Encoding.Unicode.GetBytes("new text\0"), Convert.FromBase64String(line[5]));
        string copy = Assert.Single(e.Copies);
        Assert.Contains("\"Mine\"=\"x\"", File.ReadAllText(copy));   // the value as it was
        Assert.Contains("The .reg copy is", e.Page.Status.Text);
    });

    [Fact]
    public Task A_new_value_below_HKEY_LOCAL_MACHINE_asks_Windows_and_needs_no_copy_when_it_writes_over_nothing() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        await e.Go(Tool);
        PageActions.Click(e.Page.NewValueButton);
        e.Page.FormName.Text = "Fresh";
        e.Page.FormType.SelectedIndex = 2;   // REG_DWORD
        e.Page.FormData.Text = "0x20";

        await e.Save();

        Assert.Empty(e.Plain);
        var line = Assert.Single(Lines(Assert.Single(e.Elevated)));
        Assert.Equal(["S", "LocalMachine", @"SOFTWARE\Contoso\Tool", "Fresh", "4"], [line[0], line[1], line[2], line[3], line[4]]);
        Assert.Equal(BitConverter.GetBytes(32), Convert.FromBase64String(line[5]));
        Assert.Empty(e.Copies);
        Assert.Equal(@"Saved Fresh in Computer\" + Tool + ".", e.Page.Status.Text);
    });

    [Fact]
    public Task A_name_that_is_there_already_or_data_of_the_wrong_type_is_said_and_nothing_is_run() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        await e.Go(Tool);
        PageActions.Click(e.Page.NewValueButton);
        e.Page.FormName.Text = "version";   // names ignore case
        await e.Save();
        Assert.Contains("is there already", e.Page.Status.Text);

        e.Page.FormName.Text = "Fresh";
        e.Page.FormType.SelectedIndex = 2;
        e.Page.FormData.Text = "ten";
        await e.Save();
        Assert.Equal("That is not REG_DWORD data.", e.Page.Status.Text);

        PageActions.Click(e.Page.NewKeyButton);
        e.Page.FormName.Text = @"a\b";
        await e.Save();
        Assert.Contains("backslash", e.Page.Status.Text);
        Assert.Empty(e.Elevated);
        Assert.Empty(e.Plain);
    });

    [Fact]
    public Task A_value_is_renamed_by_setting_the_new_name_and_deleting_the_old_and_a_key_by_copying_and_deleting() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        e.Chosen = e.Backups;
        await e.Go(Tool, "Version");
        PageActions.Click(e.Page.RenameValueButton);
        e.Page.FormName.Text = "Release";
        PageActions.Click(e.Page.FormSaveButton);
        await e.Page.Changed;
        PageActions.Click(e.Page.Strip.ShownButtons[0]);   // the folder for the copies
        await e.Page.Changed;

        var lines = Lines(Assert.Single(e.Elevated));
        Assert.Equal(["S", "V"], lines.Select(l => l[0]));
        Assert.Equal(["Release", "Version"], lines.Select(l => l[3]));
        Assert.Equal(BitConverter.GetBytes(10), Convert.FromBase64String(lines[0][5]));   // the data goes with the new name

        await e.Go(OtherKey);
        PageActions.Click(e.Page.RenameKeyButton);
        e.Page.FormName.Text = "Renamed";
        await e.Save();

        lines = Lines(e.Elevated[1]);
        Assert.Equal(["P", "K"], lines.Select(l => l[0]));
        Assert.Equal([@"SOFTWARE\Contoso\Other", @"SOFTWARE\Contoso\Renamed"], [lines[0][2], lines[0][3]]);
        Assert.Contains("[" + OtherKey + @"\Deeper]", File.ReadAllText(e.Copies.OrderBy(c => c).Last()));   // all that is below the old key is in the copy
    });

    [Fact]
    public Task Deleting_a_key_counts_what_goes_asks_with_the_folder_and_runs_only_on_the_answer() => UiThread.Run(async () =>
    {
        using var e = new Edits { Chosen = null };
        await e.Go(OtherKey);
        PageActions.Click(e.Page.DeleteKeyButton);
        await e.Page.Changed;
        Assert.Contains("Choose a folder", e.Page.Strip.Text);
        e.Chosen = e.Backups;
        PageActions.Click(e.Page.Strip.ShownButtons[0]);

        Assert.StartsWith(@"Delete Computer\" + OtherKey + " and everything below it: 5 keys and values?", e.Page.Strip.Text);
        Assert.Contains(e.Backups, e.Page.Strip.Text);
        Assert.Empty(e.Elevated);
        Assert.Empty(e.Copies);

        PageActions.Click(e.Page.Strip.ShownButtons[0]);
        await e.Page.Changed;

        Assert.Equal(["K"], Lines(Assert.Single(e.Elevated)).Select(l => l[0]));
        Assert.Contains("[" + OtherKey + "]", File.ReadAllText(Assert.Single(e.Copies)));
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", e.Page.Picked);   // the parent is picked, because the key is gone
    });

    [Fact]
    public Task A_copy_that_only_Registry_Editor_can_put_back_is_said_so_before_the_change_and_after_it() => UiThread.Run(async () =>
    {
        byte[] noise = new byte[7000];
        new Random(7).NextBytes(noise);
        using var e = new Edits(WithExact().Exact(OtherKey, new RegValue("Big", RegValue.Binary, noise)));
        e.Page.Settings.RegistryBackupFolder = e.Backups;
        await e.Go(OtherKey);
        PageActions.Click(e.Page.DeleteKeyButton);
        await e.Page.Changed;
        Assert.Contains("cannot import this copy again itself", e.Page.Strip.Text);

        PageActions.Click(e.Page.Strip.ShownButtons[0]);
        await e.Page.Changed;
        Assert.Contains("cannot import this copy again itself", e.Page.Status.Text);
    });

    [Fact]
    public Task A_question_that_was_left_open_goes_when_another_change_starts() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        e.Page.Settings.RegistryBackupFolder = e.Backups;
        await e.Go(Tool);
        PageActions.Click(e.Page.NewValueButton);
        e.Page.FormName.Text = "Fresh";
        PageActions.Click(e.Page.DeleteKeyButton);
        await e.Page.Changed;
        Assert.True(e.Page.Strip.IsOpen);
        var answer = new TaskCompletionSource<int>();
        e.Page.Elevate = _ => answer.Task;

        PageActions.Click(e.Page.FormSaveButton);
        await Until(() => e.Page.Status.Waiting);

        Assert.False(e.Page.Strip.IsOpen);
        Assert.False(e.Page.FormSaveButton.IsEnabled);
        answer.SetResult(0);
        await e.Page.Changed;
    });

    [Fact]
    public Task Answering_No_to_Windows_deletes_the_copy_and_a_copy_that_cannot_be_saved_stops_the_change() => UiThread.Run(async () =>
    {
        using var e = new Edits { Answer = Elevation.Cancelled };
        e.Chosen = e.Backups;
        await e.Go(Tool, "Path");
        PageActions.Click(e.Page.DeleteValueButton);
        await e.Page.Changed;
        PageActions.Click(e.Page.Strip.ShownButtons[0]);   // folder
        Assert.Contains("Delete the value Path of", e.Page.Strip.Text);
        PageActions.Click(e.Page.Strip.ShownButtons[0]);
        await e.Page.Changed;
        Assert.Single(e.Elevated);
        Assert.Empty(e.Copies);
        Assert.Equal(Texts.Say(Phrase.AnsweredNo), e.Page.Status.Text);

        e.Page.Settings.RegistryBackupFolder = Path.Combine(e.Folder, "not-there");   // a folder that is gone is asked for again
        PageActions.Click(e.Page.DeleteValueButton);
        await e.Page.Changed;
        Assert.Contains("Choose a folder", e.Page.Strip.Text);
    });

    [Fact]
    public Task A_refusal_from_Windows_is_said_with_where_the_copy_is_and_the_tree_is_read_again() => UiThread.Run(async () =>
    {
        using var e = new Edits { Answer = 5 };
        e.Page.Settings.RegistryBackupFolder = e.Backups;
        await e.Go(Tool, "Path");
        PageActions.Click(e.Page.DeleteValueButton);
        await e.Page.Changed;
        int reads = e.Fake.ValueReads.Count;
        PageActions.Click(e.Page.Strip.ShownButtons[0]);
        await e.Page.Changed;

        Assert.Contains("(Windows error 5)", e.Page.Status.Text);
        Assert.Contains("The .reg copy is", e.Page.Status.Text);
        Assert.Single(e.Copies);
        Assert.True(e.Fake.ValueReads.Count > reads);
    });

    [Fact]
    public Task A_key_with_too_much_in_it_is_left_to_Registry_Editor_with_a_button_for_it() => UiThread.Run(async () =>
    {
        using var e = new Edits(WithExact().Exact(Tool, Enumerable.Range(0, RegistryChange.MostItems + 1).Select(i => Dword("v" + i, 1)).ToArray()));
        string? opened = null;
        e.Page.OpenTool = tool => opened = tool;
        await e.Go(Tool);
        PageActions.Click(e.Page.DeleteKeyButton);
        await e.Page.Changed;

        Assert.Contains("Use Windows' Registry Editor", e.Page.Strip.Text);
        PageActions.Click(e.Page.Strip.ShownButtons[0]);
        Assert.Equal(WindowsTools.RegistryEditor, opened);
        Assert.Empty(e.Elevated);
    });

    private static string WriteReg(Edits e, string text)
    {
        string file = Path.Combine(e.Folder, "in.reg");
        File.WriteAllBytes(file, Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray());
        return file;
    }

    [Fact]
    public Task A_reg_file_is_counted_before_it_is_imported_and_a_copy_is_made_of_what_it_changes() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        e.Page.Settings.RegistryBackupFolder = e.Backups;
        e.Imported = WriteReg(e, "Windows Registry Editor Version 5.00\r\n\r\n[" + Tool + "]\r\n\"Version\"=dword:00000063\r\n\"Added\"=\"y\"\r\n\"Path\"=-\r\n\r\n[-" + OtherKey + "]\r\n");
        await e.Go(Tool);
        PageActions.Click(e.Page.ImportButton);
        await e.Page.Changed;

        Assert.Contains("it adds 1, changes 1 and deletes 6 keys and values", e.Page.Strip.Text);   // Path, and the key with its values and the deeper key
        Assert.Contains(e.Backups, e.Page.Strip.Text);
        Assert.Empty(e.Elevated);

        PageActions.Click(e.Page.Strip.ShownButtons[0]);
        await e.Page.Changed;

        Assert.Equal(["C", "S", "S", "V", "K"], Lines(Assert.Single(e.Elevated)).Select(l => l[0]));
        string copy = File.ReadAllText(Assert.Single(e.Copies));
        Assert.Contains("\"Version\"=dword:0000000a", copy);
        Assert.Contains("[" + OtherKey + @"\Deeper]", copy);
        Assert.StartsWith("Imported in.reg: 1 added, 1 changed, 6 deleted.", e.Page.Status.Text);
    });

    [Fact]
    public Task A_file_that_is_no_reg_file_or_too_big_or_aims_at_the_top_of_a_hive_is_refused_before_anything_is_asked() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        await e.Go(Tool);
        e.Imported = WriteReg(e, "just some words");
        PageActions.Click(e.Page.ImportButton);
        await e.Page.Changed;
        Assert.StartsWith("in.reg is not a .reg file this page can read. Line 1:", e.Page.Status.Text);

        e.Imported = WriteReg(e, "Windows Registry Editor Version 5.00\r\n[-HKEY_LOCAL_MACHINE\\SOFTWARE]\r\n");
        PageActions.Click(e.Page.ImportButton);
        await e.Page.Changed;
        Assert.Contains("top of a hive", e.Page.Strip.Text);

        File.WriteAllBytes(Path.Combine(e.Folder, "in.reg"), new byte[1024 * 1024 + 1]);
        PageActions.Click(e.Page.ImportButton);
        await e.Page.Changed;
        Assert.Contains("larger than 1 MB", e.Page.Strip.Text);
        Assert.Empty(e.Elevated);
        Assert.Empty(e.Plain);
    });

    [Fact]
    public Task A_key_is_saved_as_a_reg_file_that_reads_back_and_the_permissions_are_only_shown() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        e.SavedAs = Path.Combine(e.Folder, "tool.reg");
        e.Fake.Permissions = new KeyPermissions("Administrators", [new PermissionRule("Users", true, "ReadKey", true), new PermissionRule("Guests", false, "FullControl", false)]);
        await e.Go(Tool);
        PageActions.Click(e.Page.SaveKeyButton);
        await Until(() => File.Exists(e.SavedAs) && e.Page.Status.Text.StartsWith("Saved"));
        Assert.Contains(RegFile.Parse(RegFile.Decode(File.ReadAllBytes(e.SavedAs))).OfType<SetValue>(), o => o.Value.Name == "Version");

        PageActions.Click(e.Page.PermissionsButton);
        Assert.Equal("Owner: Administrators", e.Page.Strip.Text.Split(Environment.NewLine)[0]);
        Assert.Contains("Users: allow ReadKey (inherited)", e.Page.Strip.Text);
        Assert.Contains("Guests: deny FullControl", e.Page.Strip.Text);
        Assert.Single(e.Page.Strip.ShownButtons);   // a button to close it: nothing here changes a permission
        Assert.Empty(e.Elevated);
    });

    [Fact]
    public Task Favourites_are_kept_in_the_settings_go_to_their_key_and_can_be_removed() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        await e.Go(Tool);
        PageActions.Click(e.Page.AddFavouriteButton);
        PageActions.Click(e.Page.AddFavouriteButton);
        Assert.Contains("is a favourite already", e.Page.Status.Text);
        await e.Go(OtherKey);
        PageActions.Click(e.Page.AddFavouriteButton);
        Assert.Equal([Tool, OtherKey], new SpokeSettings(Path.Combine(e.Folder, "settings.json")).RegistryFavourites);

        e.Page.FavouriteBox.SelectedItem = Tool;
        await Until(() => e.Page.Picked == Tool);
        PageActions.Click(e.Page.RemoveFavouriteButton);

        Assert.Equal([OtherKey], new SpokeSettings(Path.Combine(e.Folder, "settings.json")).RegistryFavourites);
        Assert.Null(e.Page.FavouriteBox.SelectedItem);
    });

    [Fact]
    public Task A_form_belongs_to_the_key_it_was_opened_for_and_closes_when_another_key_is_picked() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        e.Page.Settings.RegistryBackupFolder = e.Backups;
        await e.Go(Tool, "Version");
        PageActions.Click(e.Page.EditValueButton);
        Assert.Equal(Visibility.Visible, e.Page.FormPane.Visibility);

        await e.Page.GoToAsync(OtherKey);

        Assert.Equal(Visibility.Collapsed, e.Page.FormPane.Visibility);
        Assert.Empty(e.Elevated);
    });

    [Fact]
    public Task A_favourite_whose_key_is_gone_stays_picked_so_that_it_can_be_removed() => UiThread.Run(async () =>
    {
        using var e = new Edits();
        e.Page.Settings.RegistryFavourites = [@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Gone"];
        await e.Go(Tool);
        e.Page.FavouriteBox.SelectedItem = @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Gone";
        await Until(() => e.Page.Status.Text.StartsWith("There is no key"));

        Assert.True(e.Page.RemoveFavouriteButton.IsEnabled);
        PageActions.Click(e.Page.RemoveFavouriteButton);
        Assert.Empty(e.Page.Settings.RegistryFavourites);
    });

    [Fact]
    public Task Every_control_has_a_name_in_both_languages() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            var page = new RegistryPage(false, MadeUp());
            await page.LoadAsync();
            await page.GoToAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool");
            Assert.Empty(PageActions.Unnamed(page));
        }
        Texts.Language = "en";
    });
}
