using System.Reactive;
using Avalonia.Media;
using OsXos.Tools;
using OsXos.Tools.Windows;
using ReactiveUI;

namespace OsXos.ViewModels;

/// <summary>A tag on a card, in words, with its longer explanation as tooltip. Warn tags take the gold ink.</summary>
public sealed record TagItem(string Text, string? Tip, bool Warn = false)
{
    public static TagItem For(CardTag tag, ITool? tool, ToolState? state) => tag switch
    {
        CardTag.Admin => new("Admin", "Windows asks for administrator rights when you flip it.", Warn: true),
        CardTag.RestartsExplorer => tool?.Platform == OSKind.MacOS
            ? new("Restarts Finder", "Finder restarts so the change shows, closing its windows.")
            : new("Restarts Explorer", "Explorer restarts so the change shows, closing File Explorer windows."),
        CardTag.NeedsReboot => new("Needs reboot", "Takes effect after you restart the computer."),
        CardTag.NotOnThisPC => new("Not on this PC", state?.Detail),
        _ => new("Caution", tool?.Warning, Warn: true),
    };
}

/// <summary>What every card on a category or search page has: a number, a busy flag and an inline message.</summary>
public abstract class CardViewModelBase : ViewModelBase
{
    protected CardViewModelBase(int index) => NumberText = (index + 1).ToString("00");

    public string NumberText { get; }
    public abstract string Name { get; }

    bool _busy;
    public bool Busy
    {
        get => _busy;
        protected set => this.RaiseAndSetIfChanged(ref _busy, value);
    }

    string? _message;
    /// <summary>The card's last result, in a line: an error, "Cancelled — nothing changed", "Restart Windows to finish".</summary>
    public string? Message
    {
        get => _message;
        protected set
        {
            this.RaiseAndSetIfChanged(ref _message, value);
            this.RaisePropertyChanged(nameof(HasMessage));
        }
    }

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    bool _messageIsError;
    public bool MessageIsError
    {
        get => _messageIsError;
        protected set => this.RaiseAndSetIfChanged(ref _messageIsError, value);
    }

    string? _messageDetail;
    /// <summary>Everything the run said, for the message's tooltip.</summary>
    public string? MessageDetail
    {
        get => _messageDetail;
        protected set => this.RaiseAndSetIfChanged(ref _messageDetail, value);
    }

    /// <param name="success">The message to show when it worked; null shows none.</param>
    protected void ShowOutcome(CardOutcome outcome, string? success)
    {
        MessageDetail = outcome.Result is { } r ? string.Join(Environment.NewLine, new[] { r.Headline }.Concat(r.Lines)) : null;
        switch (outcome.Kind)
        {
            case CardOutcomeKind.Ignored:
                Message = null;
                MessageIsError = false;
                break;
            case CardOutcomeKind.Done:
                Message = success;
                MessageIsError = false;
                break;
            case CardOutcomeKind.Cancelled:
                Message = outcome.Message;
                MessageIsError = false;
                break;
            default:
                Message = outcome.Message;
                MessageIsError = true;
                break;
        }
    }
}

/// <summary>One tool, as a card in a category list: a window to open, a switch to flip, or a button to press.</summary>
public sealed class ToolCardViewModel : CardViewModelBase
{
    readonly CardRunner _runner;
    bool _known;        // the last position read from the system
    bool _shown;        // what the switch shows: the click, until the system answers
    bool _stateFailed;
    string? _blocked;

    public ToolCardViewModel(ITool tool, Func<ITool, Task> open, int index = 0, CardRunner? runner = null)
        : base(index)
    {
        Tool = tool;
        _runner = runner ?? CardRunner.Shared;
        Icon = Icons.Get(tool.IconKey);
        OpenCommand = ReactiveCommand.CreateFromTask(() => open(tool));
        FlipCommand = ReactiveCommand.CreateFromTask(FlipAsync);
        ActCommand = ReactiveCommand.CreateFromTask(FlipAsync);
        State.PropertyChanged += (_, _) => RaiseStateDerived();
    }

