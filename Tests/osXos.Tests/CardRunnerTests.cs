using OsXos.Tools;
using OsXos.Tools.Windows;
using OsXos.ViewModels;
using Xunit;

namespace OsXos.Tests;

/// <summary>A switch-shaped tool whose run, state and blocker the test controls.</summary>
sealed class ControlledTool : ITool, IHasState
{
    public ControlledTool(string id = "test.switch", bool elevated = false) { Id = id; RequiresElevation = elevated; }

    public Func<Task<ToolResult>> Run { get; set; } = () => Task.FromResult(ToolResult.Success("Done"));
    public Func<ToolState> State { get; set; } = () => new ToolState("Off", StateTone.Off);
    public string? Blocker { get; set; }
    public bool Reboot { get; set; }
    public int Inspects { get; private set; }
    public int Runs { get; private set; }

    public string Id { get; }
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.System;
    public string Name => "Toggle Test";
    public string Summary => "A test switch.";
    public string IconKey => "IconSystem";
    public string? Warning => null;
    public bool IsDestructive => false;
    public bool RequiresElevation { get; }
    public bool NeedsReboot => Reboot;
    public CardInteraction Interaction { get; set; } = CardInteraction.Switch;
    public IReadOnlyList<ToolStep> Steps { get; } = new[] { new ToolStep("Step", "Detail") };

    public string? Effect(ToolState? state) => "Switch on: the test thing.";

    public Task<ToolState> ReadStateAsync(CancellationToken ct) => Task.FromResult(State());

    public Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        Inspects++;
        return Task.FromResult(Blocker is null
            ? new ToolPreview(new[] { new PreviewItem("thing") }, "will flip")
            : ToolPreview.Blocked(Blocker));
    }

    public async Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
    {
        Runs++;
        return await Run();
    }
}

public class CardRunnerTests
{
    static ToolCardViewModel Card(ITool tool, CardRunner? runner = null) =>
        new(tool, _ => Task.CompletedTask, 0, runner ?? new CardRunner(new SemaphoreSlim(1, 1)));

    [Fact]
    public async Task A_flip_runs_inspect_then_run_and_rereads_state()
    {
        var tool = new ControlledTool();
        var card = Card(tool);
        await card.State.LoadAsync(tool);
        Assert.False(card.SwitchOn);

        tool.Run = () =>
        {
            tool.State = () => new ToolState("On", StateTone.On);
            return Task.FromResult(ToolResult.Success("Done"));
        };
        await card.FlipAsync();

        Assert.Equal(1, tool.Inspects);
        Assert.Equal(1, tool.Runs);
        Assert.True(card.SwitchOn);
        Assert.Equal("On", card.StatusText);
        Assert.Null(card.Message);
    }

    [Fact]
    public async Task A_second_flip_while_busy_is_ignored()
    {
        var gate = new TaskCompletionSource<ToolResult>();
        var tool = new ControlledTool { Run = () => gate.Task };
        var card = Card(tool);

        var first = card.FlipAsync();
        Assert.True(card.Busy);
        Assert.Equal("Working…", card.StatusText);
        await card.FlipAsync();

        gate.SetResult(ToolResult.Success("Done"));
        await first;
        Assert.Equal(1, tool.Runs);
    }

    [Fact]
    public async Task Elevated_runs_never_overlap()
    {
        var running = 0;
        var most = 0;
        var release = new TaskCompletionSource();
        async Task<ToolResult> Run()
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            await release.Task;
            Interlocked.Decrement(ref running);
            return ToolResult.Success("Done");
        }

        var runner = new CardRunner(new SemaphoreSlim(1, 1));
        var a = Card(new ControlledTool("test.a", elevated: true) { Run = Run }, runner);
        var b = Card(new ControlledTool("test.b", elevated: true) { Run = Run }, runner);

        var both = Task.WhenAll(a.FlipAsync(), b.FlipAsync());
        await Task.Delay(50);
        release.SetResult();
        await both;

