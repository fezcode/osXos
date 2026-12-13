namespace OsXos.Tools;

/// <summary>Local command diagnostics, captured once during Review and never rerun by Result.</summary>
public abstract class CommandReportTool : ITool
{
    readonly IProcessRunner _runner;
    protected abstract ShellCommand Command { get; }

    protected CommandReportTool(IProcessRunner runner) => _runner = runner;

    /// <summary>
    /// Shapes the utility's output into headed rows with a one-line finding, or
    /// returns null to show it as it came.
    /// </summary>
    protected virtual Report? Read(string output) => null;

    /// <summary>A row as one line of text, for the copied report and the batch result.</summary>
    public static string Line(PreviewItem item) =>
        string.Join(" — ", new[] { item.Label, item.Detail, item.Value }.Where(s => !string.IsNullOrEmpty(s)));

    public abstract string Id { get; }
    public abstract OSKind Platform { get; }
    protected virtual string MissingCommandHint => "Install the system utility or check that it is on PATH.";
    public abstract ToolCategory Category { get; }
    public abstract string Name { get; }
    public abstract string Summary { get; }
    public abstract string IconKey { get; }
    public string? Warning => null;
    public bool IsDestructive => false;
    public bool IsReadOnly => true;
    public abstract IReadOnlyList<ToolStep> Steps { get; }

    public async Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!_runner.Exists(Command.File))
            return ToolPreview.Blocked($"{Path.GetFileName(Command.File)} could not be found. {MissingCommandHint}");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        ProcessOutcome outcome;
        try
        {
            outcome = await _runner.RunAsync(Command, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            return ToolPreview.Blocked("The diagnostic did not finish within 20 seconds. Try inspecting again.");
        }

        // ProcessRunner can return cancellation as a failed outcome instead of throwing.
        ct.ThrowIfCancellationRequested();
        if (timeout.IsCancellationRequested)
            return ToolPreview.Blocked("The diagnostic did not finish within 20 seconds. Try inspecting again.");

        if (!outcome.Ok)
        {
            var details = string.Join("\n", new[] { outcome.StdOut.Trim(), outcome.StdErr.Trim() }
                .Where(s => s.Length > 0));
            return ToolPreview.Blocked($"Could not read {Name.ToLowerInvariant()} (exit code {outcome.ExitCode}).\n{details}".Trim());
        }

        if (string.IsNullOrWhiteSpace(outcome.StdOut))
            return ToolPreview.Blocked("The diagnostic returned no report. Try inspecting again.");

        // A report that knows its utility's shape leads with what was found. Any
        // other, and any output that shape does not fit, is shown as it came: the
        // utility's own wording and indentation, one line per row.
        var report = Read(outcome.StdOut);
        var items = report?.Items.ToList() ?? outcome.StdOut.Replace("\r\n", "\n").Split('\n')
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => PreviewItem.Raw(line.TrimEnd()))
            .ToList();
        if (!string.IsNullOrWhiteSpace(outcome.StdErr))
            items.AddRange(outcome.StdErr.Replace("\r\n", "\n").Split('\n')
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => new PreviewItem(line.TrimEnd(), "Diagnostic message")));

        return new ToolPreview(items,
            report?.Summary ?? "Read-only snapshot. Nothing was changed. Open it again to refresh.");
    }

    public Task<ToolResult> RunAsync(
        ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!preview.CanRun)
            return Task.FromResult(ToolResult.Failure("Report unavailable", preview.Blocker!));

        return Task.FromResult(ToolResult.Success(Name,
            preview.Items.Select(Line).ToArray()));
    }
}

/// <summary>A parsed report: its rows, and the sentence that says what they add up to.</summary>
public sealed record Report(IReadOnlyList<PreviewItem> Items, string Summary);
