using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OsXos.Tools.Windows;

/// <summary>One process as Game Boost sees it.</summary>
public sealed record RunningProcess(int Id, string Name, string? Path, ProcessPriorityClass? Priority);

/// <summary>The process list and the one thing Game Boost ever changes about a process: its priority class.</summary>
public interface IProcessTable
{
    IReadOnlyList<RunningProcess> Snapshot();
    bool TrySetPriority(int id, ProcessPriorityClass priority);
}

/// <summary>
/// Where games are installed: each launcher's own library folders, read from the
/// places the launchers write them. A process counts as a game when its program
/// file is inside one of these — no list of game names to go stale, and nothing
/// outside a game library is ever treated as one.
/// </summary>
public sealed record GameLibrary(string Launcher, string Path);

public static class GameLibraries
{
    /// <summary>
    /// Steam's library folders, from <c>steamapps\libraryfolders.vdf</c>: every
    /// <c>"path"</c> entry. Valve's KeyValues format escapes backslashes.
    /// </summary>
    public static IReadOnlyList<string> ParseSteamLibraries(string vdf) =>
        Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>An Epic Games Launcher manifest's install folder, or null.</summary>
    public static string? ParseEpicManifest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("InstallLocation", out var p) && p.ValueKind == JsonValueKind.String
                ? p.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every game library on this PC that exists. Steam, Epic, GOG, Ubisoft Connect, EA
    /// and the Xbox app; reads files and registry values, writes nothing.
    /// </summary>
    public static IReadOnlyList<GameLibrary> Find(IRegistryAccess registry, Func<string, bool>? dirExists = null,
        Func<string, string?>? readFile = null, Func<string, IEnumerable<string>>? listFiles = null,
        IEnumerable<string>? driveRoots = null)
    {
        dirExists ??= Directory.Exists;
        readFile ??= p => { try { return File.Exists(p) ? File.ReadAllText(p) : null; } catch { return null; } };
        listFiles ??= d => { try { return Directory.Exists(d) ? Directory.EnumerateFiles(d, "*.item") : Array.Empty<string>(); } catch { return Array.Empty<string>(); } };
        driveRoots ??= DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName);

        var found = new List<GameLibrary>();

        // Steam: its install folder from the user's registry, then every library it lists.
        if (registry.GetValue(RegHive.CurrentUser, @"Software\Valve\Steam", "SteamPath") is string steam && steam.Length > 0)
        {
            steam = steam.Replace('/', '\\');
            var libraries = readFile(System.IO.Path.Combine(steam, "steamapps", "libraryfolders.vdf")) is { } vdf
                ? ParseSteamLibraries(vdf)
                : new[] { steam };
            found.AddRange(libraries.Select(l => new GameLibrary("Steam", System.IO.Path.Combine(l, "steamapps", "common"))));
        }

