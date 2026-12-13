using System.ComponentModel;
using OsXos.Tools;

namespace OsXos.ViewModels;

/// <summary>One row on the Review stage: a found item, or a line of a report.</summary>
public sealed class PreviewRow : INotifyPropertyChanged
{
    readonly ReviewList? _owner;
    bool _checked = true;

    internal PreviewRow(PreviewItem item, ReviewList? owner, bool canPick)
    {
        Item = item;
        _owner = owner;
        CanPick = canPick;
        SizeText = item.Bytes is { } b ? FileSweep.FormatBytes(b) : item.Value ?? "";
    }

    public PreviewItem Item { get; }
    public string Label => Item.Label;
    public string? Detail => Item.Detail;
    public string SizeText { get; }
    public bool HasSize => SizeText.Length > 0;
    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public bool IsItem => Item.Kind == PreviewKind.Row;
    public bool IsHeading => Item.Kind == PreviewKind.Heading;
    public bool IsFact => Item.Kind == PreviewKind.Fact;
    public bool IsRaw => Item.Kind == PreviewKind.Raw;

    /// <summary>Whether this row has a checkbox at all.</summary>
    public bool CanPick { get; }

    /// <summary>The same for every row of a list. See <see cref="ReviewList.RowHeight"/>.</summary>
    public double Height { get; internal set; } = 38;

    public bool IsChecked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            _owner?.RowChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal bool Matches(string filter) =>
        Label.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
        (Detail?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
        SizeText.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>
/// What Review shows and what Run is handed: the rows, the filter over them, and —
/// for a tool that lets rows be unticked — which ones are still ticked.
///
/// Kept apart from the window's view model so it can be tested without a window.
/// </summary>
public sealed class ReviewList
{
    public static readonly ReviewList Empty = new(new ToolPreview(Array.Empty<PreviewItem>(), ""), false);

    readonly ToolPreview _preview;
    readonly List<PreviewRow> _rows;
    bool _bulk;

    public ReviewList(ToolPreview preview, bool picks)
    {
        _preview = preview;
        Picks = picks && preview.Items.Count > 0;
        _rows = preview.Items.Select(i => new PreviewRow(i, this, Picks)).ToList();

        // Rows share one height so the virtualizing list can know its length
        // without measuring forty thousand of them. Lines of a report are short;
        // found items carry a second line.
        RowHeight = _rows.Any(r => r.IsItem) ? 38 : 26;
        foreach (var row in _rows) row.Height = RowHeight;
    }

    public bool Picks { get; }
    public int Count => _rows.Count;
    public double RowHeight { get; }

    /// <summary>Raised when a tick changes — once for a whole All or None.</summary>
    public event Action? Changed;

    /// <summary>False only when everything has been unticked: Run would do nothing.</summary>
    public bool AnythingToRun => !Picks || _rows.Any(r => r.IsChecked);

    public IReadOnlyList<PreviewItem> Selected() =>
        _rows.Where(r => r.IsChecked).Select(r => r.Item).ToList();

    /// <summary>
    /// The rows a filter leaves. A heading stays when something under it matches,
    /// and a heading that matches itself keeps its whole section — filtering for
    /// "Wi-Fi" shows that adapter, not just the line with its name on it.
    /// </summary>
    public IReadOnlyList<PreviewRow> Visible(string? filter)
    {
        filter = filter?.Trim() ?? "";
        if (filter.Length == 0) return _rows;

        var shown = new List<PreviewRow>();
        PreviewRow? heading = null;
        var headingShown = false;
        var wholeSection = false;

        foreach (var row in _rows)
        {
            if (row.IsHeading)
            {
                heading = row;
                wholeSection = row.Matches(filter);
                headingShown = wholeSection;
                if (wholeSection) shown.Add(row);
                continue;
            }

            if (!wholeSection && !row.Matches(filter)) continue;
            if (heading is not null && !headingShown)
            {
                shown.Add(heading);
                headingShown = true;
            }
            shown.Add(row);
        }

        return shown;
    }

    public void SetAll(IEnumerable<PreviewRow> rows, bool ticked)
    {
        if (!Picks) return;
        _bulk = true;
        try
        {
            foreach (var row in rows) row.IsChecked = ticked;
        }
        finally
        {
            _bulk = false;
        }
        Changed?.Invoke();
    }

    internal void RowChanged()
    {
        if (!_bulk) Changed?.Invoke();
    }

    /// <summary>
    /// The tool's own summary while everything is ticked, since that is what it
    /// described. Once something is unticked, what is actually about to happen.
    /// </summary>
    public string Summary
    {
        get
        {
            if (!Picks) return _preview.Summary;
            var ticked = _rows.Where(r => r.IsChecked).ToList();
            if (ticked.Count == _rows.Count) return _preview.Summary;
            if (ticked.Count == 0) return "Nothing is ticked, so there is nothing to remove.";

            var bytes = ticked.Sum(r => r.Item.Bytes ?? 0);
            var size = _rows.Any(r => r.Item.Bytes.HasValue) ? $" — {FileSweep.FormatBytes(bytes)}" : "";
            return $"{ticked.Count:N0} of {_rows.Count:N0} ticked{size}. Unticked rows are left exactly as they are.";
        }
    }

    /// <summary>The whole list as text, headings set off by a blank line.</summary>
    public string Text() => string.Join("\n", _rows.Select(r =>
        r.IsHeading ? $"\n{r.Label}" : r.IsFact ? $"  {r.Label}: {r.Detail}" : r.IsRaw ? r.Label : "  " + CommandReportTool.Line(r.Item)));
}
