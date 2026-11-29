using Avalonia.Media;
using OsXos.Tools;
using OsXos.Tools.Windows;
using ReactiveUI;

namespace OsXos.ViewModels;

/// <summary>One option of a picker card: the tool that applies it, and its short label.</summary>
public sealed record PickerOption(string Id, string Label, ITool Tool)
{
    public override string ToString() => Label;
}

/// <summary>
/// A family of mutually exclusive tools — DNS providers, Windows Update modes — as one
/// card with a dropdown. The current choice is read from the system; choosing another
/// runs that option's tool, asking first for the options its spec marks.
/// </summary>
public sealed class PickerCardViewModel : CardViewModelBase
{
    static readonly string[] Prefixes = { "Set DNS to ", "Reset DNS to ", "Windows Update: " };

    readonly PickerSpec _spec;
    readonly Func<CancellationToken, Task<PickerState>> _read;
    readonly CardRunner _runner;
    readonly Func<string, Task<bool>> _confirm;
    bool _loading;

    public PickerCardViewModel(PickerSpec spec, IReadOnlyList<ITool> options, Func<CancellationToken, Task<PickerState>> read,
        CardRunner runner, Func<string, Task<bool>>? confirm = null, int index = 0, Func<ITool, Task>? open = null)
        : base(index)
    {
        OpenCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (open is not null && (Selected ?? Options.FirstOrDefault()) is { } option) await open(option.Tool);
        });
        _spec = spec;
        _read = read;
        _runner = runner;
        _confirm = confirm ?? (text => CardDialogs.Confirm(text));
        Options = spec.OptionIds
            .Select(id => options.FirstOrDefault(t => t.Id == id))
            .Where(t => t is not null)
            .Select(t => new PickerOption(t!.Id, Label(t.Name), t))
            .ToList();
        Icon = Icons.Get(Options.FirstOrDefault()?.Tool.IconKey ?? "IconSystem");
        Tags = Options.Any(o => o.Tool.RequiresElevation) ? new[] { CardTag.Admin } : Array.Empty<CardTag>();
    }

    static string Label(string name)
    {
        foreach (var p in Prefixes)
            if (name.StartsWith(p, StringComparison.Ordinal)) return name[p.Length..];
        return name;
    }

    public override string Name => _spec.Name;
    public string Summary => _spec.Summary;
    public StreamGeometry Icon { get; }
    public IReadOnlyList<PickerOption> Options { get; }

    /// <summary>The arrow: the full window for the selected option, or the first one.</summary>
    public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> OpenCommand { get; }
    public IReadOnlyList<CardTag> Tags { get; }
    public IReadOnlyList<TagItem> TagItems => Tags.Select(t => TagItem.For(t, null, null)).ToList();

    PickerOption? _selected;
    /// <summary>The option the machine is on. Set by the dropdown, which runs it.</summary>
    public PickerOption? Selected
    {
        get => _selected;
        set
        {
            if (_loading || Busy || Equals(value, _selected)) { this.RaiseAndSetIfChanged(ref _selected, value); return; }
            if (value is not null) _ = ChooseAsync(value);
        }
    }

    string _status = "";
    public string StatusText { get => Busy ? "Working…" : _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }

    string? _detail;
    public string? Detail { get => _detail; private set => this.RaiseAndSetIfChanged(ref _detail, value); }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        PickerState state;
        try { state = await _read(ct).ConfigureAwait(true); }
        catch { state = new PickerState(null, "Unknown"); }

        _loading = true;
        try
        {
            _selected = Options.FirstOrDefault(o => o.Id == state.SelectedId);
            this.RaisePropertyChanged(nameof(Selected));
        }
        finally
        {
            _loading = false;
        }
        StatusText = state.Label;
        Detail = state.Detail;
        this.RaisePropertyChanged(nameof(StatusText));
    }

    public async Task ChooseAsync(PickerOption option)
    {
        if (Busy) return;
        var before = _selected;

        // Publish the choice first, so reverting it after a declined confirm is a
        // change the dropdown sees - otherwise it keeps showing the refused option.
        _selected = option;
        this.RaisePropertyChanged(nameof(Selected));

        if (_spec.ConfirmIds.Contains(option.Id) && !await _confirm(_spec.ConfirmText).ConfigureAwait(true))
        {
            _selected = before;
            this.RaisePropertyChanged(nameof(Selected));
            return;
        }
        SetBusy(true);
        var outcome = await _runner.RunAsync(option.Tool).ConfigureAwait(true);
        SetBusy(false);
        ShowOutcome(outcome, success: null);
        await LoadAsync().ConfigureAwait(true);
    }

    void SetBusy(bool busy)
    {
        Busy = busy;
        this.RaisePropertyChanged(nameof(StatusText));
    }
}
