namespace OsXos.Tools.Windows;

/// <summary>
/// osXos's own gaming and latency tweaks: the settings gaming optimisers change,
/// written as plain registry values with Windows' documented defaults as the
/// originals, so running one again puts Windows back the way it shipped.
///
/// Deliberately absent, each for a reason that survives being written down:
/// <list type="bullet">
/// <item>Spectre / Meltdown mitigations and VBS / HVCI: switching them off trades a
/// real security boundary for a few percent, which is not a tweak osXos will offer.</item>
/// <item>Win32PrioritySeparation = 0x26: on client Windows it encodes the same short,
/// variable, 3:1 quanta the default value 2 already gives, so it changes nothing.</item>
/// <item>Fullscreen optimisations: Windows keeps several GameConfigStore values whose
/// shipped defaults differ between builds, so there is no honest original to restore.</item>
/// <item>NVIDIA and AMD driver profile values: undocumented, per driver version, and
/// rewritten by the vendors' own control panels.</item>
/// </list>
/// </summary>
public static class GamingTweaks
{
    const string GameConfigStore = @"System\GameConfigStore";
    const string GameDvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    const string SystemProfile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    const string GamesTask = SystemProfile + @"\Tasks\Games";

    static TweakValue User(string key, string name, int value, string? original, string label) =>
        new(RegHive.CurrentUser, key, name, RegValueKind.DWord, value.ToString(), original, label);

    static TweakValue Machine(string key, string name, long value, string? original, string label) =>
        new(RegHive.LocalMachine, key, name, RegValueKind.DWord, value.ToString(), original, label);

    static TweakValue MachineText(string key, string name, string value, string? original, string label) =>
        new(RegHive.LocalMachine, key, name, RegValueKind.String, value, original, label);

    const string Admin =
        "These values are machine-wide, so Windows asks for administrator rights once, for the one reg import osXos shows on Review.";

    public static readonly RegistryTweak GameBarRecording = new(
        Slug: "game-dvr-off",
        Category: ToolCategory.Gaming,
        Name: "Turn Off Game Bar Background Recording",
        Summary: "Stop Windows recording the last minutes of gameplay in the background, which costs frames and disk writes on every game.",
        IconKey: "IconPlay",
        Values: new[]
        {
            User(GameConfigStore, "GameDVR_Enabled", 0, "1", "Game DVR capture"),
            User(GameDvr, "AppCaptureEnabled", 0, null, "Game Bar captures"),
            User(GameDvr, "HistoricalCaptureEnabled", 0, null, "\"Record what happened\" background recording"),
        },
        RestartsExplorer: false,
        AppliedText: "Game Bar no longer records in the background.",
        RevertedText: "Game Bar captures follow Windows' defaults again.",
        Steps: new ToolStep[]
        {
            new("What background recording costs",
                "With \"Record what happened\" on, Windows encodes your screen continuously so it can save the last few minutes on demand. That encoder runs on the GPU and writes to disk the whole time a game is open."),
            new("Switch the capture off",
                @"GameDVR_Enabled = 0 under HKEY_CURRENT_USER\System\GameConfigStore, and AppCaptureEnabled and HistoricalCaptureEnabled = 0 under the GameDVR key — the values the switches in Settings → Gaming → Captures write."),
            new("What stays",
                "The Game Bar itself (Win+G), its performance widget and Xbox social features keep working. Only recording is off, and Win+Alt+R does nothing until you undo this."),
            new("Run it again to undo",
                "GameDVR_Enabled goes back to 1 and the other two values are removed, which is Windows' default. No administrator rights; only your account is affected."),
        })
    {
        AppliedLabel = "Recording off",
        NotAppliedLabel = "Recording on",
    };