        // Epic: one manifest per installed game.
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        foreach (var manifest in listFiles(System.IO.Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests")))
            if (readFile(manifest) is { } json && ParseEpicManifest(json) is { Length: > 0 } install)
                found.Add(new GameLibrary("Epic Games", install.Replace('/', '\\')));

        // GOG Galaxy and Ubisoft Connect record each game's folder under their own keys.
        foreach (var (launcher, key, value) in new[]
        {
            ("GOG", @"SOFTWARE\WOW6432Node\GOG.com\Games", "path"),
            ("Ubisoft Connect", @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs", "InstallDir"),
        })
        {
            foreach (var id in registry.SubKeyNames(RegHive.LocalMachine, key))
                if (registry.GetValue(RegHive.LocalMachine, key + "\\" + id, value) is string dir && dir.Length > 0)
                    found.Add(new GameLibrary(launcher, dir.Replace('/', '\\')));
        }

        // The EA app records each game's folder in the game's own uninstall entry. The
        // EA app itself is published by Electronic Arts too, and is not a game.
        foreach (var key in InstalledAppsTool.Sources.Where(s => s.Hive == RegHive.LocalMachine).Select(s => s.Key))
        {
            foreach (var id in registry.SubKeyNames(RegHive.LocalMachine, key))
            {
                var k = key + "\\" + id;
                if (registry.GetValue(RegHive.LocalMachine, k, "Publisher") is string publisher &&
                    publisher.Contains("Electronic Arts", StringComparison.OrdinalIgnoreCase) &&
                    registry.GetValue(RegHive.LocalMachine, k, "DisplayName") is string name &&
                    !name.StartsWith("EA app", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("EA Desktop", StringComparison.OrdinalIgnoreCase) &&
                    registry.GetValue(RegHive.LocalMachine, k, "InstallLocation") is string { Length: > 0 } dir)
                    found.Add(new GameLibrary("EA", dir.Replace('/', '\\')));
            }
        }

        // The Xbox app installs to an XboxGames folder at the root of whichever drive you pick.
        foreach (var root in driveRoots)
            found.Add(new GameLibrary("Xbox", System.IO.Path.Combine(root, "XboxGames")));

        return found
            .Where(l => dirExists(l.Path))
            .GroupBy(l => l.Path.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }
}

/// <summary>
/// What Game Boost does, as pure decisions over process snapshots, so every rule can
/// be tested without a running game. The rules:
/// <list type="bullet">
/// <item>A game is a process whose program file is inside a game library, and is not a
/// launcher, installer, crash reporter or anti-cheat helper that happens to live there.</item>
/// <item>While a game runs it goes from Normal to Above Normal, and the background apps
/// on <see cref="Background"/> go from Normal or Above Normal to Below Normal.</item>
/// <item>A process the user already set to anything else is left alone, and on the way
/// back only a process still at the priority Game Boost gave it is restored.</item>
/// <item>When the last game exits, everything goes back.</item>
/// </list>
/// </summary>
public sealed class GameBoostEngine
{
    /// <summary>
    /// Apps lowered while you play: browsers, cloud sync, Slack and the launchers' own
    /// web helpers. Voice and call apps — Discord, Teams, Zoom — are deliberately not
    /// here: a lowered voice app is how you start dropping out of a call mid-game.
    /// </summary>
    public static readonly IReadOnlyList<string> Background = new[]
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi",
        "OneDrive", "GoogleDriveFS", "Dropbox", "iCloudDrive", "iCloudServices",
        "slack",
        "steamwebhelper", "EpicGamesLauncher", "EpicWebHelper", "EADesktop", "Battle.net", "GalaxyClient", "upc",
    };

    /// <summary>Name fragments of helpers that live in game folders but are not the game.</summary>
    static readonly string[] NotGames =
    {
        "launcher", "crash", "report", "unins", "setup", "redist", "vcredist", "dxsetup", "easyanticheat",
        "battleye", "beservice", "updater", "cefprocess", "webhelper", "overlay",
    };

    readonly IReadOnlyList<string> _libraries;
    readonly HashSet<string> _background;
    readonly Dictionary<int, (string Name, ProcessPriorityClass Original, ProcessPriorityClass Set)> _changed = new();

    public GameBoostEngine(IEnumerable<string> libraries)
    {
        _libraries = libraries.Select(l => l.TrimEnd('\\') + "\\").ToList();
        _background = new HashSet<string>(Background, StringComparer.OrdinalIgnoreCase);
    }

    public bool Boosting => _changed.Count > 0;

    /// <summary>The processes currently changed, with the priority each goes back to.</summary>
    public IReadOnlyDictionary<int, (string Name, ProcessPriorityClass Original, ProcessPriorityClass Set)> Changed => _changed;

    public bool IsGame(RunningProcess p) =>
        p.Path is { } path
        && _libraries.Any(l => path.StartsWith(l, StringComparison.OrdinalIgnoreCase))
        && !NotGames.Any(n => p.Name.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>One look at the process list: boost what needs boosting, restore what needs restoring.</summary>
    public void Tick(IProcessTable table)
    {
        var processes = table.Snapshot();
        var alive = processes.ToDictionary(p => p.Id);

        // Forget processes that have exited, or whose id now belongs to something else.
        foreach (var id in _changed.Keys.ToList())
            if (!alive.TryGetValue(id, out var p) || !p.Name.Equals(_changed[id].Name, StringComparison.OrdinalIgnoreCase))
                _changed.Remove(id);

        var games = processes.Where(IsGame).ToList();
        if (games.Count == 0)
        {
            Restore(table, processes);
            return;
        }

        foreach (var game in games)
            Change(table, game, ProcessPriorityClass.AboveNormal, from: ProcessPriorityClass.Normal);

        foreach (var p in processes.Where(p => _background.Contains(p.Name)))
        {
            Change(table, p, ProcessPriorityClass.BelowNormal, from: ProcessPriorityClass.Normal);
            Change(table, p, ProcessPriorityClass.BelowNormal, from: ProcessPriorityClass.AboveNormal);
        }
    }

    void Change(IProcessTable table, RunningProcess p, ProcessPriorityClass to, ProcessPriorityClass from)
    {
        if (_changed.ContainsKey(p.Id) || p.Priority != from) return;
        if (table.TrySetPriority(p.Id, to)) _changed[p.Id] = (p.Name, from, to);
    }

    /// <summary>Puts back every process still at the priority Game Boost gave it.</summary>
    public void Restore(IProcessTable table, IReadOnlyList<RunningProcess>? processes = null)
    {
        if (_changed.Count == 0) return;
        processes ??= table.Snapshot();
        foreach (var p in processes)
            if (_changed.TryGetValue(p.Id, out var c) && p.Priority == c.Set)
                table.TrySetPriority(p.Id, c.Original);
        _changed.Clear();
    }
}

/// <summary>
/// The body of <c>osXos --game-boost</c>: a loop with no window that looks at the
/// process list every few seconds and applies <see cref="GameBoostEngine"/>.
/// Game libraries are looked up again every few minutes, so a game installed while
/// it runs is picked up without a restart.
/// </summary>
public static class GameBoostKeeper
{
    public const string Argument = "--game-boost";

    static readonly TimeSpan Step = TimeSpan.FromSeconds(3);
    static readonly TimeSpan Rescan = TimeSpan.FromMinutes(5);

    /// <param name="libraries">Looks up the game library folders.</param>
    /// <param name="waitForStop">Waits up to the given time; true once told to stop.</param>
    public static void Run(IProcessTable table, Func<IEnumerable<string>> libraries, Func<TimeSpan, bool> waitForStop)
    {
        var engine = new GameBoostEngine(libraries());
        var scanned = DateTime.UtcNow;
        try
        {
            while (true)
            {
                if (!engine.Boosting && DateTime.UtcNow - scanned > Rescan)
                {
                    engine = new GameBoostEngine(libraries());
                    scanned = DateTime.UtcNow;
                }

                try { engine.Tick(table); } catch { /* a process list that changed mid-read; next tick */ }
                if (waitForStop(Step)) return;
            }
        }
        finally
        {
            engine.Restore(table);
        }
    }
}

/// <summary>Whether Game Boost's keeper is running, starting it, and telling it to stop.</summary>
public interface IGameBoostProcess
{
    bool IsRunning { get; }
    void Start(string exe);
    void Stop();
}

[SupportedOSPlatform("windows")]
public sealed class WindowsGameBoostProcess : IGameBoostProcess
{
    const string MutexName = @"Local\osXos.GameBoost.Keeper";
    const string StopName = @"Local\osXos.GameBoost.Stop";

    public bool IsRunning
    {
        get
        {
            if (!Mutex.TryOpenExisting(MutexName, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
    }

    public void Start(string exe)
    {
        if (IsRunning) return;
        Process.Start(new ProcessStartInfo(exe, GameBoostKeeper.Argument)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })?.Dispose();
    }

    public void Stop()
    {
        if (EventWaitHandle.TryOpenExisting(StopName, out var stop))
        {
            using (stop) stop.Set();
        }
    }

    /// <summary>Exits at once if a keeper already runs for this user.</summary>
    public static void RunHere()
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var created);
        if (!created) return;

        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName);
        GameBoostKeeper.Run(new WindowsProcessTable(),
            () => GameLibraries.Find(new WindowsRegistryAccess()).Select(l => l.Path),
            wait => stop.WaitOne(wait));
    }
}

/// <summary>
/// The real process list, limited to this sign-in session. Program paths come from
/// QueryFullProcessImageName with limited-query rights, which works for most
/// processes without administrator rights; a process that refuses is skipped.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessTable : IProcessTable
{
    readonly int _session = Process.GetCurrentProcess().SessionId;

    public IReadOnlyList<RunningProcess> Snapshot()
    {
        var list = new List<RunningProcess>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.SessionId != _session) continue;
                    ProcessPriorityClass? priority = null;
                    try { priority = p.PriorityClass; } catch { /* protected or elevated */ }
                    list.Add(new RunningProcess(p.Id, p.ProcessName, ImagePath(p.Id), priority));
                }
                catch
                {
                    // Exited while we looked.
                }
            }
        }
        return list;
    }

    public bool TrySetPriority(int id, ProcessPriorityClass priority)
    {
        try
        {
            using var p = Process.GetProcessById(id);
            p.PriorityClass = priority;
            return true;
        }
        catch
        {
            // Elevated games and protected processes refuse; that is fine.
            return false;
        }
    }

    const uint QueryLimitedInformation = 0x1000;

    static string? ImagePath(int id)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, id);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int id);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, uint flags, char[] name, ref int size);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);
}

