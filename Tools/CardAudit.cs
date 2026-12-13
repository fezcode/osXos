using OsXos.Tools.Windows;

namespace OsXos.Tools;

/// <summary>
/// How a tool is used from its card. <see cref="Window"/> is today's flow —
/// Explain, Review, Result — and stays the default: anything not listed in
/// <see cref="CardAudit"/> keeps it.
/// </summary>
public enum CardInteraction
{
    /// <summary>Opens the tool window; nothing changes until Run on Review.</summary>
    Window,

    /// <summary>Flips from the card in one click; flipping back is the undo.</summary>
    Switch,

    /// <summary>A one-shot, non-destructive job run from a button on the card.</summary>
    Action,
}

/// <summary>
/// A family of mutually exclusive tools shown as one card with a dropdown.
/// Choosing an option in <paramref name="ConfirmIds"/> asks first with <paramref name="ConfirmText"/>.
/// </summary>
public sealed record PickerSpec(
    string Id,
    string Name,
    string Summary,
    IReadOnlyList<string> OptionIds,
    IReadOnlySet<string> ConfirmIds,
    string ConfirmText);

/// <summary>
/// The audited table of card interactions, approved 2026-11-29 (see
/// docs/superpowers/specs/2026-11-29-card-interactions-design.md). Every tool that
/// loses its Review stage is named here, and <c>CardAuditTests</c> pins the lists,
/// so none can lose it by accident. A destructive tool is never a switch or action.
/// </summary>
public static class CardAudit
{
    static string W(string slug) => "windows." + slug;

    public static readonly IReadOnlySet<string> Switches = new HashSet<string>(
        OsXosTweaks.All.Concat(GamingTweaks.All).Concat(TelemetryTweaks.All).Concat(WinUtilTweaks.All).Select(t => W(t.Slug))
            .Concat(new[]
            {
                // osXos's own
                "windows.dark-mode", "macos.dark-mode", "linux.dark-mode", "windows.hidden-files",
                "macos.finder-hidden-files", "macos.finder-bars", "macos.screenshot-folder",
                "windows.classic-context-menu", "windows.clock-seconds", "windows.full-path-title",
                "windows.hide-taskbar", "windows.game-boost", "windows.nagle-off", "windows.process-audit",
                "windows.editor-telemetry", "windows.codex-analytics",

                // WinUtil toggles
                "windows.winutil-telemetry", "windows.winutil-location-tracking", "windows.winutil-hibernation",
                "windows.winutil-visual-effects", "windows.winutil-teredo", "windows.winutil-ipv6",
                "windows.winutil-start-recommendations", "windows.winutil-taskbar-centered", "windows.winutil-razer-autoinstall",

                // WinUtil features (turn on only)
                "windows.winutil-dotnet", "windows.winutil-hyperv", "windows.winutil-legacymedia",
                "windows.winutil-wsl", "windows.winutil-nfs", "windows.winutil-sandbox",

                // WinUtil do/undo pairs merged into one switch (PairSwitches)
                "windows.winutil-explorer-folder-discovery", "windows.winutil-store-search",
            }));

    /// <summary>Each action and the verb on its button.</summary>
    public static readonly IReadOnlyDictionary<string, string> Verbs = new Dictionary<string, string>
    {
        ["windows.flush-dns"] = "Flush",
        ["macos.flush-dns"] = "Flush",
        ["linux.flush-dns"] = "Flush",
        ["windows.restart-explorer"] = "Restart",
        ["macos.restart-dock"] = "Restart",
        ["linux.restart-audio"] = "Restart",
        ["macos.quicklook-cache"] = "Reset",
        ["linux.icon-cache-rebuild"] = "Rebuild",
        ["windows.winutil-restore-point"] = "Create",
        ["windows.winutil-ultimate-performance"] = "Turn on",
        ["windows.winutil-fix-ntppool"] = "Turn on",
        ["windows.winutil-sshserver"] = "Turn on",
        ["windows.winutil-regbackup"] = "Turn on",
        ["windows.winutil-reserved-storage"] = "Apply",
        ["windows.winutil-reserved-storage-undo"] = "Undo",
        ["windows.winutil-logitech-autoinstall"] = "Apply",
        ["windows.winutil-logitech-autoinstall-undo"] = "Undo",
        ["windows.winutil-enablelegacyrecovery"] = "Turn on",
        ["windows.winutil-disablelegacyrecovery"] = "Turn off",
        ["windows.winutil-panel-computer"] = "Open",
        ["windows.winutil-panel-control"] = "Open",
        ["windows.winutil-panel-mouse"] = "Open",
        ["windows.winutil-panel-network"] = "Open",
        ["windows.winutil-panel-power"] = "Open",
        ["windows.winutil-panel-printer"] = "Open",
        ["windows.winutil-panel-programs"] = "Open",
        ["windows.winutil-panel-region"] = "Open",
        ["windows.winutil-panel-security"] = "Open",
        ["windows.winutil-panel-sound"] = "Open",
        ["windows.winutil-panel-system"] = "Open",
        ["windows.winutil-panel-timedate"] = "Open",
        ["windows.winutil-panel-firewall"] = "Open",
        ["windows.winutil-panel-restore"] = "Open",
    };