    public ITool Tool { get; }
    public StreamGeometry Icon { get; }
    public override string Name => Tool.Name;
    public string Summary => Tool.Summary;
    public bool IsDestructive => Tool.IsDestructive;
    public bool IsReadOnly => Tool.IsReadOnly;

    public bool IsSwitch => Tool.Interaction == CardInteraction.Switch;
    public bool IsAction => Tool.Interaction == CardInteraction.Action;
    public bool IsWindow => Tool.Interaction == CardInteraction.Window;
    public string? ActionVerb => Tool.ActionVerb;

    /// <summary>The setting's current state, for tools that have one. Filled in when the page opens.</summary>
    public StateBadge State { get; } = new();

    /// <summary>
    /// Where the switch sits. Bound TwoWay: a click sets it, which starts the flip;
    /// when the flip ends it is set back to what the system reports - or, if that
    /// cannot be read, to where it was before the click - never left at the click.
    /// </summary>
    public bool SwitchOn
    {
        get => _shown;
        set
        {
            if (value == _shown) return;
            _shown = value;
            this.RaisePropertyChanged();
            if (!Busy) _ = FlipAsync();
        }
    }

    /// <summary>The state in words beside the switch; "Working…" while a flip runs, "Unknown" if it could not be read back.</summary>
    /// <remarks>
    /// Always the switch's own words - On, Off - whatever the tool calls its state.
    /// "Enabled" on one card and "Allowed" on the next read as two different things;
    /// the tool's own label stays in the tooltip.
    /// </remarks>
    public string StatusText => Busy ? "Working…"
        : State.State is { } s ? s.Tone switch
        {
            StateTone.On => "On",
            StateTone.Off => "Off",
            StateTone.Partial => "Partly on",
            _ => s.Label,
        }
        : _stateFailed ? "Unknown"
        : "";

    /// <summary>The tool's own word for its state and the longer story, for the tooltip.</summary>
    public string? StatusTip => State.State is { } s
        ? string.Join(" — ", new[] { s.Label, s.Detail }.Where(t => !string.IsNullOrEmpty(t)))
        : null;

    /// <summary>
    /// How the line under a switch's name opens: where the switch is now. The rest of
    /// the line, <see cref="Effect"/>, is what moving it does - so the card reads
    /// "On now. Switch off: ..." and nobody has to work out which way a tweak points.
    /// </summary>
    public string StateLead => !IsSwitch || State.State is not { } s ? "" : s.Tone switch
    {
        StateTone.On => "On now. ",
        StateTone.Off => "Off now. ",
        StateTone.Partial => "Partly on. ",
        _ => "",
    };

    /// <summary>
    /// A switch's summary describes its change one way round ("Stops Windows from
    /// ..."), which is wrong half the time. The state line replaces it; the summary
    /// is still on the tool's own window.
    /// </summary>
    public bool ShowSummary => !(IsSwitch && HasEffect);

    /// <summary>Why the switch cannot be flipped here, or null when it can.</summary>
    public string? DisabledReason
    {
        get
        {
            if (_blocked is not null) return _blocked;
            if (Tool is WinUtilScriptTool { Entry.Kind: ScriptKind.Feature } && State.IsOn)
                return "Turn it off from Windows Features (optionalfeatures).";
            // A tweak can be applied where its feature is absent, ready if it arrives;
            // anything else that is not on this machine has nothing to flip.
            if (State.IsUnavailable && Tool is not RegistryTweakTool) return State.Detail ?? State.Label;
            return null;
        }
    }

    public bool SwitchEnabled => !Busy && DisabledReason is null;

    public string? Effect => IsWindow ? null : Tool.Effect(State.State);
    public bool HasEffect => !string.IsNullOrEmpty(Effect) && Effect != Summary;
    public IReadOnlyList<CardTag> Tags => IsWindow ? Array.Empty<CardTag>() : CardTags.For(Tool, State.State);
    public IReadOnlyList<TagItem> TagItems => Tags.Select(t => TagItem.For(t, Tool, State.State)).ToList();
    public bool HasTags => TagItems.Count > 0;

    public int StepCount => Tool.Steps.Count;
    public string StepCountText => $"{Tool.Steps.Count} steps";