/// <summary>
/// Game Boost as a tool: turning the keeper on (now and at every sign-in) and off.
/// Shaped exactly like Hide the Taskbar — a sign-in entry the Startup Apps Report
/// shows, a keeper with no window, and running the tool again undoes both.
/// </summary>
public sealed class GameBoostTool : ITool, IHasState
{
    public const string RunKey = HideTaskbarTool.RunKey;
    public const string RunValue = "osXos Game Boost";

    readonly IUserRegistry _userRegistry;
    readonly IGameBoostProcess _keeper;
    readonly Func<IReadOnlyList<GameLibrary>> _libraries;
    readonly Func<string?> _exePath;

    public GameBoostTool(IRegistryAccess registry, IUserRegistry userRegistry, IGameBoostProcess keeper)
        : this(userRegistry, keeper, () => GameLibraries.Find(registry), () => Environment.ProcessPath) { }

    public GameBoostTool(IUserRegistry userRegistry, IGameBoostProcess keeper,
        Func<IReadOnlyList<GameLibrary>> libraries, Func<string?> exePath)
    {
        _userRegistry = userRegistry;
        _keeper = keeper;
        _libraries = libraries;
        _exePath = exePath;
    }

    public string Id => "windows.game-boost";
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.Gaming;
    public string Name => CardNames.Switches[Id].Name;

