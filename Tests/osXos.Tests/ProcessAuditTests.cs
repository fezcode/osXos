using OsXos.Tools;
using OsXos.Tools.Windows;
using Xunit;

namespace OsXos.Tests;

/// <summary>
/// Toggle Process Creation Logging. Nothing real is touched: the registry is in memory,
/// and elevation is a stand-in that records the script and plays its effect on the
/// command-line value, which is the half of the change osXos reads back.
/// </summary>
public class ProcessAuditTests
{
    sealed class Elevation : IElevationService
    {
        readonly FakeRegistry _registry;
        public Elevation(FakeRegistry registry) => _registry = registry;
        public List<string> Scripts { get; } = new();
        public int ExitCode { get; set; }
        public bool Works { get; set; } = true;
        public bool IsElevated => false;
        public bool CanElevate => true;
        public string PromptDescription => "fake";

        public Task<ProcessOutcome> RunElevatedAsync(ShellCommand command, CancellationToken ct)
        {
            var script = File.ReadAllText(command.Args[^1]);
            Scripts.Add(script);
            if (ExitCode == 0 && Works)
            {
                if (script.Contains("/success:enable"))
                    _registry.Set(RegHive.LocalMachine, ProcessAuditTool.AuditKey, ProcessAuditTool.CmdLineValue, 1);
                else
                    _registry.DeleteValue(RegHive.LocalMachine, ProcessAuditTool.AuditKey, ProcessAuditTool.CmdLineValue);
            }
            return Task.FromResult(new ProcessOutcome(ExitCode, "", ""));
        }
    }

    static (ProcessAuditTool Tool, FakeRegistry Registry, Elevation Elevation) Build(bool on = false)
    {
        var registry = new FakeRegistry();
        if (on) registry.Set(RegHive.LocalMachine, ProcessAuditTool.AuditKey, ProcessAuditTool.CmdLineValue, 1);
        var elevation = new Elevation(registry);
        var tool = new ProcessAuditTool(registry, elevation, () => Path.Combine(Path.GetTempPath(), $"osxos-test-{Guid.NewGuid():N}.ps1"));
        return (tool, registry, elevation);
    }

    [Fact]
    public async Task State_follows_the_command_line_value()
    {
        Assert.Equal(StateTone.Off, (await Build().Tool.ReadStateAsync(default)).Tone);
        Assert.Equal(StateTone.On, (await Build(on: true).Tool.ReadStateAsync(default)).Tone);
    }

    [Fact]
    public async Task Turning_on_enables_the_audit_by_guid_sets_the_value_and_grows_the_log()
    {
        var (tool, _, elevation) = Build();
        var preview = await tool.InspectAsync(default);
        Assert.True(preview.NeedsElevation);
        Assert.Contains("administrator", preview.Summary);

        var result = await tool.RunAsync(preview, default);

        Assert.True(result.Ok, string.Join("\n", result.Lines));
        var script = Assert.Single(elevation.Scripts);
        Assert.Contains(ProcessAuditTool.Subcategory, script);
        Assert.Contains("/success:enable", script);
        Assert.Contains("ProcessCreationIncludeCmdLine_Enabled -Value 1", script);
        Assert.Contains("wevtutil sl Security", script);
        Assert.Equal(StateTone.On, (await tool.ReadStateAsync(default)).Tone);
    }

    [Fact]
    public async Task Turning_off_disables_the_audit_removes_the_value_and_keeps_the_log_size()
    {
        var (tool, _, elevation) = Build(on: true);
        var result = await tool.RunAsync(await tool.InspectAsync(default), default);

        Assert.True(result.Ok, string.Join("\n", result.Lines));
        var script = Assert.Single(elevation.Scripts);
        Assert.Contains("/success:disable /failure:disable", script);
        Assert.Contains("Remove-ItemProperty", script);
        Assert.DoesNotContain("wevtutil", script);
        Assert.Equal(StateTone.Off, (await tool.ReadStateAsync(default)).Tone);
    }

    [Fact]
    public async Task Declined_prompt_reports_cancelled()
    {
        var (tool, _, elevation) = Build();
        elevation.ExitCode = 1223;
        var result = await tool.RunAsync(await tool.InspectAsync(default), default);
        Assert.False(result.Ok);
        Assert.Equal("Cancelled", result.Headline);
    }

    [Fact]
    public async Task Reports_failure_when_the_value_did_not_change()
    {
        var (tool, _, elevation) = Build();
        elevation.Works = false;
        var result = await tool.RunAsync(await tool.InspectAsync(default), default);
        Assert.False(result.Ok);
    }

    [Fact]
    public async Task Run_without_inspect_does_nothing()
    {
        var (tool, _, elevation) = Build();
        var result = await tool.RunAsync(new ToolPreview(Array.Empty<PreviewItem>(), ""), default);
        Assert.False(result.Ok);
        Assert.Empty(elevation.Scripts);
    }

    [Fact]
    public void It_is_a_switch_in_the_windows_catalogue()
    {
        var tool = TestCatalog.Windows().Single(t => t.Id == "windows.process-audit");
        Assert.Equal(CardInteraction.Switch, tool.Interaction);
        Assert.True(tool.RequiresElevation);
    }
}
