using OsXos.Tools;
using OsXos.Tools.Windows;
using Xunit;

namespace OsXos.Tests;

/// <summary>A tool that records what was asked of it, for checking which half of a pair ran.</summary>
sealed class RecordingTool : ITool
{
    public RecordingTool(string id, bool elevated = false) { Id = id; RequiresElevation = elevated; }

    public List<string> Calls { get; } = new();
    public string Id { get; }
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.Shell;
    public string Name => Id;
    public string Summary => "summary of " + Id;
    public string IconKey => "IconShell";
    public string? Warning => null;
    public bool IsDestructive => false;
    public bool RequiresElevation { get; }
    public IReadOnlyList<ToolStep> Steps { get; } = new[] { new ToolStep("Step", "Detail") };

    public Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        Calls.Add("inspect");
        return Task.FromResult(new ToolPreview(new[] { new PreviewItem(Id) }, "preview of " + Id));
    }

    public Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
    {
        Calls.Add("run:" + preview.Summary);
        return Task.FromResult(ToolResult.Success("ran " + Id));
    }
}

public class PairSwitchTests
{
    static PairSwitchTool Pair(RecordingTool apply, RecordingTool undo, bool? applied) =>
        new(apply, undo, _ => Task.FromResult(applied));

    [Fact]
    public async Task Not_applied_reads_on_and_runs_the_apply_half()
    {
        var apply = new RecordingTool("windows.winutil-store-search");
        var undo = new RecordingTool("windows.winutil-store-search-undo");
        var pair = Pair(apply, undo, applied: false);

        Assert.Equal(StateTone.On, (await pair.ReadStateAsync(default)).Tone);
        await pair.RunAsync(await pair.InspectAsync(default), default);

        Assert.Equal(new[] { "inspect", "run:preview of windows.winutil-store-search" }, apply.Calls);
        Assert.Empty(undo.Calls);
        Assert.Equal("windows.winutil-store-search", pair.Id);
        Assert.StartsWith("Toggle ", pair.Name);
    }

    [Fact]
    public async Task Applied_reads_off_and_runs_the_undo_half()
    {
        var apply = new RecordingTool("windows.winutil-store-search");
        var undo = new RecordingTool("windows.winutil-store-search-undo");
        var pair = Pair(apply, undo, applied: true);

        Assert.Equal(StateTone.Off, (await pair.ReadStateAsync(default)).Tone);
        await pair.RunAsync(await pair.InspectAsync(default), default);

        Assert.Empty(apply.Calls);
        Assert.Equal(new[] { "inspect", "run:preview of windows.winutil-store-search-undo" }, undo.Calls);
        var line = pair.Effect(await pair.ReadStateAsync(default))!;
        Assert.StartsWith("In effect: ", line);
        Assert.EndsWith("Switch on: puts Windows' own setting back.", line);
    }

    [Fact]
    public async Task An_unreadable_state_is_unavailable()
    {
        var pair = Pair(new RecordingTool("windows.winutil-store-search"), new RecordingTool("windows.winutil-store-search-undo"), applied: null);
        Assert.Equal(StateTone.Unavailable, (await pair.ReadStateAsync(default)).Tone);
    }

    [Fact]
    public void The_catalogue_has_one_switch_per_readable_pair_and_keeps_the_rest_as_actions()
    {
        var ids = TestCatalog.Windows().Select(t => t.Id).ToList();
        Assert.Single(ids, "windows.winutil-explorer-folder-discovery");
        Assert.DoesNotContain("windows.winutil-explorer-folder-discovery-undo", ids);
        Assert.Single(ids, "windows.winutil-store-search");
        Assert.DoesNotContain("windows.winutil-store-search-undo", ids);
        Assert.IsType<PairSwitchTool>(TestCatalog.Windows().Single(t => t.Id == "windows.winutil-store-search"));

        Assert.Contains("windows.winutil-reserved-storage", ids);
        Assert.Contains("windows.winutil-reserved-storage-undo", ids);
        Assert.Equal(CardInteraction.Action, TestCatalog.Windows().Single(t => t.Id == "windows.winutil-reserved-storage").Interaction);
    }

    [Fact]
    public async Task Folder_discovery_is_applied_when_explorer_is_told_every_folder_is_general()
    {
        var registry = new FakeRegistry().Set(RegHive.CurrentUser, PairSwitches.AllFoldersShell, "FolderType", "NotSpecified");
        var tool = TestCatalog.Windows(registry: registry).Single(t => t.Id == "windows.winutil-explorer-folder-discovery");
        Assert.Equal(StateTone.Off, (await ((IHasState)tool).ReadStateAsync(default)).Tone);

        var fresh = TestCatalog.Windows().Single(t => t.Id == "windows.winutil-explorer-folder-discovery");
        Assert.Equal(StateTone.On, (await ((IHasState)fresh).ReadStateAsync(default)).Tone);
    }
}
