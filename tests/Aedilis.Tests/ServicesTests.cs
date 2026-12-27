using Aedilis.Engine.Services;

namespace Aedilis.Tests;

public class ServicesTests
{
    private static ServiceEntry Svc(string name, ServiceState state, string description = "", string[]? needs = null) =>
        new(name, name + " display", description, state, StartKind.Manual, "LocalSystem", "", 0, true, false, needs ?? []);

    [Fact]
    public void Stopping_a_service_names_every_running_service_that_needs_it_each_before_what_it_needs()
    {
        // C needs B, B needs A, D needs A, F needs B and D. E needs D but is stopped, so it is left out.
        var services = new[]
        {
            Svc("A", ServiceState.Running),
            Svc("B", ServiceState.Running, needs: ["A"]),
            Svc("C", ServiceState.Running, needs: ["B"]),
            Svc("D", ServiceState.Running, needs: ["A"]),
            Svc("E", ServiceState.Stopped, needs: ["D"]),
            Svc("F", ServiceState.Running, needs: ["B", "D"]),
        };

        var order = new ServiceGraph(services).ToStopFirst("A").Select(s => s.Name).ToList();

        Assert.Equal(new[] { "B", "C", "D", "F" }, order.Order());
        Assert.True(order.IndexOf("C") < order.IndexOf("B"));
        Assert.True(order.IndexOf("F") < order.IndexOf("B"));
        Assert.True(order.IndexOf("F") < order.IndexOf("D"));
    }

    [Fact]
    public void Searching_matches_name_display_name_or_description_in_any_case_and_sorts_by_display_name()
    {
        var services = new[]
        {
            Svc("Zeta", ServiceState.Running, "Holds print jobs"),
            Svc("Spooler", ServiceState.Stopped),
            Svc("Alpha", ServiceState.Paused, "Talks to the SPOOLER"),
        };

        Assert.Equal(new[] { "Alpha", "Spooler" }, ServiceFilter.Apply(services, "spool", StateGroup.All).Select(s => s.Name));
        Assert.Equal(new[] { "Alpha", "Zeta" }, ServiceFilter.Apply(services, "", StateGroup.Running).Select(s => s.Name));
        Assert.Equal(new[] { "Spooler" }, ServiceFilter.Apply(services, "", StateGroup.Stopped).Select(s => s.Name));
    }

    [Theory]
    [InlineData("Auto", false, StartKind.Automatic)]
    [InlineData("Auto", true, StartKind.AutomaticDelayed)]
    [InlineData("Disabled", true, StartKind.Disabled)]
    public void The_delayed_flag_only_changes_automatic_start(string mode, bool delayed, StartKind expected) =>
        Assert.Equal(expected, ServiceReader.ParseStart(mode, delayed));

    [Fact]
    public void A_service_name_comes_out_of_a_WMI_reference_with_its_escapes_undone()
    {
        Assert.Equal("Spooler", ServiceReader.NameFromReference("\\\\PC\\root\\cimv2:Win32_Service.Name=\"Spooler\""));
        Assert.Equal("My \"odd\" one\\2", ServiceReader.NameFromReference("\\\\PC\\root\\cimv2:Win32_Service.Name=\"My \\\"odd\\\" one\\\\2\""));
    }

    [Fact]
    public void The_copy_of_a_service_that_Windows_makes_for_a_signed_in_user_needs_what_the_service_it_copies_needs()
    {
        var needs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["WpnUserService"] = ["StateRepository"] };

        Assert.Equal(["StateRepository"], ServiceReader.NeedsOf("WpnUserService_4a9d44", needs));
        Assert.Empty(ServiceReader.NeedsOf("WpnUserService_other", needs));
    }

    [Fact]
    public void Reading_this_PCs_services_finds_RpcSs_running_and_what_needs_it()
    {
        var services = ServiceReader.Read();

        var rpc = services.Single(s => s.Name.Equals("RpcSs", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(ServiceState.Running, rpc.State);
        Assert.False(string.IsNullOrWhiteSpace(rpc.DisplayName));
        Assert.NotEmpty(new ServiceGraph(services).ToStopFirst("RpcSs"));
    }
}