        Assert.Equal(1, most);
    }

    [Fact]
    public async Task Declined_UAC_reverts_with_the_cancelled_message()
    {
        var tool = new ControlledTool
        {
            Run = () => Task.FromResult(ToolResult.Failure("Cancelled", "Administrator rights were declined, so nothing was changed.")),
        };
        var card = Card(tool);
        await card.State.LoadAsync(tool);

        await card.FlipAsync();

        Assert.Equal("Cancelled — nothing changed", card.Message);
        Assert.False(card.SwitchOn);
    }

    [Fact]
    public async Task A_state_read_that_throws_shows_Unknown()
    {
        var tool = new ControlledTool();
        var card = Card(tool);
        await card.State.LoadAsync(tool);

        tool.Run = () =>
        {
            tool.State = () => throw new InvalidOperationException("registry gone");
            return Task.FromResult(ToolResult.Success("Done"));
        };
        await card.FlipAsync();

        Assert.Equal("Unknown", card.StatusText);
        Assert.False(card.SwitchOn);
    }

    [Fact]
    public async Task A_blocked_bespoke_switch_is_disabled_with_its_reason()
    {
        var tool = new ControlledTool { Blocker = "Windows 10 already uses the classic menu." };
        var card = Card(tool);

        await card.FlipAsync();

        Assert.Equal(0, tool.Runs);
        Assert.False(card.SwitchEnabled);
        Assert.Equal("Windows 10 already uses the classic menu.", card.DisabledReason);
    }

    [Fact]
    public async Task An_unavailable_bespoke_switch_is_disabled_but_an_unavailable_tweak_is_flippable()
    {
        var bespoke = new ControlledTool { State = () => new ToolState("Not on this PC", StateTone.Unavailable, "Not here.") };
        var bespokeCard = Card(bespoke);
        await bespokeCard.State.LoadAsync(bespoke);
        Assert.False(bespokeCard.SwitchEnabled);

        // Recall off a Copilot+ PC: the fake runner answers the availability query with nothing.
        var recall = TestCatalog.Windows().Single(t => t.Id == "windows.recall-off");
        var recallCard = Card(recall);
        await recallCard.State.LoadAsync(recall);
        Assert.True(recallCard.State.IsUnavailable);
        Assert.True(recallCard.SwitchEnabled);
    }

    [Fact]
    public async Task A_feature_that_is_on_is_locked()
    {
        var runner = new FakeRunner();
        var wsl = TestCatalog.Windows(runner).Single(t => t.Id == "windows.winutil-wsl");
        var card = Card(wsl);
        card.State.State = new ToolState("Enabled", StateTone.On);

        Assert.False(card.SwitchEnabled);
        Assert.Contains("optionalfeatures", card.DisabledReason);
    }

    [Fact]
    public async Task A_reboot_switch_says_so_after_a_flip()
    {
        var tool = new ControlledTool { Reboot = true };
        var card = Card(tool);
        await card.FlipAsync();
        Assert.Equal("Restart Windows to finish", card.Message);
        Assert.False(card.MessageIsError);
    }

    [Fact]
    public async Task Tag_items_read_in_words_with_the_warning_as_tooltip()
    {
        var mpo = TestCatalog.Windows().Single(t => t.Id == "windows.mpo-off");
        var card = Card(mpo);
        await card.State.LoadAsync(mpo);

        Assert.Equal(new[] { "Admin", "Needs reboot", "Caution" }, card.TagItems.Select(t => t.Text));
        Assert.Equal(mpo.Warning, card.TagItems.Single(t => t.Text == "Caution").Tip);
        Assert.Empty(Card(TestCatalog.Windows().Single(t => t.Id == "windows.temp-folder")).TagItems);
    }

    [Fact]
    public async Task A_clicked_switch_goes_back_when_the_flip_is_cancelled()
    {
        var tool = new ControlledTool { Run = () => Task.FromResult(ToolResult.Failure("Cancelled", "declined")) };
        var card = Card(tool);
        await card.State.LoadAsync(tool);
        var seen = new List<bool>();
        card.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(card.SwitchOn)) seen.Add(card.SwitchOn); };

        card.SwitchOn = true;            // what the ToggleSwitch's TwoWay binding does on a click
        while (card.Busy) await Task.Delay(5);

        Assert.False(card.SwitchOn);
        Assert.Equal(new[] { true, false }, seen.Distinct());
        Assert.Equal(1, tool.Runs);
    }

    [Fact]
    public async Task A_clicked_switch_goes_back_to_where_it_was_when_the_read_throws()
    {
        var tool = new ControlledTool();
        var card = Card(tool);
        await card.State.LoadAsync(tool);
        tool.Run = () => { tool.State = () => throw new InvalidOperationException(); return Task.FromResult(ToolResult.Success("Done")); };

        card.SwitchOn = true;
        while (card.Busy) await Task.Delay(5);

        Assert.False(card.SwitchOn);
        Assert.Equal("Unknown", card.StatusText);
    }

    [Fact]
    public async Task The_same_tool_never_runs_twice_at_once_from_two_cards()
    {
        var gate = new TaskCompletionSource<ToolResult>();
        var tool = new ControlledTool { Run = () => gate.Task };
        var runner = new CardRunner(new SemaphoreSlim(1, 1));
        var category = Card(tool, runner);
        var search = Card(tool, runner);

        var first = category.FlipAsync();
        await search.FlipAsync();
        gate.SetResult(ToolResult.Success("Done"));
        await first;

        Assert.Equal(1, tool.Runs);
        Assert.Null(search.Message);
    }

    [Fact]
    public async Task A_blocked_switch_comes_back_once_the_page_refreshes_and_the_blocker_is_gone()
    {
        var tool = new ControlledTool { Blocker = "No network interface has an address yet." };
        var card = Card(tool);
        await card.FlipAsync();
        Assert.False(card.SwitchEnabled);

        tool.Blocker = null;
        await card.RefreshAsync();
        Assert.True(card.SwitchEnabled);
    }

    // ---------------------------------------------------------------- pickers --

    static (PickerCardViewModel Picker, List<ControlledTool> Options) Picker(PickerSpec spec, Func<string, Task<bool>> confirm)
    {
        var options = spec.OptionIds.Select(id => new ControlledTool(id) { Interaction = CardInteraction.Window }).ToList();
        var picker = new PickerCardViewModel(spec, options, _ => Task.FromResult(new PickerState(spec.OptionIds[0], "First")),
            new CardRunner(new SemaphoreSlim(1, 1)), confirm);
        return (picker, options);
    }

    [Fact]
    public async Task Choosing_disable_asks_first_and_declining_runs_nothing()
    {
        var spec = CardAudit.Pickers.Single(p => p.Id == "windows.updates-picker");
        string? asked = null;
        var (picker, options) = Picker(spec, text => { asked = text; return Task.FromResult(false); });
        await picker.LoadAsync();
        var shown = new List<string?>();
        picker.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(picker.Selected)) shown.Add(picker.Selected?.Id); };

        await picker.ChooseAsync(picker.Options.Single(o => o.Id == "windows.winutil-updates-disable"));

        Assert.Equal(spec.ConfirmText, asked);
        Assert.Equal(new[] { "windows.winutil-updates-disable", "windows.winutil-updates-default" }, shown);
        Assert.All(options, o => Assert.Equal(0, o.Runs));
        Assert.Equal("windows.winutil-updates-default", picker.Selected?.Id);
    }

    [Fact]
    public async Task Choosing_cloudflare_runs_the_cloudflare_tool()
    {
        var spec = CardAudit.Pickers.Single(p => p.Id == "windows.dns-picker");
        var (picker, options) = Picker(spec, _ => throw new InvalidOperationException("DNS never asks"));
        await picker.LoadAsync();

        await picker.ChooseAsync(picker.Options.Single(o => o.Id == "windows.winutil-dns-cloudflare"));

        Assert.Equal(1, options.Single(o => o.Id == "windows.winutil-dns-cloudflare").Runs);
        Assert.Equal(1, options.Sum(o => o.Runs));

        // Labels drop the "Set DNS to " prefix of the real tools' names.
        var real = new PickerCardViewModel(spec, TestCatalog.Windows(), _ => Task.FromResult(new PickerState(null, "Custom")),
            new CardRunner(new SemaphoreSlim(1, 1)));
        Assert.Equal("Cloudflare", real.Options.Single(o => o.Id == "windows.winutil-dns-cloudflare").Label);
        Assert.Equal("Automatic (DHCP)", real.Options.Single(o => o.Id == "windows.winutil-dns-dhcp").Label);
    }

    [Fact]
    public void A_picker_cards_arrow_opens_the_selected_options_window()
    {
        var spec = CardAudit.Pickers.Single(p => p.Id == "windows.dns-picker");
        ITool? opened = null;
        var picker = new PickerCardViewModel(spec, TestCatalog.Windows(), _ => Task.FromResult(new PickerState(null, "Custom")),
            new CardRunner(new SemaphoreSlim(1, 1)), open: t => { opened = t; return Task.CompletedTask; });

        picker.OpenCommand.Execute().Subscribe();
        Assert.Equal("windows.winutil-dns-google", opened?.Id);
    }

    [Fact]
    public void The_category_page_shows_one_DNS_card_instead_of_nine()
    {
        var tools = TestCatalog.Windows().Where(t => t.Category == ToolCategory.Network).ToList();
        var page = new CategoryViewModel(CategoryCatalog.Find(OSKind.Windows, ToolCategory.Network)!, OSKind.Windows, tools,
            _ => Task.CompletedTask, pickerState: _ => _ => Task.FromResult(new PickerState(null, "Custom")));

        Assert.Single(page.Cards.OfType<PickerCardViewModel>());
        Assert.DoesNotContain(page.Cards.OfType<ToolCardViewModel>(), c => c.Tool.Id.StartsWith("windows.winutil-dns-"));
        Assert.Equal(tools.Count - 8, page.Cards.Count);
    }
}
