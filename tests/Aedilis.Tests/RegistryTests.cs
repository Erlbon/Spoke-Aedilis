using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using Aedilis.Engine.RegistryData;
using Aedilis.Pages;
using Microsoft.Win32;

namespace Aedilis.Tests;

/// <summary>A registry made up for the tests: keys with values, a key that is closed, and a count of what was read.</summary>
internal sealed class FakeRegistry : IRegistryView
{
    private readonly Dictionary<string, ValuesRead> _keys = new(StringComparer.OrdinalIgnoreCase) { [""] = new ValuesRead([]) };
    private readonly object _lock = new();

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
