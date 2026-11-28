namespace OsXos.Tools;

/// <summary>
/// Where the space in your home folder went: every top-level folder with its size,
/// and the biggest folders inside the biggest of those. Read-only — it points at
/// what is large and says which folders belong to apps rather than to you, and
/// leaves deleting to you or to the tool built for that cache.
/// </summary>
public sealed class DiskUsageTool : ITool
{
    const int Biggest = 6;
    const int Inside = 5;

    readonly OSKind _os;
    readonly string _root;

    public DiskUsageTool(OSKind os) : this(os, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) { }

    public DiskUsageTool(OSKind os, string root)
    {
        _os = os;
        _root = root;
    }

    public string Id => _os switch
    {
        OSKind.Windows => "windows.disk-usage",
        OSKind.MacOS => "macos.disk-usage",
        _ => "linux.disk-usage",
    };

    public OSKind Platform => _os;
    public ToolCategory Category => ToolCategory.System;
    public string Name => "Disk Usage Report";
    public string Summary => "Find the biggest folders in your home folder, and see which ones belong to apps rather than to you.";
    public string IconKey => "IconFolder";
    public string? Warning => null;
    public bool IsDestructive => false;
    public bool IsReadOnly => true;

    public IReadOnlyList<ToolStep> Steps => new ToolStep[]
    {
        new("Measure your home folder",
            $"Every folder directly inside {_root}, walked to the bottom and added up. Shortcuts, symbolic links and junctions are not followed, so nothing is counted twice and nothing outside your home is entered."),
        new("Look one level deeper where it matters",
            $"For the {Biggest} biggest folders, the {Inside} biggest folders inside each are listed too, so a large Downloads or {ProtectedExample} points at what is actually large."),
        new("Mark what belongs to apps",
            $"{ProtectedExample} and the other folders apps manage are marked protected: deleting inside them by hand breaks apps. osXos's cleanup tools take only the parts of them that are safe to remove."),
        new("Change nothing",
            "This is a report. Nothing is moved or deleted, and Inspect again measures afresh. Folders Windows or macOS will not let your account read are skipped and named."),
    };

    string ProtectedExample => _os switch
    {
        OSKind.Windows => "AppData",
        OSKind.MacOS => "Library",
        _ => ".cache or .local",
    };

    /// <summary>Folders apps own. Big is normal for them; deleting inside them by hand is not.</summary>
    bool IsProtected(string name) => _os switch
    {
        OSKind.Windows => name.Equals("AppData", StringComparison.OrdinalIgnoreCase),
        OSKind.MacOS => name is "Library" or "Applications",
        _ => name is ".cache" or ".local" or ".config" or ".var" or "snap",
    };

    static readonly EnumerationOptions Shallow = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
    };

    static readonly EnumerationOptions Deep = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = true,
    };

    static long FilesIn(DirectoryInfo dir, EnumerationOptions options)
    {
        long total = 0;
        try
        {
            foreach (var f in dir.EnumerateFiles("*", options))
            {
                try { total += f.Length; } catch { /* vanished */ }
            }
        }
        catch
        {
            // Unreadable folder: counted as what we could see.
        }
        return total;
    }

    sealed record Measured(string Path, string Name, long Bytes, IReadOnlyList<(string Name, long Bytes)> Children);

    static Measured Measure(DirectoryInfo dir, CancellationToken ct)
    {
        var children = new List<(string, long)>();
        try
        {
            foreach (var child in dir.EnumerateDirectories("*", Shallow))
            {
                ct.ThrowIfCancellationRequested();
                children.Add((child.Name, FilesIn(child, Deep)));
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* unreadable */ }

        var total = FilesIn(dir, Shallow) + children.Sum(c => c.Item2);
        return new Measured(dir.FullName, dir.Name, total, children.OrderByDescending(c => c.Item2).ToList());
    }

    public Task<ToolPreview> InspectAsync(CancellationToken ct) => Task.Run(() =>
    {
        var home = new DirectoryInfo(_root);
        if (!home.Exists) return ToolPreview.Blocked($"{_root} could not be found.");

        var top = new List<Measured>();
        foreach (var dir in home.EnumerateDirectories("*", Shallow))
        {
            ct.ThrowIfCancellationRequested();
            top.Add(Measure(dir, ct));
        }
        var loose = FilesIn(home, Shallow);

        top = top.OrderByDescending(m => m.Bytes).ToList();
        var total = top.Sum(m => m.Bytes) + loose;
        if (total == 0) return ToolPreview.Blocked("Your home folder is empty, or none of it could be read.");

        var items = new List<PreviewItem>();
        foreach (var (m, rank) in top.Select((m, i) => (m, i)))
        {
            var share = total == 0 ? 0 : m.Bytes * 100.0 / total;
            var tag = IsProtected(m.Name) ? " · protected — managed by apps" : "";
            items.Add(new PreviewItem(m.Path, $"{FileSweep.FormatBytes(m.Bytes)} · {share:0.#}% of your home{tag}"));
            if (rank < Biggest)
                foreach (var (name, bytes) in m.Children.Take(Inside).Where(c => c.Bytes > 0))
                    items.Add(new PreviewItem("    " + Path.Combine(m.Path, name), FileSweep.FormatBytes(bytes)));
        }
        if (loose > 0) items.Add(new PreviewItem($"Files directly in {_root}", FileSweep.FormatBytes(loose)));

        return new ToolPreview(items,
            $"Your home folder holds {FileSweep.FormatBytes(total)}. Read-only snapshot — nothing was changed. Inspect again to refresh.");
    }, ct);

    public Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
        Task.FromResult(preview.CanRun
            ? ToolResult.Success(Name, preview.Items.Select(i => $"{i.Label.Trim()} — {i.Detail}").ToArray())
            : ToolResult.Failure("Report unavailable", preview.Blocker!));
}
