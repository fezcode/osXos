using OsXos.Tools;
using OsXos.Tools.Windows;
using Xunit;

namespace OsXos.Tests;

/// <summary>
/// Which tools are switches, actions and pickers, pinned as lists like the
/// elevation allow-list: a tool losing its Review stage must be a deliberate,
/// visible change here, never a side effect.
/// </summary>
public class CardAuditTests
{
    static IReadOnlyList<ITool> All()
    {
        var runner = new FakeRunner();
        return TestCatalog.Windows().Concat(ToolCatalog.MacOS(runner)).Concat(ToolCatalog.Linux(runner)).ToList();
    }

    public static readonly string[] OwnSwitches =
    {
        "windows.dark-mode", "macos.dark-mode", "linux.dark-mode", "windows.hidden-files",
        "macos.finder-hidden-files", "macos.finder-bars", "macos.screenshot-folder",
        "windows.classic-context-menu", "windows.clock-seconds", "windows.full-path-title",
        "windows.hide-taskbar", "windows.game-boost", "windows.nagle-off", "windows.process-audit",
        "windows.editor-telemetry", "windows.codex-analytics",
    };

    public static readonly string[] WinUtilSwitches =
    {
        "windows.winutil-telemetry", "windows.winutil-location-tracking", "windows.winutil-hibernation",
        "windows.winutil-visual-effects", "windows.winutil-teredo", "windows.winutil-ipv6",
        "windows.winutil-start-recommendations", "windows.winutil-taskbar-centered", "windows.winutil-razer-autoinstall",
        "windows.winutil-dotnet", "windows.winutil-hyperv", "windows.winutil-legacymedia",
        "windows.winutil-wsl", "windows.winutil-nfs", "windows.winutil-sandbox",
    };

    static readonly string[] Launchers =
    {
        "windows.winutil-panel-computer", "windows.winutil-panel-control", "windows.winutil-panel-mouse",
        "windows.winutil-panel-network", "windows.winutil-panel-power", "windows.winutil-panel-printer",
        "windows.winutil-panel-programs", "windows.winutil-panel-region", "windows.winutil-panel-security",
        "windows.winutil-panel-sound", "windows.winutil-panel-system", "windows.winutil-panel-timedate",
        "windows.winutil-panel-firewall", "windows.winutil-panel-restore",
    };

    public static readonly string[] Actions = new[]
    {
        "windows.flush-dns", "macos.flush-dns", "linux.flush-dns", "windows.restart-explorer", "macos.restart-dock",
        "linux.restart-audio", "macos.quicklook-cache", "linux.icon-cache-rebuild", "windows.winutil-restore-point",
        "windows.winutil-ultimate-performance", "windows.winutil-fix-ntppool", "windows.winutil-sshserver",
        "windows.winutil-regbackup",
        // Pairs whose state cannot be read cheaply stay as two buttons.
        "windows.winutil-reserved-storage", "windows.winutil-reserved-storage-undo",
        "windows.winutil-logitech-autoinstall", "windows.winutil-logitech-autoinstall-undo",
        "windows.winutil-enablelegacyrecovery", "windows.winutil-disablelegacyrecovery",
    }.Concat(Launchers).ToArray();

    [Fact]
    public void Every_switch_and_action_in_the_audit_exists()
    {
        var ids = All().Select(t => t.Id).ToHashSet();
        Assert.All(CardAudit.Switches, id => Assert.Contains(id, ids));
        Assert.All(CardAudit.Actions, id => Assert.Contains(id, ids));
        Assert.All(CardAudit.Pickers.SelectMany(p => p.OptionIds), id => Assert.Contains(id, ids));
    }

    [Fact]
    public void The_switch_list_is_pinned()
    {
        var tweaks = TestCatalog.Windows().OfType<RegistryTweakTool>().Select(t => t.Id).ToList();
        Assert.Equal(48, tweaks.Count);

        string[] mergedPairs = { "windows.winutil-explorer-folder-discovery", "windows.winutil-store-search" };
        var expected = tweaks.Concat(OwnSwitches).Concat(WinUtilSwitches).Concat(mergedPairs).OrderBy(x => x).ToList();
        Assert.Equal(81, expected.Count);
        Assert.Equal(expected, CardAudit.Switches.OrderBy(x => x));
        Assert.All(All().Where(t => CardAudit.Switches.Contains(t.Id)), t => Assert.Equal(CardInteraction.Switch, t.Interaction));
    }

    [Fact]
    public void The_action_list_is_pinned()
    {
        Assert.Equal(Actions.OrderBy(x => x), CardAudit.Actions.OrderBy(x => x));
        Assert.All(All().Where(t => CardAudit.Actions.Contains(t.Id)), t =>
        {
            Assert.Equal(CardInteraction.Action, t.Interaction);
            Assert.False(string.IsNullOrWhiteSpace(t.ActionVerb), t.Id);
        });
    }

    [Fact]
    public void No_destructive_tool_is_a_switch_or_action()
    {
        Assert.All(All().Where(t => t.Interaction != CardInteraction.Window), t => Assert.False(t.IsDestructive, t.Id));
    }

    [Fact]
    public void Every_switch_has_a_state()
    {
        Assert.All(All().Where(t => t.Interaction == CardInteraction.Switch), t => Assert.IsAssignableFrom<IHasState>(t));
    }