    public ReactiveCommand<Unit, Unit> OpenCommand { get; }
    public ReactiveCommand<Unit, Unit> FlipCommand { get; }
    public ReactiveCommand<Unit, Unit> ActCommand { get; }

    /// <summary>Flips the switch, or presses the button: Inspect, Run, then read the state back.</summary>
    public async Task FlipAsync()
    {
        if (Busy) return;
        var before = _known;
        SetBusy(true);
        Message = null;

        var outcome = await _runner.RunAsync(Tool).ConfigureAwait(true);
        if (outcome.Kind == CardOutcomeKind.Ignored)
        {
            // The same tool is already running from another card: this click did nothing.
            SetBusy(false);
            _shown = before;
            this.RaisePropertyChanged(nameof(SwitchOn));
            return;
        }
        if (outcome.Kind == CardOutcomeKind.Blocked) _blocked = outcome.Message;

        if (Tool is IHasState)
        {
            await State.LoadAsync(Tool).ConfigureAwait(true);
            _stateFailed = State.State is null;
        }

        SetBusy(false);
        ShowOutcome(outcome, IsAction ? outcome.Message : Tool.NeedsReboot ? "Restart Windows to finish" : null);
        if (State.State is null) _known = before;
        RaiseStateDerived();
    }

    /// <summary>Reads the state again, and lets a switch that was blocked try again.</summary>
    public async Task RefreshAsync()
    {
        _blocked = null;
        if (Tool is IHasState) await State.LoadAsync(Tool).ConfigureAwait(true);
        RaiseStateDerived();
    }

    void SetBusy(bool busy)
    {
        Busy = busy;
        RaiseStateDerived();
    }

    void RaiseStateDerived()
    {
        if (State.State is { } s) _known = s.Tone == StateTone.On;
        if (!Busy && _shown != _known)
        {
            _shown = _known;
            this.RaisePropertyChanged(nameof(SwitchOn));
        }
        this.RaisePropertyChanged(nameof(StatusText));
        this.RaisePropertyChanged(nameof(StatusTip));
        this.RaisePropertyChanged(nameof(StateLead));
        this.RaisePropertyChanged(nameof(ShowSummary));
        this.RaisePropertyChanged(nameof(DisabledReason));
        this.RaisePropertyChanged(nameof(SwitchEnabled));
        this.RaisePropertyChanged(nameof(Effect));
        this.RaisePropertyChanged(nameof(HasEffect));
        this.RaisePropertyChanged(nameof(Tags));
        this.RaisePropertyChanged(nameof(TagItems));
        this.RaisePropertyChanged(nameof(HasTags));
    }
}

/// <summary>Turns a list of tools into cards, folding each picker's options into one picker card.</summary>
public static class CardBuilder
{
    public delegate Func<CancellationToken, Task<PickerState>>? PickerStateFactory(PickerSpec spec);

    /// <summary>The real picker state readers: registry reads on Windows, none elsewhere.</summary>
    public static Func<CancellationToken, Task<PickerState>>? DefaultPickerState(PickerSpec spec)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var registry = new WindowsRegistryAccess();
        return spec.Id switch
        {
            "windows.dns-picker" => ct => PickerStates.Dns(registry, ct),
            "windows.updates-picker" => ct => PickerStates.WindowsUpdate(registry, ct),
            _ => null,
        };
    }

    public static List<CardViewModelBase> Build(
        IReadOnlyList<ITool> tools, Func<ITool, Task> open, CardRunner runner, PickerStateFactory pickerState)
    {
        var cards = new List<CardViewModelBase>();
        var placed = new HashSet<string>();
        foreach (var tool in tools)
        {
            var spec = CardAudit.Pickers.FirstOrDefault(p => p.OptionIds.Contains(tool.Id));
            if (spec is not null && pickerState(spec) is { } read)
            {
                if (placed.Add(spec.Id))
                    cards.Add(new PickerCardViewModel(spec, tools, read, runner, index: cards.Count, open: open));
                continue;
            }
            cards.Add(new ToolCardViewModel(tool, open, cards.Count, runner));
        }
        return cards;
    }

    /// <summary>Reads every card's state: switches and pills from their tools, pickers from the system.</summary>
    public static void Refresh(IEnumerable<CardViewModelBase> cards)
    {
        foreach (var card in cards)
        {
            switch (card)
            {
                case ToolCardViewModel t:
                    _ = t.RefreshAsync();
                    break;
                case PickerCardViewModel p:
                    _ = p.LoadAsync();
                    break;
            }
        }
    }
}

