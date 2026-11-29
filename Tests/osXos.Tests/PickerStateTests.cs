using OsXos.Tools.Windows;
using Xunit;

namespace OsXos.Tests;

/// <summary>Reading which DNS provider and Windows Update mode a machine is on, including "none of them".</summary>
public class PickerStateTests
{
    const string Interfaces = NetworkInterfaces.Key;

    static FakeRegistry Adapters(params string?[] nameServers)
    {
        var registry = new FakeRegistry();
        for (var i = 0; i < nameServers.Length; i++)
        {
            var key = $@"{Interfaces}\{{adapter{i}}}";
            registry.Set(RegHive.LocalMachine, key, "DhcpIPAddress", $"192.168.1.{10 + i}");
            registry.Set(RegHive.LocalMachine, key, "NameServer", nameServers[i] ?? "");
        }
        return registry;
    }

    [Fact]
    public async Task No_static_servers_reads_automatic()
    {
        var state = await PickerStates.Dns(Adapters("", null), default);
        Assert.Equal("windows.winutil-dns-dhcp", state.SelectedId);
        Assert.Equal("Automatic", state.Label);
    }

    [Fact]
    public async Task Every_adapter_on_cloudflare_reads_cloudflare()
    {
        var state = await PickerStates.Dns(Adapters("1.1.1.1,1.0.0.1", "1.1.1.1 1.0.0.1"), default);
        Assert.Equal("windows.winutil-dns-cloudflare", state.SelectedId);
        Assert.Equal("Cloudflare", state.Label);
    }

    [Fact]
    public async Task Adapters_that_disagree_read_custom()
    {
        var state = await PickerStates.Dns(Adapters("1.1.1.1,1.0.0.1", "8.8.8.8,8.8.4.4"), default);
        Assert.Null(state.SelectedId);
        Assert.Equal("Custom", state.Label);
        Assert.Contains("8.8.8.8", state.Detail);
    }

    [Fact]
    public async Task An_unknown_server_reads_custom()
    {
        var state = await PickerStates.Dns(Adapters("192.168.1.1"), default);
        Assert.Null(state.SelectedId);
        Assert.Equal("Custom", state.Label);
    }

    const string AU = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
    const string Drivers = @"SOFTWARE\Policies\Microsoft\Windows\DriverSearching";

    [Fact]
    public async Task Windows_update_modes_read_back()
    {
        Assert.Equal("windows.winutil-updates-disable",
            (await PickerStates.WindowsUpdate(new FakeRegistry().Set(RegHive.LocalMachine, AU, "NoAutoUpdate", 1), default)).SelectedId);
        Assert.Equal("windows.winutil-updates-security",
            (await PickerStates.WindowsUpdate(new FakeRegistry().Set(RegHive.LocalMachine, Drivers, "DontSearchWindowsUpdate", 1), default)).SelectedId);
        Assert.Equal("windows.winutil-updates-default",
            (await PickerStates.WindowsUpdate(new FakeRegistry(), default)).SelectedId);
    }

    [Fact]
    public async Task A_policy_set_by_something_else_reads_custom()
    {
        var state = await PickerStates.WindowsUpdate(new FakeRegistry().Set(RegHive.LocalMachine, AU, "AUOptions", 3), default);
        Assert.Null(state.SelectedId);
        Assert.Equal("Custom", state.Label);
    }

    [Fact]
    public async Task What_the_security_only_script_writes_reads_back_as_security_only()
    {
        // WinUtil's security script removes NoAutoUpdate and sets AUOptions = 3 beside its driver policy.
        var registry = new FakeRegistry()
            .Set(RegHive.LocalMachine, AU, "AUOptions", 3)
            .Set(RegHive.LocalMachine, Drivers, "DontSearchWindowsUpdate", 1);
        Assert.Equal("windows.winutil-updates-security", (await PickerStates.WindowsUpdate(registry, default)).SelectedId);
    }
}
