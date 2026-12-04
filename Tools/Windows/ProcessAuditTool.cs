using System.Text;

namespace OsXos.Tools.Windows;

/// <summary>
/// Process-creation logging: every process Windows starts is written to the Security
/// event log as event 4688, with its full command line. Off by default; useful for
/// finding out what flashed a console window, what a build spawned, or what an
/// installer ran.
///
/// Two settings make it work, and both are machine-wide, so this is one elevated
/// script: the "Process Creation" audit subcategory (set with auditpol, by GUID so
/// it works on any Windows language) and the documented policy value that adds the
/// command line. Turning it on also grows the Security log to 100 MB when it is
/// smaller, so a busy day does not roll the events out; turning it off leaves the
/// size alone, because a larger log is harmless.
///
/// The audit policy itself cannot be read without administrator rights, so the state
/// comes from the command-line value — the half of the change any account can read.
/// </summary>
public sealed class ProcessAuditTool : ITool, IHasState
{
    public const string AuditKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\Audit";
    public const string CmdLineValue = "ProcessCreationIncludeCmdLine_Enabled";

    /// <summary>The "Process Creation" subcategory; its name is localized, its GUID is not.</summary>
    public const string Subcategory = "{0CCE922B-69AE-11D9-BED3-505054503030}";

    public const long LogSize = 100L * 1024 * 1024;

    readonly IRegistryAccess _registry;
    readonly IElevationService _elevation;
    readonly Func<string> _tempFile;
    bool? _inspectedOn;

    public ProcessAuditTool(IRegistryAccess registry, IElevationService elevation)
        : this(registry, elevation, () => Path.Combine(Path.GetTempPath(), $"osxos-process-audit-{Guid.NewGuid():N}.ps1")) { }

    public ProcessAuditTool(IRegistryAccess registry, IElevationService elevation, Func<string> tempFile)
    {
        _registry = registry;
        _elevation = elevation;
        _tempFile = tempFile;
    }

    public string Id => "windows.process-audit";
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.System;
    public string Name => CardNames.Switches[Id].Name;
    public string Summary => "Record every process Windows starts, with its full command line, in the Security event log (event 4688).";
    public string IconKey => "IconEye";
    public bool IsDestructive => false;

    /// <summary>The audit policy and the policy value are both machine-wide.</summary>
    public bool RequiresElevation => true;

    public string? Warning => null;

    public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
    {
        new("What it records",
            "Every process start — the program, its full command line, the process that launched it and the account it ran as — as event 4688 in the Security log. Windows keeps this off by default. It answers \"what just flashed on my screen?\" and \"what did that installer run?\"."),
        new("Turn on the audit and the command line",
            @"auditpol enables the Process Creation audit subcategory, and ProcessCreationIncludeCmdLine_Enabled = 1 under HKEY_LOCAL_MACHINE\" + AuditKey + " adds the command line to each event — the Group Policy setting Microsoft documents for it. Both take effect at once, no restart."),
        new("Room in the log",
            "The Security log is grown to 100 MB if it is smaller, so a day of builds does not push events out. Command lines can contain whatever was typed into them, so treat the log as you would your shell history."),
        new("Administrator rights, and undo by flipping again",
            "Windows asks for administrator rights once, for one PowerShell script osXos shows on Review. Flipping it off disables the audit and removes the value; events already recorded stay until the log rolls over. Read them in Event Viewer → Windows Logs → Security, filtered to 4688."),
    };

    // ---- state ----

    /// <summary>True when the command-line value is set; the readable half of the change.</summary>
    bool IsOn => _registry.GetValue(RegHive.LocalMachine, AuditKey, CmdLineValue) is int i && i == 1;

    public Task<ToolState> ReadStateAsync(CancellationToken ct) => Task.FromResult(IsOn
        ? new ToolState("Logging", StateTone.On, "Process starts are recorded as event 4688, with command lines.")
        : new ToolState("Off", StateTone.Off, "Windows' default: process starts are not recorded."));

    public string? Effect(ToolState? state) => state?.Tone == StateTone.On
        ? CardTags.Line(false, "process starts are no longer recorded.")
        : CardTags.Line(true, "every process start is recorded in the Security log, with its command line.");

    public async Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        var state = await ReadStateAsync(ct).ConfigureAwait(false);
        var on = IsOn;
        _inspectedOn = on;

        var items = on
            ? new List<PreviewItem>
            {
                new("Process Creation audit", $"auditpol /set /subcategory:\"{Subcategory}\" /success:disable /failure:disable"),
                new("Command lines in events", $"{CmdLineValue} = 1 → removed (Windows default)"),
                new("Security log size", "left as it is; recorded events stay until it rolls over"),
            }
            : new List<PreviewItem>
            {
                new("Process Creation audit", $"auditpol /set /subcategory:\"{Subcategory}\" /success:enable"),
                new("Command lines in events", $"{CmdLineValue} = not set → 1"),
                new("Security log size", "grown to 100 MB if it is smaller"),
            };

        var summary = on
            ? "Currently logging. Will turn process-creation logging off · needs administrator rights"
            : "Currently off. Will record every process start as event 4688 · needs administrator rights";
        return new ToolPreview(items, summary) { NeedsElevation = true, State = state };
    }

