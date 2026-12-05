using System.Text;
using System.Text.RegularExpressions;

namespace OsXos.Tools.Windows;

/// <summary>
/// Codex's usage analytics off, with the setting Codex documents for it:
/// <c>[analytics] enabled = false</c> in <c>~/.codex/config.toml</c> (or under
/// <c>CODEX_HOME</c> when that is set). Codex reads no environment variable for it,
/// so this is a file edit rather than part of
/// <see cref="OsXosTweaks.DeveloperTelemetry"/>.
///
/// config.toml is never re-serialised: only the one <c>enabled</c> line inside the
/// <c>[analytics]</c> table is written, rewritten or removed, and every other byte
/// stays as Codex and the user left it. Undo removes the line, which hands the choice
/// back to Codex's own default.
/// </summary>
public sealed class CodexAnalyticsTool : ITool, IHasState
{
    readonly Func<string?> _configFile;

    public CodexAnalyticsTool() : this(DefaultConfigFile) { }

    public CodexAnalyticsTool(Func<string?> configFile) => _configFile = configFile;

    /// <summary>config.toml when Codex's folder exists; null when Codex has never run here.</summary>
    static string? DefaultConfigFile()
    {
        var home = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } h
            ? h
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        return Directory.Exists(home) ? Path.Combine(home, "config.toml") : null;
    }

    public string Id => "windows.codex-analytics";
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.AI;
    public string Name => CardNames.Switches[Id].Name;
    public string Summary => "Stop Codex sending usage analytics, with the [analytics] setting in its config.toml.";
    public string IconKey => "IconAI";
    public bool IsDestructive => false;
    public string? Warning => null;

    public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
    {
        new("What it changes",
            "Codex — the CLI, the desktop app and the IDE extension — sends usage analytics unless its config says otherwise. The documented switch is enabled = false in the [analytics] table of ~/.codex/config.toml."),
        new("One line, nothing else",
            "osXos writes only that line, adding the [analytics] table at the end if there is none. Your models, projects, plugins and MCP servers in the same file are not touched."),
        new("Codex picks it up",
            "New Codex sessions read it at start; a session already running keeps its old setting until it is restarted."),
        new("Run it again to undo",
            "The line is removed, and Codex goes back to its own default. No administrator rights."),
    };

    // ---- the one-line edit (public for the tests) ----

    static readonly Regex Header = new(@"^\s*\[(?<name>[^\]\[]+)\]\s*(#.*)?$", RegexOptions.Compiled);
    static readonly Regex EnabledLine = new(@"^\s*enabled\s*=\s*(?<v>true|false)\s*(#.*)?$", RegexOptions.Compiled);

    /// <summary>The [analytics] table's start and end line indexes (end exclusive), or null.</summary>
    static (int Start, int End)? Table(IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (Header.Match(lines[i]) is not { Success: true } m || m.Groups["name"].Value.Trim() != "analytics") continue;
            var end = i + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
            return (i, end);
        }
        return null;
    }

    /// <summary>What [analytics] enabled says: true, false, or null when it is not set.</summary>
    public static bool? Enabled(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (Table(lines) is not { } t) return null;
        for (var i = t.Start + 1; i < t.End; i++)
            if (EnabledLine.Match(lines[i]) is { Success: true } m) return m.Groups["v"].Value == "true";
        return null;
    }

    /// <summary>config.toml with [analytics] enabled set to false, or the line removed for null.</summary>
    public static string WithEnabled(string text, bool? enabled)
    {
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var line = enabled is { } e ? $"enabled = {(e ? "true" : "false")}" : null;

        if (Table(lines) is { } t)
        {
            var existing = Enumerable.Range(t.Start + 1, t.End - t.Start - 1).FirstOrDefault(i => EnabledLine.IsMatch(lines[i]), -1);
            if (existing >= 0)
            {
                if (line is null) lines.RemoveAt(existing);
                else lines[existing] = line;
            }
            else if (line is not null) lines.Insert(t.Start + 1, line);
            return string.Join(newline, lines);
        }

        if (line is null) return text;
        var body = text.TrimEnd('\r', '\n');
        return (body.Length == 0 ? "" : body + newline + newline) + "[analytics]" + newline + line + newline;
    }

    // ---- state ----

    string? Text(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file) : ""; } catch { return null; }
    }

    public Task<ToolState> ReadStateAsync(CancellationToken ct)
    {
        if (_configFile() is not { } file)
            return Task.FromResult(new ToolState("Not on this PC", StateTone.Unavailable, "Codex has never run for this account (no .codex folder)."));
        if (Text(file) is not { } text)
            return Task.FromResult(new ToolState("Unknown", StateTone.Unavailable, $"{file} could not be read."));
        return Task.FromResult(Enabled(text) == false
            ? new ToolState("Analytics off", StateTone.Off, "[analytics] enabled = false is set.")
            : new ToolState("Analytics on", StateTone.On, "Codex follows its own default, which sends usage analytics."));
    }

    public string? Effect(ToolState? state) => state?.Tone == StateTone.Off
        ? CardTags.Line(true, "Codex goes back to its own analytics default.")
        : CardTags.Line(false, "Codex sends no usage analytics.");

    string? _inspectedFile;
    bool _turnOff;

    public async Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        _inspectedFile = null;
        if (_configFile() is not { } file)
            return ToolPreview.Blocked("Codex has never run for this account, so there is no config.toml to change.");
        if (Text(file) is not { } text)
            return ToolPreview.Blocked($"{file} could not be read.");

        var state = await ReadStateAsync(ct).ConfigureAwait(false);
        _turnOff = Enabled(text) != false;
        _inspectedFile = file;
        var now = Enabled(text) switch { true => "true", false => "false", null => "not set" };
        var items = new List<PreviewItem>
        {
            new("[analytics] enabled", $"{now} → {(_turnOff ? "false" : "removed (Codex's default)")}"),
            new("File", file),
        };
        return new ToolPreview(items, _turnOff ? "Will turn Codex analytics off" : "Analytics are off. Will hand the choice back to Codex's default")
        {
            State = state,
        };
    }

    public async Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
    {
        if (_inspectedFile is not { } file || !preview.CanRun)
            return ToolResult.Failure("Nothing to change", preview.Blocker ?? "Inspect first.");
        try
        {
            var text = File.Exists(file) ? await File.ReadAllTextAsync(file, ct).ConfigureAwait(false) : "";
            var target = _turnOff ? false : (bool?)null;
            await File.WriteAllTextAsync(file, WithEnabled(text, target), new UTF8Encoding(false), ct).ConfigureAwait(false);
            // Read back rather than trust the write.
            var after = Enabled(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
            if (after != target)
                return ToolResult.Failure("The setting did not change", $"[analytics] enabled reads {after?.ToString().ToLowerInvariant() ?? "not set"}.");
        }
        catch (Exception ex)
        {
            return ToolResult.Failure("Could not write config.toml", ex.Message);
        }
        return _turnOff
            ? ToolResult.Success("Codex analytics: off", "[analytics] enabled = false is set.", "New Codex sessions read it at start. Run this again to switch back.")
            : ToolResult.Success("Codex analytics: back to default", "The line was removed; Codex follows its own default again.", "Run this again to turn analytics off.");
    }
}