    [Fact]
    public void Critical_tools_keep_their_window()
    {
        var all = All();
        string[] critical =
        {
            "windows.winutil-default-power-plans", "windows.winutil-bitlocker", "windows.winutil-services-manual",
            "windows.winutil-fix-network", "windows.winutil-fix-update", "windows.winutil-panel-dism",
            "windows.winutil-widgets-remove", "windows.ai-sandbox-accounts",
        };
        Assert.All(critical, id => Assert.Equal(CardInteraction.Window, all.Single(t => t.Id == id).Interaction));
        Assert.All(all.Where(t => t.IsReadOnly || t is LocationCleanupTool), t => Assert.Equal(CardInteraction.Window, t.Interaction));
    }

    [Fact]
    public void Pickers_are_DNS_and_Windows_Update()
    {
        Assert.Equal(2, CardAudit.Pickers.Count);

        var dns = CardAudit.Pickers.Single(p => p.Id == "windows.dns-picker");
        Assert.Equal(new[]
        {
            "windows.winutil-dns-google", "windows.winutil-dns-cloudflare", "windows.winutil-dns-cloudflare-malware",
            "windows.winutil-dns-cloudflare-malware-adult", "windows.winutil-dns-open-dns", "windows.winutil-dns-quad9",
            "windows.winutil-dns-adguard-ads-trackers", "windows.winutil-dns-adguard-ads-trackers-malware-adult",
            "windows.winutil-dns-dhcp",
        }.OrderBy(x => x), dns.OptionIds.OrderBy(x => x));
        Assert.Empty(dns.ConfirmIds);

        var updates = CardAudit.Pickers.Single(p => p.Id == "windows.updates-picker");
        Assert.Equal(new[] { "windows.winutil-updates-default", "windows.winutil-updates-security", "windows.winutil-updates-disable" },
            updates.OptionIds);
        Assert.Equal(new[] { "windows.winutil-updates-disable" }, updates.ConfirmIds);
        Assert.Contains("SoftwareDistribution", updates.ConfirmText);
    }

    static async Task<ToolState?> StateOf(ITool tool)
    {
        if (tool is not IHasState s) return null;
        try { return await s.ReadStateAsync(default); } catch { return null; }
    }

    [Fact]
    public async Task Every_switch_and_action_says_what_it_does()
    {
        foreach (var t in All().Where(t => t.Interaction == CardInteraction.Switch))
            Assert.False(string.IsNullOrWhiteSpace(t.Effect(await StateOf(t))), t.Id);
        foreach (var t in All().Where(t => t.Interaction == CardInteraction.Action))
            Assert.False(string.IsNullOrWhiteSpace(t.Effect(null)), t.Id);
    }

    [Fact]
    public async Task A_registry_tweak_effect_names_the_direction()
    {
        var copilot = All().Single(t => t.Id == "windows.copilot-off");
        Assert.StartsWith("Turns off: ", copilot.Effect(await StateOf(copilot)));

        var registry = new FakeRegistry();
        foreach (var v in OsXosTweaks.Copilot.Values) registry.Set(v.Hive, v.KeyPath, v.Name, int.Parse(v.Value));
        var applied = TestCatalog.Windows(registry: registry).Single(t => t.Id == "windows.copilot-off");
        Assert.StartsWith("Turns on: ", applied.Effect(await StateOf(applied)));
    }

    [Fact]
    public async Task Tags_come_from_what_the_tool_already_knows()
    {
        var all = All();
        async Task<IReadOnlyList<CardTag>> Tags(string id)
        {
            var t = all.Single(x => x.Id == id);
            return CardTags.For(t, await StateOf(t));
        }

        var scheduler = await Tags("windows.games-scheduler");
        Assert.Contains(CardTag.Admin, scheduler);
        Assert.Contains(CardTag.NeedsReboot, scheduler);

        var bing = await Tags("windows.bing-search");
        Assert.Contains(CardTag.RestartsExplorer, bing);
        Assert.DoesNotContain(CardTag.Admin, bing);

        // The fake runner answers Recall's availability query with nothing: not a Copilot+ PC.
        Assert.Contains(CardTag.NotOnThisPC, await Tags("windows.recall-off"));
        Assert.Contains(CardTag.Caution, await Tags("windows.mpo-off"));
    }

    [Fact]
    public async Task A_winutil_tweak_line_names_its_values_and_keeps_capitals()
    {
        var delivery = All().Single(t => t.Id == "windows.tweak-delivery-optimization");
        var line = delivery.Effect(await StateOf(delivery))!;
        Assert.Contains("DODownloadMode", line);
        Assert.DoesNotContain("WinUtil's values", line);

        var dvr = All().Single(t => t.Id == "windows.game-dvr-off");
        Assert.Contains("Game Bar", dvr.Effect(await StateOf(dvr)));
    }

    [Fact]
    public async Task A_winutil_script_switch_says_what_it_changes_rather_than_repeating_its_summary()
    {
        var ipv6 = All().Single(t => t.Id == "windows.winutil-ipv6");
        var line = ipv6.Effect(await StateOf(ipv6))!;
        Assert.DoesNotContain(ipv6.Summary, line);
        Assert.Matches("registry value|service|script", line);
    }
}