    public static readonly RegistryTweak GamesScheduler = new(
        Slug: "games-scheduler",
        Category: ToolCategory.Gaming,
        Name: "Prioritise Games in the Multimedia Scheduler",
        Summary: "Give games the high scheduling category and I/O priority Windows reserves for audio and video, and reserve less CPU for background work.",
        IconKey: "IconPlay",
        Values: new[]
        {
            Machine(GamesTask, "Priority", 6, "2", "Games task thread priority"),
            MachineText(GamesTask, "Scheduling Category", "High", "Medium", "Games task scheduling category"),
            MachineText(GamesTask, "SFIO Priority", "High", "Normal", "Games task disk I/O priority"),
            Machine(SystemProfile, "SystemResponsiveness", 10, "20", "CPU share kept back for background work"),
        },
        RestartsExplorer: false,
        AppliedText: "games are scheduled like pro audio, and background work is held to 10% of the CPU.",
        RevertedText: "the Games task is back on Windows' defaults.",
        Steps: new ToolStep[]
        {
            new("What the Multimedia Class Scheduler is",
                "MMCSS is the Windows service that keeps audio and video glitch-free by raising the threads that register with it. Games that use it — most DirectX titles do, through the \"Games\" task — get whatever that task is set to."),
            new("Raise the Games task",
                @"Under HKEY_LOCAL_MACHINE\...\Multimedia\SystemProfile\Tasks\Games: Priority 2 → 6, Scheduling Category Medium → High, SFIO Priority Normal → High. Those are the values Windows ships for its own Pro Audio task."),
            new("Hold back less for background work",
                "SystemResponsiveness is the share of CPU MMCSS keeps for everything else while a registered thread runs. Windows ships 20%; this sets 10%, the lowest Windows honours."),
            new("Administrator rights, and a restart",
                Admin + " MMCSS reads the task table when it starts, so the change takes effect after a restart. Running the tool again writes every value back to Windows' shipped default."),
        })
    {
        IsPreference = true,
        NeedsRestart = true,
        AppliedLabel = "Prioritised",
        NotAppliedLabel = "Default",
    };

    public static readonly RegistryTweak NetworkThrottling = new(
        Slug: "network-throttling-off",
        Category: ToolCategory.Gaming,
        Name: "Turn Off Multimedia Network Throttling",
        Summary: "Stop Windows capping network packet processing while audio or video plays, a known cause of ping spikes during voice chat.",
        IconKey: "IconNetwork",
        Values: new[]
        {
            Machine(SystemProfile, "NetworkThrottlingIndex", 4294967295, "10", "Network throttling while media plays"),
        },
        RestartsExplorer: false,
        AppliedText: "network packets are processed at full rate while media plays.",
        RevertedText: "Windows throttles non-multimedia packets again while media plays.",
        Steps: new ToolStep[]
        {
            new("What the throttle is",
                "While a multimedia thread is running — music, a video, voice chat — Windows limits how many non-multimedia network packets it processes per millisecond, to protect playback on slow CPUs. On a modern PC the limit only shows up as jitter in games."),
            new("Switch it off",
                @"NetworkThrottlingIndex under HKEY_LOCAL_MACHINE\...\Multimedia\SystemProfile goes from 10 (Windows' default: ten packets per millisecond) to 0xFFFFFFFF, Windows' own value for ""no throttling""."),
            new("Administrator rights, and a restart",
                Admin + " The network stack reads this at startup, so it takes effect after a restart. Running the tool again puts back 10."),
        })
    {
        NeedsRestart = true,
        AppliedLabel = "Throttling off",
        NotAppliedLabel = "Throttling on",
    };

