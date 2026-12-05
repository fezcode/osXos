using System.Text;
using System.Text.RegularExpressions;

namespace OsXos.Tools.Windows;

/// <summary>
/// Telemetry off in VS Code and the editors built on it — Insiders, VSCodium, Cursor,
/// Windsurf, Antigravity — by setting <c>"telemetry.telemetryLevel": "off"</c> in each one's user
/// settings.json, the switch their Settings page flips. These editors read no
/// environment variable for it, which is why this is not part of
/// <see cref="OsXosTweaks.DeveloperTelemetry"/>.
///
/// settings.json is JSON with comments, so it is never re-serialised: only the one
/// line is written or rewritten, and everything else in the file stays byte for byte.
/// Undo sets VS Code's own default, "all".
/// </summary>
public sealed class EditorTelemetryTool : ITool, IHasState
{
    public const string Key = "telemetry.telemetryLevel";

    /// <summary>Folder names under %APPDATA% and the product each belongs to.</summary>
    public static readonly IReadOnlyList<(string Folder, string Product)> Editors = new[]
    {
        ("Code", "VS Code"),
        ("Code - Insiders", "VS Code Insiders"),
        ("VSCodium", "VSCodium"),
        ("Cursor", "Cursor"),
        ("Windsurf", "Windsurf"),
        ("Antigravity", "Antigravity"),
        ("Antigravity IDE", "Antigravity IDE"),
    };

    static readonly Regex Existing = new("\"telemetry\\.telemetryLevel\"\\s*:\\s*\"(?<v>[^\"]*)\"", RegexOptions.Compiled);

    readonly Func<IReadOnlyList<(string Product, string SettingsFile)>> _installed;

    public EditorTelemetryTool() : this(Installed) { }

    public EditorTelemetryTool(Func<IReadOnlyList<(string Product, string SettingsFile)>> installed) => _installed = installed;