    public string? Effect(ToolState? state) => state?.Tone == StateTone.On
        ? CardTags.Line(false, "The keeper stops and every priority it changed goes back.")
        : CardTags.Line(true, "Games are raised and background apps lowered while they run, from every sign-in.");
    public string Summary => "Spot games from your Steam, Epic, GOG, Ubisoft, EA and Xbox libraries as they start, raise their priority and lower background apps until they exit.";
    public string IconKey => "IconPlay";
    public bool IsDestructive => false;

    public string? Warning =>
        "Game Boost runs in the background, from sign-in, until you run this tool again. It only ever changes process priority — it does not inject into games, touch game files, or change anything an anti-cheat looks at.";

    public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
    {
        new("Know what a game is",
            "Your game libraries are read from where each launcher records them: Steam's libraryfolders.vdf, Epic's install manifests, GOG's and Ubisoft Connect's registry keys, the EA games' own uninstall entries, and the XboxGames folder on each drive. A program counts as a game when it is inside one — launchers, installers, crash reporters and anti-cheat helpers that live there are not counted."),
        new("While a game runs",
            "The game goes from Normal to Above Normal priority, and background apps — browsers, OneDrive, Google Drive, Dropbox, iCloud, Slack, and the launchers' own web helpers — go to Below Normal. Discord, Teams and Zoom are left alone, so voice chat is never starved."),
        new("Never fight you",
            "A process you set to some other priority yourself is left as it is, and when the game exits only processes still at the priority Game Boost gave them are put back. A game running as administrator cannot be changed without rights, and is simply skipped."),
        new("Keep running, and undo by running again",
            "A small osXos process with no window does this, checking every few seconds. It starts now and at every sign-in from an entry named \"osXos Game Boost\", which the Startup Apps Report and Task Manager both show. Running the tool again stops it, restores every priority it changed and removes the entry. No administrator rights."),
    };

