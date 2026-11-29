using OsXos.Tools;

namespace OsXos.ViewModels;

public enum CardOutcomeKind
{
    Done,
    Failed,
    Blocked,
    Cancelled,

    /// <summary>The same tool was already running from another card; nothing was done.</summary>
    Ignored,
}

/// <summary>What happened when a card ran its tool, in the few words the card shows.</summary>
public sealed record CardOutcome(CardOutcomeKind Kind, string Message, ToolResult? Result = null)
{
    public const string CancelledMessage = "Cancelled — nothing changed";
}

/// <summary>
/// Runs a tool from its card: the tool's own <see cref="ITool.InspectAsync"/>, then
/// <see cref="ITool.RunAsync"/> on that preview — the same two calls the window makes,
/// minus the reading. Elevated runs share one gate, so UAC prompts arrive one at a time.
/// </summary>
public sealed class CardRunner
{
    /// <summary>The app-wide runner: one elevation gate for every card.</summary>
    public static CardRunner Shared { get; } = new(new SemaphoreSlim(1, 1));

    readonly SemaphoreSlim _elevatedGate;
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _running = new();

    public CardRunner(SemaphoreSlim elevatedGate) => _elevatedGate = elevatedGate;

    public async Task<CardOutcome> RunAsync(ITool tool, CancellationToken ct = default)
    {
        // One run per tool at a time, whichever card - category or search - asked.
        if (!_running.TryAdd(tool.Id, 0)) return new CardOutcome(CardOutcomeKind.Ignored, "");
        var held = false;
        try
        {
            // A tool known to need rights takes the gate before it looks, so its
            // preview is never read while another elevated run is still changing things.
            if (tool.RequiresElevation)
            {
                await _elevatedGate.WaitAsync(ct).ConfigureAwait(false);
                held = true;
            }

            var preview = await Task.Run(() => tool.InspectAsync(ct), ct).ConfigureAwait(false);
            if (!preview.CanRun) return new CardOutcome(CardOutcomeKind.Blocked, preview.Blocker ?? preview.Summary);

            if (preview.NeedsElevation && !held)
            {
                await _elevatedGate.WaitAsync(ct).ConfigureAwait(false);
                held = true;
            }
            var result = await Task.Run(() => tool.RunAsync(preview, ct), ct).ConfigureAwait(false);

            if (result.Ok) return new CardOutcome(CardOutcomeKind.Done, result.Headline, result);
            if (result.Headline.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
                return new CardOutcome(CardOutcomeKind.Cancelled, CardOutcome.CancelledMessage, result);

            var first = result.Lines.FirstOrDefault();
            return new CardOutcome(CardOutcomeKind.Failed, first is null ? result.Headline : $"{result.Headline}: {first}", result);
        }
        catch (OperationCanceledException)
        {
            return new CardOutcome(CardOutcomeKind.Cancelled, CardOutcome.CancelledMessage);
        }
        catch (Exception ex)
        {
            return new CardOutcome(CardOutcomeKind.Failed, ex.Message);
        }
        finally
        {
            if (held) _elevatedGate.Release();
            _running.TryRemove(tool.Id, out _);
        }
    }
}

/// <summary>Where a card asks "are you sure?" — set by the main window; declines until it is.</summary>
public static class CardDialogs
{
    public static Func<string, Task<bool>> Confirm { get; set; } = _ => Task.FromResult(false);
}