    // ---- run ----

    /// <summary>The elevated script for one direction. Public for the tests.</summary>
    public static string Script(bool turnOn)
    {
        var sb = new StringBuilder("$ErrorActionPreference = 'Stop'\n");
        sb.Append($"$key = 'HKLM:\\{AuditKey}'\n");
        if (turnOn)
        {
            sb.Append($"auditpol /set /subcategory:\"{Subcategory}\" /success:enable | Out-Null\n");
            sb.Append("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }\n");
            sb.Append("New-Item $key -Force | Out-Null\n");
            sb.Append($"Set-ItemProperty $key -Name {CmdLineValue} -Value 1 -Type DWord\n");
            sb.Append("$size = [int64]((wevtutil gl Security | Select-String 'maxSize:\\s*(\\d+)').Matches[0].Groups[1].Value)\n");
            sb.Append($"if ($size -lt {LogSize}) {{ wevtutil sl Security /ms:{LogSize} }}\n");
        }
        else
        {
            sb.Append($"auditpol /set /subcategory:\"{Subcategory}\" /success:disable /failure:disable | Out-Null\n");
            sb.Append("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }\n");
            sb.Append($"if (Test-Path $key) {{ Remove-ItemProperty $key -Name {CmdLineValue} -ErrorAction SilentlyContinue }}\n");
        }
        return sb.ToString();
    }

    public async Task<ToolResult> RunAsync(
        ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
    {
        if (_inspectedOn is not { } wasOn)
            return ToolResult.Failure("Nothing to run", "Inspect first.");
        if (!_elevation.CanElevate)
            return ToolResult.Failure("Administrator rights are not available", "The audit policy is machine-wide and needs them.");

        // Run acts on the direction Review showed, never a fresh read.
        var turnOn = !wasOn;
        var file = _tempFile();
        ProcessOutcome outcome;
        try
        {
            await File.WriteAllTextAsync(file, Script(turnOn), new UTF8Encoding(true), ct).ConfigureAwait(false);
            progress?.Report(new ToolProgress(0, 0, "Waiting for administrator approval..."));
            outcome = await _elevation.RunElevatedAsync(WinUtilScriptTool.PowerShellFile(file), ct).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(file); } catch { /* a leftover script in temp is harmless */ }
        }

        if (outcome.ExitCode == 1223)
            return ToolResult.Failure("Cancelled", "Administrator rights were declined, so nothing was changed.");

        // Read back rather than trust the exit code: the elevated route reports nothing else.
        if (IsOn != turnOn)
            return ToolResult.Failure("The setting did not change",
                $"The script exited with code {outcome.ExitCode}.",
                $"{CmdLineValue} is {(IsOn ? "still set" : "still not set")}.");

        return turnOn
            ? ToolResult.Success("Process-creation logging: on",
                "Every process start is now recorded as event 4688 in the Security log, with its command line.",
                "Read them in Event Viewer → Windows Logs → Security, filtered to event ID 4688.",
                "Flip it again to switch back.")
            : ToolResult.Success("Process-creation logging: off",
                "New process starts are no longer recorded. Events already in the Security log stay until it rolls over.",
                "Flip it again to switch back.");
    }
}