    public static readonly RegistryTweak GpuScheduling = new(
        Slug: "gpu-scheduling",
        Category: ToolCategory.Gaming,
        Name: "Hardware-Accelerated GPU Scheduling",
        Summary: "Let the graphics card schedule its own work instead of the CPU — lower latency on supported GPUs, and required for DLSS Frame Generation.",
        IconKey: "IconImage",
        Values: new[]
        {
            Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, "1", "Hardware-accelerated GPU scheduling"),
        },
        RestartsExplorer: false,
        AppliedText: "the GPU schedules its own work.",
        RevertedText: "Windows schedules GPU work on the CPU again.",
        Steps: new ToolStep[]
        {
            new("What it changes",
                "Normally the CPU queues up work for the graphics card. With hardware scheduling, a processor on the GPU does it, which shaves latency and frees a little CPU. NVIDIA's DLSS Frame Generation will not run without it."),
            new("Set the switch Settings uses",
                @"HwSchMode under HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers: 2 is on and 1 is off — the same value Settings → System → Display → Graphics → ""Hardware-accelerated GPU scheduling"" writes."),
            new("Only on GPUs that support it",
                "It needs a GPU and driver that support it (NVIDIA GTX 10-series and later, AMD RX 5000 and later, recent Intel). On anything else Windows ignores the value and nothing changes."),
            new("Administrator rights, and a restart",
                Admin + " The graphics driver reads it at boot. Running the tool again sets it to off."),
        })
    {
        IsPreference = true,
        NeedsRestart = true,
    };

    public static readonly RegistryTweak MultiPlaneOverlay = new(
        Slug: "mpo-off",
        Category: ToolCategory.Gaming,
        Name: "Turn Off Multi-Plane Overlay",
        Summary: "Disable MPO, the display feature behind flickering, black screens and stutter in borderless games on some NVIDIA and multi-monitor setups.",
        IconKey: "IconImage",
        Values: new[]
        {
            Machine(@"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5, null, "Multi-plane overlay in the desktop compositor"),
        },
        RestartsExplorer: false,
        AppliedText: "the desktop compositor no longer uses multi-plane overlays.",
        RevertedText: "Windows uses multi-plane overlays again.",
        Steps: new ToolStep[]
        {
            new("What MPO does",
                "Multi-plane overlay lets the GPU show a game or video on its own hardware plane instead of compositing it, saving power. On some drivers and mixed-refresh-rate monitor setups it causes flicker, black frames and stutter in borderless windows."),
            new("Switch it off the way NVIDIA documents",
                @"OverlayTestMode = 5 under HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Dwm — the value NVIDIA's own support article gives for this exact problem."),
            new("Only if you have the problem",
                "MPO saves power, especially on laptops. If you have no flicker or stutter in borderless games, leave it on."),
            new("Administrator rights, and a restart",
                Admin + " The compositor reads it at boot. Running the tool again removes the value, which is Windows' default."),
        })
    {
        NeedsRestart = true,
        Caution = "Only worth doing if you see flicker, black frames or stutter in borderless games — MPO otherwise saves power.",
        AppliedLabel = "MPO off",
        NotAppliedLabel = "MPO on",
    };

    public static readonly RegistryTweak TimerResolution = new(
        Slug: "timer-resolution",
        Category: ToolCategory.Gaming,
        Name: "Keep High Timer Resolution for Games",
        Summary: "Make a game's request for a 1 ms timer hold even when its window is hidden or minimised, as it did before Windows 11.",
        IconKey: "IconPlay",
        Values: new[]
        {
            Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1, null, "Global timer resolution requests"),
        },
        RestartsExplorer: false,
        AppliedText: "timer resolution requests apply system-wide again.",
        RevertedText: "Windows decides timer resolution per window again.",
        Steps: new ToolStep[]
        {
            new("What changed in Windows 11",
                "Games ask Windows for a finer system timer — usually 1 ms instead of 15.6 ms — so frame pacing and input polling are precise. Windows 11 stopped honouring that request once the game's window is occluded or minimised, which some frame limiters and overlays trip over."),
            new("Restore the old behaviour",
                @"GlobalTimerResolutionRequests = 1 under HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\kernel, Microsoft's switch for exactly this. osXos does not request a timer itself; it only stops Windows ignoring the game's own request."),
            new("What it costs",
                "A finer timer wakes the CPU more often, so while any program has asked for one, a laptop draws a little more power."),
            new("Administrator rights, and a restart",
                Admin + " The kernel reads it at boot. Running the tool again removes the value."),
        })
    {
        IsPreference = true,
        NeedsRestart = true,
        AppliedLabel = "Global",
        NotAppliedLabel = "Per window",
        Unavailable = (_, _) => Task.FromResult(Environment.OSVersion.Version.Build < 22000
            ? "Windows 10 does not read this value — only Windows 11 limits timer requests by window."
            : null),
    };

    public static readonly RegistryTweak PowerThrottling = new(
        Slug: "power-throttling-off",
        Category: ToolCategory.Gaming,
        Name: "Turn Off Power Throttling",
        Summary: "Stop Windows moving background apps — a game's launcher, a recorder, a voice app — onto efficiency cores and low clocks.",
        IconKey: "IconSystem",
        Values: new[]
        {
            Machine(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1, null, "Power throttling of background apps"),
        },
        RestartsExplorer: false,
        AppliedText: "background apps run at full speed.",
        RevertedText: "Windows throttles background apps again.",
        Steps: new ToolStep[]
        {
            new("What power throttling is",
                "Windows guesses which apps you are not looking at and runs them in an efficiency mode — efficiency cores on hybrid Intel CPUs, lower clocks elsewhere. That saves battery, and sometimes catches a stream encoder, a voice app or a game's helper process."),
            new("Switch it off",
                @"PowerThrottlingOff = 1 under HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling, the documented system-wide switch."),
            new("What it costs",
                "On a laptop, battery life: background apps no longer get pushed into efficiency mode. On a desktop it costs a little power at idle."),
            new("Administrator rights, and a restart",
                Admin + " It takes effect after a restart. Running the tool again removes the value."),
        })
    {
        NeedsRestart = true,
        Caution = "On a laptop this costs battery life.",
        AppliedLabel = "Throttling off",
        NotAppliedLabel = "Throttling on",
    };

    public static IReadOnlyList<RegistryTweak> All => new[]
    {
        GameBarRecording, GamesScheduler, NetworkThrottling, GpuScheduling, MultiPlaneOverlay, TimerResolution, PowerThrottling,
    };
}