    /// <summary>Editors whose user settings folder exists: installed and run at least once.</summary>
    static IReadOnlyList<(string Product, string SettingsFile)> Installed()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Editors
            .Select(e => (e.Product, Dir: Path.Combine(appData, e.Folder, "User")))
            .Where(e => Directory.Exists(e.Dir))
            .Select(e => (e.Product, Path.Combine(e.Dir, "settings.json")))
            .ToList();
    }

    public string Id => "windows.editor-telemetry";
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.Privacy;
    public string Name => CardNames.Switches[Id].Name;
    public string Summary => "Set telemetry to off in VS Code, VS Code Insiders, VSCodium, Cursor, Windsurf and Antigravity — whichever are installed.";
    public string IconKey => "IconDeveloper";
    public bool IsDestructive => false;
    public string? Warning => null;

    public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
    {
        new("Which editors",
            "VS Code and the editors built on it keep their settings in %APPDATA%\\<editor>\\User\\settings.json. osXos looks for VS Code, Insiders, VSCodium, Cursor, Windsurf and Google Antigravity, and touches only those whose settings folder exists."),
        new("Set one line",
            "\"telemetry.telemetryLevel\": \"off\" — the same setting as Settings → Telemetry Level. settings.json may contain comments, so osXos writes only that line and leaves the rest of the file exactly as it was. Extensions with their own telemetry switch (Red Hat's, for example) are not covered; most also honour this setting."),
        new("Open editors pick it up",
            "VS Code watches settings.json, so the change applies straight away, without a restart."),
        new("Run it again to undo",
            "The line is set to \"all\", VS Code's default. No administrator rights."),
    };

    // ---- the one-line edit (public for the tests) ----

    /// <summary>The value settings.json gives the key now, or null when it is absent.</summary>
    public static string? Level(string text) => Existing.Match(text) is { Success: true } m ? m.Groups["v"].Value : null;

    /// <summary>settings.json text with the key set to <paramref name="level"/>, everything else untouched.</summary>
    public static string WithLevel(string text, string level)
    {
        var line = $"\"{Key}\": \"{level}\"";
        if (Existing.IsMatch(text)) return Existing.Replace(text, line, 1);

        var open = text.IndexOf('{');
        if (open < 0) return "{\n    " + line + "\n}\n";
        // An empty object takes the line without a comma; otherwise it goes first, comma after.
        var rest = text[(open + 1)..];
        var empty = rest.TrimStart().StartsWith('}');
        return text[..(open + 1)] + "\n    " + line + (empty ? "\n" : ",") + rest;
    }

    // ---- state ----

    sealed record Editor(string Product, string File, string? Level);

    IReadOnlyList<Editor> Read() => _installed()
        .Select(e => new Editor(e.Product, e.SettingsFile, File.Exists(e.SettingsFile) ? Level(SafeRead(e.SettingsFile)) : null))
        .ToList();

    static string SafeRead(string file)
    {
        try { return File.ReadAllText(file); } catch { return ""; }
    }

    static bool Off(Editor e) => string.Equals(e.Level, "off", StringComparison.OrdinalIgnoreCase);

    public Task<ToolState> ReadStateAsync(CancellationToken ct)
    {
        var editors = Read();
        if (editors.Count == 0)
            return Task.FromResult(new ToolState("Not on this PC", StateTone.Unavailable, "None of VS Code, Insiders, VSCodium, Cursor, Windsurf or Antigravity is installed."));
        var off = editors.Count(Off);
        return Task.FromResult(off switch
        {
            0 => new ToolState("Telemetry on", StateTone.On, string.Join(", ", editors.Select(e => e.Product)) + " send telemetry."),
            _ when off == editors.Count => new ToolState("Telemetry off", StateTone.Off, "Telemetry is off in " + string.Join(", ", editors.Select(e => e.Product)) + "."),
            _ => new ToolState("Partly off", StateTone.Partial, $"Off in {off} of {editors.Count} editors; running the tool turns it off in the rest."),
        });
    }

    public string? Effect(ToolState? state) => state?.Tone == StateTone.Off
        ? CardTags.Line(true, "the editors go back to VS Code's default telemetry level.")
        : CardTags.Line(false, "VS Code and the editors built on it send no telemetry.");

    IReadOnlyList<Editor>? _inspected;
    bool _turnOff;

    public Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        var editors = Read();
        if (editors.Count == 0)
        {
            _inspected = null;
            return Task.FromResult(ToolPreview.Blocked("None of VS Code, Insiders, VSCodium, Cursor, Windsurf or Antigravity is installed."));
        }

        // Everything off → this run undoes; anything else → this run turns the rest off.
        _turnOff = !editors.All(Off);
        _inspected = editors;
        var target = _turnOff ? "off" : "all";
        var items = editors.Select(e => new PreviewItem(e.Product,
            $"{Key} = {e.Level ?? "not set"} → {target} Â· {e.File}")).ToList();
        var summary = _turnOff
            ? $"Will turn telemetry off in {editors.Count} editor{(editors.Count == 1 ? "" : "s")}"
            : "Telemetry is already off. Will set it back to VS Code's default, all";
        var off = editors.Count(Off);
        var state = off == editors.Count
            ? new ToolState("Telemetry off", StateTone.Off)
            : off == 0 ? new ToolState("Telemetry on", StateTone.On) : new ToolState("Partly off", StateTone.Partial);
        return Task.FromResult(new ToolPreview(items, summary) { State = state });
    }

    public async Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
    {
        if (_inspected is not { } editors || !preview.CanRun)
            return ToolResult.Failure("Nothing to change", preview.Blocker ?? "Inspect first.");

        var target = _turnOff ? "off" : "all";
        var lines = new List<string>();
        var changed = 0;
        foreach (var e in editors)
        {
            try
            {
                var text = File.Exists(e.File) ? await File.ReadAllTextAsync(e.File, ct).ConfigureAwait(false) : "";
                var updated = WithLevel(text, target);
                if (updated != text)
                    await File.WriteAllTextAsync(e.File, updated, new UTF8Encoding(false), ct).ConfigureAwait(false);
                // Read back rather than trust the write.
                if (string.Equals(Level(await File.ReadAllTextAsync(e.File, ct).ConfigureAwait(false)), target, StringComparison.OrdinalIgnoreCase))
                {
                    changed++;
                    lines.Add($"{e.Product}: {Key} = {target}.");
                }
                else lines.Add($"{e.Product}: the setting did not change.");
            }
            catch (Exception ex)
            {
                lines.Add($"{e.Product}: could not write {e.File} — {ex.Message}");
            }
        }

        if (changed == 0) return ToolResult.Failure("No editor's setting changed", lines.ToArray());
        lines.Add("Open editors apply it straight away. Run this tool again to switch back.");
        return ToolResult.Success(_turnOff ? "Editor telemetry: off" : "Editor telemetry: back to default", lines.ToArray());
    }
}
