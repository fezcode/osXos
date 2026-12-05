using OsXos.Tools.Windows;

namespace OsXos.Tools;

/// <summary>
/// A switch's card name, its name before switches existed (kept as a search alias),
/// and whether the switch is on when the tool's change is applied.
/// </summary>
/// <param name="OnWhenApplied">
/// True for a change that turns something on ("Enable End Task With Right Click"):
/// applied reads as on. False for one that switches a thing off ("Disable
/// Telemetry"): the switch is on while the change is not applied.
/// </param>
public sealed record CardName(string Name, string OldName, bool OnWhenApplied = false);

/// <summary>
/// "Toggle X" for every switch: named after the thing, on when the thing is on.
/// The WinUtil entries are generated from WinUtil's own names and the generator
/// needs a WinUtil checkout, so their card names are applied here, at catalogue
/// time, rather than by regenerating. Ids never change.
/// </summary>
public static class CardNames
{
    static readonly (string Id, CardName Name)[] Table =
    {
        // osXos's own
        ("windows.dark-mode", new("Toggle Dark Mode", "Switch Dark / Light Mode")),
        ("macos.dark-mode", new("Toggle Dark Mode", "Switch Dark / Light Mode")),
        ("linux.dark-mode", new("Toggle Dark Mode", "Switch Dark / Light Mode")),
        ("windows.hidden-files", new("Toggle Hidden Files & Extensions", "Show Hidden Files & Extensions")),
        ("macos.finder-hidden-files", new("Toggle Hidden Files in Finder", "Show Hidden Files in Finder")),
        ("macos.finder-bars", new("Toggle Finder Path & Status Bars", "Show Finder Path & Status Bars")),
        ("macos.screenshot-folder", new("Toggle Screenshots in Pictures", "Save Screenshots to Pictures")),
        ("windows.classic-context-menu", new("Toggle Classic Right-Click Menu", "Classic Right-Click Menu")),
        ("windows.clock-seconds", new("Toggle Seconds on the Taskbar Clock", "Show Seconds on the Taskbar Clock")),
        ("windows.full-path-title", new("Toggle Full Path in Explorer Titles", "Show Full Path in Explorer Titles")),
        ("windows.hide-taskbar", new("Toggle Taskbar Hiding", "Hide the Taskbar")),
        ("windows.game-boost", new("Toggle Game Boost", "Game Boost")),
        ("windows.nagle-off", new("Toggle Nagle's Algorithm", "Turn Off Nagle's Algorithm")),
        ("windows.process-audit", new("Toggle Process Creation Logging", "Log Every Process Start", OnWhenApplied: true)),
        ("windows.bing-search", new("Toggle Bing in Start Search", "Turn Off Bing in Start Search")),
        ("windows.tips-and-ads", new("Toggle Tips, Suggestions & Ads", "Turn Off Tips, Suggestions & Ads")),
        ("windows.advertising-id", new("Toggle Advertising ID & Tailored Experiences", "Turn Off Advertising ID & Tailored Experiences")),
        ("windows.dev-telemetry", new("Toggle Developer Tool Telemetry", "Turn Off Developer Tool Telemetry")),
        ("windows.editor-telemetry", new("Toggle VS Code & Editor Telemetry", "Turn Off VS Code Telemetry")),
        ("windows.app-telemetry-policies", new("Toggle App Telemetry (Visual Studio & Browsers)", "Turn Off App Telemetry Policies")),
        ("windows.codex-analytics", new("Toggle Codex Analytics", "Turn Off Codex Analytics")),
        ("windows.copilot-off", new("Toggle Copilot", "Turn Off Copilot")),
        ("windows.recall-off", new("Toggle Recall & Click to Do", "Turn Off Recall & Click to Do")),

        // Gaming
        ("windows.game-dvr-off", new("Toggle Game Bar Background Recording", "Turn Off Game Bar Background Recording")),
        ("windows.games-scheduler", new("Toggle Game Priority in the Multimedia Scheduler", "Prioritise Games in the Multimedia Scheduler")),
        ("windows.network-throttling-off", new("Toggle Multimedia Network Throttling", "Turn Off Multimedia Network Throttling")),
        ("windows.gpu-scheduling", new("Toggle Hardware-Accelerated GPU Scheduling", "Hardware-Accelerated GPU Scheduling")),
        ("windows.mpo-off", new("Toggle Multi-Plane Overlay", "Turn Off Multi-Plane Overlay")),
        ("windows.timer-resolution", new("Toggle Global Timer Resolution", "Keep High Timer Resolution for Games")),
        ("windows.power-throttling-off", new("Toggle Power Throttling", "Turn Off Power Throttling")),

        // WinUtil registry tweaks
        ("windows.tweak-activity-history", new("Toggle Activity History", "Disable Activity History")),
        ("windows.tweak-consumer-features", new("Toggle Consumer Features", "Disable Consumer Features")),
        ("windows.tweak-device-companion-apps", new("Toggle Device Companion Apps", "Prevent Device Companion Apps")),
        ("windows.tweak-edge-debloat", new("Toggle Edge Debloat", "Debloat Microsoft Edge", OnWhenApplied: true)),
        ("windows.tweak-brave-debloat", new("Toggle Brave Debloat", "Debloat Brave Browser", OnWhenApplied: true)),
        ("windows.tweak-delivery-optimization", new("Toggle Delivery Optimization", "Disable Delivery Optimization")),
        ("windows.tweak-prefer-ipv4", new("Toggle IPv4 Preferred over IPv6", "Set IPv4 as Preferred", OnWhenApplied: true)),
        ("windows.tweak-rdp-unsigned-warning", new("Toggle RDP Unsigned File Warnings", "Disable RDP Unsigned File Warnings")),
        ("windows.tweak-end-task-taskbar", new("Toggle End Task on Right Click", "Enable End Task With Right Click", OnWhenApplied: true)),
        ("windows.tweak-start-menu-previous", new("Toggle Previous Start Menu Layout", "Enable Start Menu Previous Layout", OnWhenApplied: true)),
        ("windows.tweak-explorer-home-gallery", new("Toggle File Explorer Home and Gallery", "Disable File Explorer Home and Gallery")),
        ("windows.tweak-tray-notifications", new("Toggle System Tray Notifications & Calendar", "Disable System Tray Notifications & Calendar")),
        ("windows.tweak-battery-percentage", new("Toggle Tray Battery Percentage", "System Tray Battery Percentage")),
        ("windows.tweak-scrollbars-visible", new("Toggle Always-Visible Scrollbars", "Scrollbars Always Visible")),
        ("windows.tweak-window-snapping", new("Toggle Window Snapping", "Window Snapping")),
        ("windows.tweak-settings-home", new("Toggle Settings Home Page", "Settings Home Page")),
        ("windows.tweak-logon-blur", new("Toggle Logon Screen Acrylic Blur", "Logon Screen Acrylic Blur")),
        ("windows.tweak-lock-screen", new("Toggle Lock Screen", "Disable Lock Screen")),
        ("windows.tweak-taskbar-search", new("Toggle Taskbar Search Icon", "Taskbar Search Icon")),
        ("windows.tweak-taskbar-task-view", new("Toggle Taskbar Task View Icon", "Taskbar Task View Icon")),
        ("windows.tweak-wpbt", new("Toggle Windows Platform Binary Table (WPBT)", "Disable Windows Platform Binary Table (WPBT)")),
        ("windows.tweak-time-utc", new("Toggle Hardware Clock in UTC", "Set Time to UTC", OnWhenApplied: true)),
        ("windows.tweak-background-apps", new("Toggle Background Apps", "Disable Background Apps")),
        ("windows.tweak-detailed-bsod", new("Toggle Verbose Blue Screens", "BSoD Verbose Mode")),
        ("windows.tweak-verbose-logon", new("Toggle Verbose Sign-in Messages", "Logon Verbose Mode")),
        ("windows.tweak-new-outlook", new("Toggle New Outlook", "Microsoft Outlook New Version")),
        ("windows.tweak-mouse-acceleration", new("Toggle Mouse Acceleration", "Mouse Acceleration")),
        ("windows.tweak-numlock-startup", new("Toggle Num Lock at Startup", "Num Lock on Startup")),
        ("windows.tweak-standby-network", new("Toggle Network During S0 Sleep", "S0 Sleep Network Connectivity")),
        ("windows.tweak-s3-sleep", new("Toggle S3 Sleep", "S3 Sleep")),
        ("windows.tweak-sticky-keys", new("Toggle Sticky Keys", "Sticky Keys")),
        ("windows.tweak-game-mode", new("Toggle Game Mode", "Game Mode")),
        ("windows.tweak-storage-sense", new("Toggle Storage Sense", "Disable Storage Sense")),
        ("windows.tweak-long-paths", new("Toggle Long Paths", "Enable Long Paths")),

        // WinUtil scripts
        ("windows.winutil-telemetry", new("Toggle Telemetry", "Disable Telemetry")),
        ("windows.winutil-location-tracking", new("Toggle Location Tracking", "Disable Location Tracking")),
        ("windows.winutil-hibernation", new("Toggle Hibernation", "Disable Hibernation")),
        ("windows.winutil-visual-effects", new("Toggle Best-Performance Visual Effects", "Set Visual Effects to Best Performance", OnWhenApplied: true)),
        ("windows.winutil-teredo", new("Toggle Teredo", "Disable Teredo")),
        ("windows.winutil-ipv6", new("Toggle IPv6", "Disable IPv6")),
        ("windows.winutil-start-recommendations", new("Toggle Start Menu Recommendations", "Start Menu Recommendations")),
        ("windows.winutil-taskbar-centered", new("Toggle Centered Taskbar Icons", "Taskbar Centered Icons")),
        ("windows.winutil-razer-autoinstall", new("Toggle Razer Software Auto-Install", "Disable Razer Software Auto-Install")),
        ("windows.winutil-dotnet", new("Toggle .NET Framework (2, 3, 4)", "Enable .NET Framework (Versions 2, 3, 4)")),
        ("windows.winutil-hyperv", new("Toggle Hyper-V", "Enable Hyper-V")),
        ("windows.winutil-legacymedia", new("Toggle Legacy Media Components (WMP, DirectPlay)", "Enable Legacy Media Components (WMP, DirectPlay)")),
        ("windows.winutil-wsl", new("Toggle Windows Subsystem for Linux (WSL)", "Enable Windows Subsystem for Linux (WSL)")),
        ("windows.winutil-nfs", new("Toggle Network File System (NFS)", "Enable Network File System (NFS)")),
        ("windows.winutil-sandbox", new("Toggle Windows Sandbox", "Enable Windows Sandbox")),
        ("windows.winutil-explorer-folder-discovery", new("Toggle Automatic Folder Discovery", "Disable File Explorer Automatic Folder Discovery")),
        ("windows.winutil-store-search", new("Toggle Store Results in Search", "Disable Microsoft Store Recommended Search Results")),
    };

    public static readonly IReadOnlyDictionary<string, CardName> Switches = Table.ToDictionary(e => e.Id, e => e.Name);

    /// <summary>A registry tweak as its switch card names it.</summary>
    public static RegistryTweak Apply(string id, RegistryTweak tweak) =>
        Switches.TryGetValue(id, out var n)
            ? tweak with { Name = n.Name, IsPreference = tweak.IsPreference || n.OnWhenApplied }
            : tweak;

    /// <summary>A WinUtil script entry as its switch card names it.</summary>
    public static WinUtilScript Apply(string id, WinUtilScript entry) =>
        Switches.TryGetValue(id, out var n)
            ? entry with { Name = n.Name, IsPreference = entry.IsPreference || n.OnWhenApplied }
            : entry;

    /// <summary>Names the tool used to have, which search still matches.</summary>
    public static IReadOnlyList<string> Aliases(string id) =>
        Switches.TryGetValue(id, out var n) ? new[] { n.OldName } : Array.Empty<string>();
}