/// <summary>
/// A category page: its tools as cards. Also used for search results, where the
/// heading names the query instead of a category.
/// </summary>
public sealed class CategoryViewModel : ViewModelBase
{
    public CategoryViewModel(
        CategoryInfo info, OSKind os, IReadOnlyList<ITool> tools, Func<ITool, Task> open,
        CardRunner? runner = null, CardBuilder.PickerStateFactory? pickerState = null)
    {
        Info = info;
        Name = info.Name;
        Icon = Icons.Get(info.IconKey);
        OsName = CategoryCatalog.DisplayName(os);
        Cards = CardBuilder.Build(tools, open, runner ?? CardRunner.Shared, pickerState ?? CardBuilder.DefaultPickerState);
        CountText = tools.Count == 1 ? "1 tool" : $"{tools.Count} tools";

        // The badge states what is true of this category rather than repeating a
        // slogan: it stops being honest the moment one tool here needs elevation.
        var elevated = tools.Count(t => t.RequiresElevation);
        NeedsElevation = elevated > 0;
        ElevationText = elevated == 0
            ? "No elevation needed"
            : elevated == tools.Count
                ? "Needs administrator"
                : $"{elevated} of {tools.Count} need administrator";
    }

    public CategoryInfo Info { get; }
    public string Name { get; }
    public StreamGeometry Icon { get; }
    public string OsName { get; }
    public IReadOnlyList<CardViewModelBase> Cards { get; }
    public string CountText { get; }
    public bool NeedsElevation { get; }
    public string ElevationText { get; }

    bool _statesLoaded;

    /// <summary>
    /// Reads every card's state once, when the page is first shown, and again after a
    /// tool window closes (see <see cref="RefreshStates"/>). Cheap by contract: only
    /// tools implementing <see cref="IHasState"/> are asked, and pickers' registry reads.
    /// </summary>
    public void EnsureStates()
    {
        if (_statesLoaded) return;
        RefreshStates();
    }

    public void RefreshStates()
    {
        _statesLoaded = true;
        CardBuilder.Refresh(Cards);
    }
}

/// <summary>
/// The page shown while the top-bar search box has text in it. Deliberately a
/// separate view model rather than a mode on <see cref="CategoryViewModel"/>: it has
/// its own empty state, and results span categories.
/// </summary>
public sealed class SearchViewModel : ViewModelBase
{
    readonly ToolRegistry _registry;
    readonly Func<ITool, Task> _open;
    readonly CardRunner _runner;
    readonly CardBuilder.PickerStateFactory _pickerState;

    public SearchViewModel(ToolRegistry registry, Func<ITool, Task> open,
        CardRunner? runner = null, CardBuilder.PickerStateFactory? pickerState = null)
    {
        _registry = registry;
        _open = open;
        _runner = runner ?? CardRunner.Shared;
        _pickerState = pickerState ?? CardBuilder.DefaultPickerState;
    }

    string _query = "";
    public string Query
    {
        get => _query;
        private set => this.RaiseAndSetIfChanged(ref _query, value);
    }

    List<CardViewModelBase> _cards = new();
    public List<CardViewModelBase> Cards
    {
        get => _cards;
        private set
        {
            this.RaiseAndSetIfChanged(ref _cards, value);
            this.RaisePropertyChanged(nameof(HasResults));
            this.RaisePropertyChanged(nameof(CountText));
        }
    }

    public bool HasResults => Cards.Count > 0;

    public string CountText => Cards.Count switch
    {
        0 => "No tool matches",
        1 => "1 tool matches",
        _ => $"{Cards.Count} tools match",
    };

    public void Apply(string query)
    {
        Query = query;
        Cards = CardBuilder.Build(_registry.Search(query), _open, _runner, _pickerState);
        CardBuilder.Refresh(Cards);
    }
}
