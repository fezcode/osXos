using System.Globalization;

namespace OsXos.Tools.Windows;

/// <summary>
/// Every program Windows lists under Settings → Apps, read from the same uninstall
/// keys, biggest first. Read-only: uninstalling is Settings' job, and each program's
/// own uninstaller knows what to take that osXos does not.
/// </summary>
public sealed class InstalledAppsTool : ITool
{
    public static readonly (RegHive Hive, string Key, string Scope)[] Sources =
    {
        (RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "all users"),
        (RegHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", "all users, 32-bit"),
        (RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", "you only"),
    };

    readonly IRegistryAccess _registry;

    public InstalledAppsTool(IRegistryAccess registry) => _registry = registry;

    public string Id => "windows.installed-apps";
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.System;
    public string Name => "Installed Apps Report";
    public string Summary => "List every installed program with its size, version, publisher and install date — biggest first.";
    public string IconKey => "IconLibrary";
    public string? Warning => null;
    public bool IsDestructive => false;
    public bool IsReadOnly => true;

    public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
    {
        new("Read the uninstall list",
            "The three registry keys Settings → Apps and Programs and Features read: programs installed for everyone (64-bit and 32-bit) and programs installed for your account only."),
        new("Leave out what Settings leaves out",
            "System components, updates and the parts of a suite that hide behind their parent are skipped, exactly as Settings skips them."),
        new("Biggest first",
            "Each program is shown with the size its installer recorded, its version, publisher and install date. A program whose installer recorded no size is listed after the rest."),
        new("Change nothing",
            "This is a report. To remove a program, use Settings → Apps → Installed apps, which runs the program's own uninstaller."),
    };

    public sealed record App(string Name, string? Version, string? Publisher, long? Bytes, string? InstallDate, string Scope);

    public IReadOnlyList<App> Read()
    {
        var apps = new List<App>();
        foreach (var (hive, key, scope) in Sources)
        {
            foreach (var sub in _registry.SubKeyNames(hive, key))
            {
                var k = key + "\\" + sub;
                if (_registry.GetValue(hive, k, "DisplayName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                if (_registry.GetValue(hive, k, "SystemComponent") is 1) continue;
                if (_registry.GetValue(hive, k, "ParentKeyName") is string { Length: > 0 }) continue;
                if (_registry.GetValue(hive, k, "ReleaseType") is string release &&
                    (release.Contains("Update", StringComparison.OrdinalIgnoreCase) || release.Contains("Hotfix", StringComparison.OrdinalIgnoreCase))) continue;

                long? bytes = _registry.GetValue(hive, k, "EstimatedSize") is int kb && kb > 0 ? kb * 1024L : null;
                apps.Add(new App(name.Trim(),
                    _registry.GetValue(hive, k, "DisplayVersion") as string,
                    _registry.GetValue(hive, k, "Publisher") as string,
                    bytes,
                    Date(_registry.GetValue(hive, k, "InstallDate") as string),
                    scope));
            }
        }

        return apps
            .GroupBy(a => (a.Name, a.Version), (_, g) => g.First())
            .OrderByDescending(a => a.Bytes ?? -1)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Installers write InstallDate as yyyyMMdd.</summary>
    static string? Date(string? raw) =>
        raw is not null && DateTime.TryParseExact(raw.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    public Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        var apps = Read();
        if (apps.Count == 0) return Task.FromResult(ToolPreview.Blocked("No installed programs could be read from the uninstall list."));

        var items = apps.Select(a =>
        {
            var parts = new List<string>();
            if (a.Bytes is { } b) parts.Add(FileSweep.FormatBytes(b));
            if (!string.IsNullOrWhiteSpace(a.Publisher)) parts.Add(a.Publisher!.Trim());
            if (a.InstallDate is { } d) parts.Add("installed " + d);
            parts.Add(a.Scope);
            return new PreviewItem(string.IsNullOrWhiteSpace(a.Version) ? a.Name : $"{a.Name} {a.Version!.Trim()}", string.Join(" · ", parts));
        }).ToList();

        var sized = apps.Where(a => a.Bytes is not null).Sum(a => a.Bytes!.Value);
        return Task.FromResult(new ToolPreview(items,
            $"{apps.Count} programs, {FileSweep.FormatBytes(sized)} by their installers' own count. Read-only snapshot — nothing was changed."));
    }

    public Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
        Task.FromResult(preview.CanRun
            ? ToolResult.Success(Name, preview.Items.Select(i => $"{i.Label} — {i.Detail}").ToArray())
            : ToolResult.Failure("Report unavailable", preview.Blocker!));
}

/// <summary>
/// The graphics drivers on this PC: which GPU, which driver version, how old it is,
/// and where the GPU maker publishes new ones. Read-only, and osXos makes no network
/// request to find out whether a newer one exists — the page address is printed for
/// you to open.
/// </summary>
public sealed class GraphicsDriverTool : ITool
{
    public const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    readonly IRegistryAccess _registry;
    readonly Func<DateTime> _today;

    public GraphicsDriverTool(IRegistryAccess registry) : this(registry, () => DateTime.Today) { }

    public GraphicsDriverTool(IRegistryAccess registry, Func<DateTime> today)
    {
        _registry = registry;
        _today = today;
    }

    public string Id => "windows.graphics-driver";
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.Gaming;
    public string Name => "Graphics Driver Report";
    public string Summary => "See each GPU's driver version and age, and the GPU maker's official driver page.";
    public string IconKey => "IconImage";
    public string? Warning => null;
    public bool IsDestructive => false;
    public bool IsReadOnly => true;

    public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
    {
        new("Read the display adapters",
            "Every graphics adapter Windows has a driver for, from the display device class in the registry — the same record Device Manager shows under Display adapters → Driver."),
        new("Show version and age",
            "Each adapter's driver provider, version and date, and how many months old that date is. GPU makers release drivers for new games every few weeks, so a driver more than six months old is flagged."),
        new("Point at the official source",
            "The GPU maker's own driver page is printed beside each adapter: NVIDIA, AMD or Intel. osXos makes no network request, so it does not check what the newest version is — open the page to compare."),
        new("Change nothing",
            "No driver is downloaded, installed or removed. Install drivers from the maker's page or its own app."),
    };

    public sealed record Adapter(string Name, string? Provider, string? Version, DateTime? Date);

    public IReadOnlyList<Adapter> Read()
    {
        var list = new List<Adapter>();
        foreach (var sub in _registry.SubKeyNames(RegHive.LocalMachine, DisplayClass))
        {
            if (sub.Length != 4 || !sub.All(char.IsDigit)) continue;
            var k = DisplayClass + "\\" + sub;
            if (_registry.GetValue(RegHive.LocalMachine, k, "DriverDesc") is not string name || string.IsNullOrWhiteSpace(name)) continue;
            list.Add(new Adapter(name.Trim(),
                _registry.GetValue(RegHive.LocalMachine, k, "ProviderName") as string,
                _registry.GetValue(RegHive.LocalMachine, k, "DriverVersion") as string,
                ParseDate(_registry.GetValue(RegHive.LocalMachine, k, "DriverDate") as string)));
        }
        return list.GroupBy(a => (a.Name, a.Version), (_, g) => g.First()).ToList();
    }

    /// <summary>Windows records DriverDate as M-d-yyyy.</summary>
    public static DateTime? ParseDate(string? raw) =>
        raw is not null && DateTime.TryParseExact(raw.Trim(), new[] { "M-d-yyyy", "MM-dd-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;

    /// <summary>The GPU maker's official driver page, or null for a maker osXos does not know.</summary>
    public static string? DriverPage(Adapter a)
    {
        var text = $"{a.Name} {a.Provider}";
        if (text.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "https://www.nvidia.com/Download/index.aspx";
        if (text.Contains("AMD", StringComparison.OrdinalIgnoreCase) || text.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase)) return "https://www.amd.com/en/support/download/drivers.html";
        if (text.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "https://www.intel.com/content/www/us/en/support/detect.html";
        return null;
    }

    public Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        var adapters = Read();
        if (adapters.Count == 0) return Task.FromResult(ToolPreview.Blocked("No graphics adapter with a driver was found."));

        var items = new List<PreviewItem>();
        var stale = 0;
        foreach (var a in adapters)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(a.Provider)) parts.Add(a.Provider!.Trim());
            if (!string.IsNullOrWhiteSpace(a.Version)) parts.Add("version " + a.Version!.Trim());
            if (a.Date is { } d)
            {
                var months = (int)((_today() - d).TotalDays / 30.44);
                parts.Add($"dated {d:yyyy-MM-dd} ({(months <= 0 ? "this month" : months == 1 ? "1 month old" : $"{months} months old")})");
                if (months > 6) { parts.Add("older than six months"); stale++; }
            }
            items.Add(new PreviewItem(a.Name, string.Join(" · ", parts)));
            if (DriverPage(a) is { } page) items.Add(new PreviewItem("    Official drivers", page));
        }

        return Task.FromResult(new ToolPreview(items, stale > 0
            ? $"{stale} of {adapters.Count} graphics driver{(adapters.Count == 1 ? " is" : "s are")} more than six months old. Read-only — nothing was changed."
            : "Read-only snapshot — nothing was changed."));
    }

    public Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
        Task.FromResult(preview.CanRun
            ? ToolResult.Success(Name, preview.Items.Select(i => $"{i.Label.Trim()} — {i.Detail}").ToArray())
            : ToolResult.Failure("Report unavailable", preview.Blocker!));
}
