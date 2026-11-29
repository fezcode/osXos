using OsXos.Tools;
using OsXos.Tools.Windows;
using Xunit;

namespace OsXos.Tests;

/// <summary>
/// Every switch is "Toggle X", and its switch is on when X is on — never on when
/// the "Disable X" change is applied. Old names keep finding the tool in search.
/// </summary>
public class CardNameTests
{
    static IReadOnlyList<ITool> All(FakeRegistry? registry = null)
    {
        var runner = new FakeRunner();
        return TestCatalog.Windows(runner, registry).Concat(ToolCatalog.MacOS(runner)).Concat(ToolCatalog.Linux(runner)).ToList();
    }

    [Fact]
    public void Every_switch_is_named_Toggle_something()
    {
        Assert.All(All().Where(t => t.Interaction == CardInteraction.Switch), t => Assert.StartsWith("Toggle ", t.Name));
    }

    [Fact]
    public void Non_switches_keep_their_names()
    {
        var all = All();
        Assert.Equal("Empty Temp Folder", all.Single(t => t.Id == "windows.temp-folder").Name);
        Assert.Equal("Flush DNS Cache", all.Single(t => t.Id == "windows.flush-dns").Name);
    }

    [Fact]
    public async Task Toggle_Copilot_is_on_when_Copilot_is_on()
    {
        var copilot = All().Single(t => t.Id == "windows.copilot-off");
        Assert.Equal("Toggle Copilot", copilot.Name);
        Assert.Equal(StateTone.On, (await ((IHasState)copilot).ReadStateAsync(default)).Tone);

        var registry = new FakeRegistry();
        foreach (var v in OsXosTweaks.Copilot.Values) registry.Set(v.Hive, v.KeyPath, v.Name, int.Parse(v.Value));
        var applied = All(registry).Single(t => t.Id == "windows.copilot-off");
        Assert.Equal(StateTone.Off, (await ((IHasState)applied).ReadStateAsync(default)).Tone);
    }

    [Fact]
    public async Task Toggle_End_Task_is_on_when_applied()
    {
        var tweak = WinUtilTweaks.All.Single(t => t.Slug == "tweak-end-task-taskbar");
        var registry = new FakeRegistry();
        foreach (var v in tweak.Values)
            registry.Set(v.Hive, v.KeyPath, v.Name, v.Kind == RegValueKind.String ? v.Value : int.Parse(v.Value));

        var tool = All(registry).Single(t => t.Id == "windows.tweak-end-task-taskbar");
        Assert.StartsWith("Toggle ", tool.Name);
        Assert.Equal(StateTone.On, (await ((IHasState)tool).ReadStateAsync(default)).Tone);
    }

    [Fact]
    public void Games_scheduler_and_timer_resolution_read_on_when_applied()
    {
        Assert.True(GamingTweaks.GamesScheduler.IsPreference);
        Assert.True(GamingTweaks.TimerResolution.IsPreference);
    }

    [Fact]
    public void Old_names_still_find_the_tool()
    {
        var registry = new ToolRegistry(OSKind.Windows, TestCatalog.Windows());
        Assert.Contains(registry.Search("disable telemetry"), t => t.Id == "windows.winutil-telemetry");
        Assert.Contains(registry.Search("turn off copilot"), t => t.Id == "windows.copilot-off");
        Assert.Contains(registry.Search("switch dark / light"), t => t.Id == "windows.dark-mode");
    }

    [Fact]
    public void Every_switch_has_a_name_entry_with_its_old_name()
    {
        Assert.All(CardAudit.Switches, id =>
        {
            Assert.True(CardNames.Switches.ContainsKey(id), id);
            Assert.NotEmpty(CardNames.Aliases(id));
        });
    }
}