    bool SignInEntryPresent => _userRegistry.GetString(RunKey, RunValue) is not null;

    public Task<ToolState> ReadStateAsync(CancellationToken ct) => Task.FromResult(
        SignInEntryPresent
            ? _keeper.IsRunning
                ? new ToolState("On", StateTone.On, "Game Boost is watching for games.")
                : new ToolState("Not running", StateTone.Partial, "Set to start at sign-in, but not running now.")
            : new ToolState("Off", StateTone.Off));

    public static string SignInCommand(string exe) => $"\"{exe}\" {GameBoostKeeper.Argument}";

    public Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        if (SignInEntryPresent)
        {
            return Task.FromResult(new ToolPreview(new[]
            {
                new PreviewItem("Keeper", _keeper.IsRunning ? "running → stopped, every priority it changed put back" : "not running"),
                new PreviewItem("Sign-in entry", $"\"{RunValue}\" → removed"),
            }, "Will turn Game Boost off."));
        }

        var exe = _exePath();
        if (string.IsNullOrEmpty(exe))
            return Task.FromResult(ToolPreview.Blocked("osXos could not work out where its own program file is, so it cannot start Game Boost."));

        var libraries = _libraries();
        if (libraries.Count == 0)
            return Task.FromResult(ToolPreview.Blocked(
                "No game library was found — no Steam, Epic, GOG, Ubisoft Connect, EA or Xbox games folder on this PC — so Game Boost would never see a game."));

        var items = libraries.Select(l => new PreviewItem($"{l.Launcher} library", l.Path)).ToList();
        items.Add(new PreviewItem("Lowered while you play", string.Join(", ", GameBoostEngine.Background)));
        items.Add(new PreviewItem("Keeper", "starts now, and at every sign-in"));
        items.Add(new PreviewItem("Sign-in entry", $"\"{RunValue}\" → {SignInCommand(exe)}"));

        return Task.FromResult(new ToolPreview(items,
            $"Will watch {libraries.Count} game librar{(libraries.Count == 1 ? "y" : "ies")} and boost games while they run."));
    }

    public Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
    {
        try
        {
            if (SignInEntryPresent)
            {
                _keeper.Stop();
                _userRegistry.DeleteValue(RunKey, RunValue);
                return Task.FromResult(ToolResult.Success("Game Boost is off",
                    "The keeper was told to stop and put back every priority it changed.",
                    "The sign-in entry was removed."));
            }

            var exe = _exePath();
            if (string.IsNullOrEmpty(exe))
                return Task.FromResult(ToolResult.Failure("Could not find osXos's own program file", "Nothing was changed."));

            _userRegistry.SetString(RunKey, RunValue, SignInCommand(exe));
            _keeper.Start(exe);
            return Task.FromResult(ToolResult.Success("Game Boost is on",
                "The keeper is running and starts again at every sign-in.",
                "Start a game from any of the libraries on Review: it is raised to Above Normal and background apps lowered until it exits.",
                "Run this tool again to turn Game Boost off."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolResult.Failure("Could not change Game Boost", ex.Message));
        }
    }
}
