using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace OsXos.Tools.Windows;

/// <summary>
/// One switch over a WinUtil entry and its separate Undo entry. Running it runs
/// whichever half undoes the current state, with that half's own Review and
/// elevation; state comes from a cheap, unelevated read of what the apply half writes.
/// </summary>
public sealed class PairSwitchTool : ITool, IHasState
{
    readonly ITool _apply;
    readonly ITool _undo;
    readonly Func<CancellationToken, Task<bool?>> _isApplied;
    ITool? _inspected;

    public PairSwitchTool(ITool apply, ITool undo, Func<CancellationToken, Task<bool?>> isApplied)
    {
        _apply = apply;
        _undo = undo;
        _isApplied = isApplied;
    }

    /// <summary>The half that applies WinUtil's change; its provenance is the pair's.</summary>
    public ITool Apply => _apply;

    public string Id => _apply.Id;
    public OSKind Platform => _apply.Platform;
    public ToolCategory Category => _apply.Category;
    public string Name => CardNames.Switches.TryGetValue(Id, out var n) ? n.Name : _apply.Name;
    public string Summary => _apply.Summary;
    public string IconKey => _apply.IconKey;
    public string? Warning => _apply.Warning;
    public bool IsDestructive => _apply.IsDestructive || _undo.IsDestructive;
    public bool RequiresElevation => _apply.RequiresElevation || _undo.RequiresElevation;
    public bool NeedsReboot => _apply.NeedsReboot;
    public IReadOnlyList<ToolStep> Steps => _apply.Steps;

    public async Task<ToolState> ReadStateAsync(CancellationToken ct) =>
        await _isApplied(ct).ConfigureAwait(false) switch
        {
            true => new ToolState("Off", StateTone.Off, "WinUtil's change is applied."),
            false => new ToolState("On", StateTone.On, "Windows' default."),
            null => new ToolState("Unknown", StateTone.Unavailable, "Its current state could not be read on this PC."),
        };

    public string? Effect(ToolState? state) => state?.Tone == StateTone.Off
        ? CardTags.Line(true, "Runs WinUtil's undo script: " + _undo.Summary)
        : CardTags.Line(false, _apply.Summary);

    public async Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        // Run acts on the half Review showed, never on a fresh read.
        _inspected = await _isApplied(ct).ConfigureAwait(false) == true ? _undo : _apply;
        return await _inspected.InspectAsync(ct).ConfigureAwait(false);
    }

    public Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
        _inspected is { } half
            ? half.RunAsync(preview, ct, progress)
            : Task.FromResult(ToolResult.Failure("Nothing to run", "Inspect first."));
}

/// <summary>
/// Which WinUtil pairs become one switch, and how each one's state is read.
/// Reserved Storage and Legacy F8 Boot Recovery are not here: reading them needs
/// administrator rights (DISM, bcdedit). Neither is Logitech's, whose script leaves
/// no single readable marker. Those stay as two buttons each.
/// </summary>
public static class PairSwitches
{
    public const string AllFoldersShell = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell";

    /// <summary>Replaces each readable apply/undo pair in a catalogue with one switch at the apply entry's place.</summary>
    public static IReadOnlyList<ITool> Merge(IReadOnlyList<ITool> tools, IRegistryAccess registry, Func<string, bool?>? storeDenied = null)
    {
        storeDenied ??= StoreDbDenied;
        var pairs = new Dictionary<string, Func<CancellationToken, Task<bool?>>>
        {
            ["windows.winutil-explorer-folder-discovery"] = _ => Task.FromResult<bool?>(
                registry.GetValue(RegHive.CurrentUser, AllFoldersShell, "FolderType") is string type &&
                type.Equals("NotSpecified", StringComparison.OrdinalIgnoreCase)),
            ["windows.winutil-store-search"] = _ => Task.FromResult(storeDenied(StoreDbPath)),
        };

        var byId = tools.ToDictionary(t => t.Id);
        var result = new List<ITool>();
        foreach (var tool in tools)
        {
            if (tool.Id.EndsWith("-undo", StringComparison.Ordinal) && pairs.ContainsKey(tool.Id[..^"-undo".Length])) continue;
            result.Add(pairs.TryGetValue(tool.Id, out var read) && byId.TryGetValue(tool.Id + "-undo", out var undo)
                ? new PairSwitchTool(tool, undo, read)
                : tool);
        }
        return result;
    }

    static string StoreDbPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "LocalState", "store.db");

    /// <summary>True when store.db denies Everyone, which is how WinUtil's entry blocks it; null when unreadable.</summary>
    static bool? StoreDbDenied(string path)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return null;
        return Denied(path);
    }

    [SupportedOSPlatform("windows")]
    static bool? Denied(string path)
    {
        try
        {
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            return new FileInfo(path).GetAccessControl()
                .GetAccessRules(true, true, typeof(SecurityIdentifier))
                .OfType<FileSystemAccessRule>()
                .Any(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(everyone));
        }
        catch
        {
            return null;
        }
    }
}