    public static IReadOnlySet<string> Actions { get; } = Verbs.Keys.ToHashSet();

    public static readonly IReadOnlyList<PickerSpec> Pickers = new[]
    {
        new PickerSpec("windows.dns-picker", "DNS Provider",
            "Choose which DNS servers every active network adapter uses, or go back to the ones your network hands out.",
            new[]
            {
                "windows.winutil-dns-google", "windows.winutil-dns-cloudflare", "windows.winutil-dns-cloudflare-malware",
                "windows.winutil-dns-cloudflare-malware-adult", "windows.winutil-dns-open-dns", "windows.winutil-dns-quad9",
                "windows.winutil-dns-adguard-ads-trackers", "windows.winutil-dns-adguard-ads-trackers-malware-adult",
                "windows.winutil-dns-dhcp",
            },
            new HashSet<string>(), ""),
        new PickerSpec("windows.updates-picker", "Windows Update",
            "Choose how Windows Update behaves: Microsoft's defaults, security updates only, or off.",
            new[] { "windows.winutil-updates-default", "windows.winutil-updates-security", "windows.winutil-updates-disable" },
            new HashSet<string> { "windows.winutil-updates-disable" },
            "Disabling Windows Update stops all updates, including security fixes, and deletes the downloaded update cache (C:\\Windows\\SoftwareDistribution). Continue?"),
    };

    public static CardInteraction For(string id) =>
        Switches.Contains(id) ? CardInteraction.Switch
        : Actions.Contains(id) ? CardInteraction.Action
        : CardInteraction.Window;
}

/// <summary>A small fact shown on a switch or action card, so its one click is never a surprise.</summary>
public enum CardTag
{
    /// <summary>Windows will ask for administrator rights.</summary>
    Admin,

    /// <summary>Explorer (or Finder) restarts, closing its windows.</summary>
    RestartsExplorer,

    /// <summary>Only takes effect after a restart.</summary>
    NeedsReboot,

    /// <summary>What it controls does not exist on this machine.</summary>
    NotOnThisPC,

    /// <summary>The tool carries a warning; its text is the tag's tooltip.</summary>
    Caution,
}

public static class CardTags
{
    /// <summary>The tags a card shows, from what the tool already declares.</summary>
    public static IReadOnlyList<CardTag> For(ITool tool, ToolState? state)
    {
        var tags = new List<CardTag>();
        if (tool.RequiresElevation) tags.Add(CardTag.Admin);
        if (tool.RestartsShell) tags.Add(CardTag.RestartsExplorer);
        if (tool.NeedsReboot) tags.Add(CardTag.NeedsReboot);
        if (state?.Tone == StateTone.Unavailable) tags.Add(CardTag.NotOnThisPC);
        if (tool.Warning is not null) tags.Add(CardTag.Caution);
        return tags;
    }

    /// <summary>
    /// What moving the switch does, named by the direction it would move: "Switch
    /// on: " or "Switch off: " and the text, its first letter capitalised (never
    /// lowered: "Game Bar", "WinUtil").
    /// </summary>
    public static string Line(bool turnsOn, string text) =>
        (turnsOn ? "Switch on: " : "Switch off: ") + (text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text);

    /// <summary>
    /// The line for a change described by one sentence, as WinUtil's are ("Stops
    /// Windows from publishing user activities"). Before it is applied that sentence
    /// is what the flip will do. Once applied it is what is in effect, and the flip
    /// is the way back - never the same sentence under a switch showing the opposite.
    /// </summary>
    public static string Flip(bool switchOn, bool applied, string change)
    {
        change = change.Trim();
        if (change.Length > 0 && !".!?".Contains(change[^1])) change += ".";
        return applied
            ? $"In effect: {change} {(switchOn ? "Switch off" : "Switch on")}: puts Windows' own setting back."
            : Line(!switchOn, change);
    }
}
