using System.Diagnostics;
using OsXos.Tools;
using OsXos.Tools.Windows;
using Xunit;

namespace OsXos.Tests;

/// <summary>
/// The Gaming category and the reports added beside it: Game Boost's library
/// discovery and priority rules, Nagle's per-interface values, and the installed
/// apps, graphics driver and disk usage reports. Nothing here touches a real
/// process, registry or game.
/// </summary>
public class GamingToolTests
{
    // ------------------------------------------------------------ libraries --

    [Fact]
    public void Steam_library_folders_are_read_from_libraryfolders_vdf()
    {
        const string vdf = """
            "libraryfolders"
            {
                "0"
                {
                    "path"		"C:\\Program Files (x86)\\Steam"
                    "label"		""
                }
                "1"
                {
                    "path"		"D:\\SteamLibrary"
                }
            }
            """;

        Assert.Equal(new[] { @"C:\Program Files (x86)\Steam", @"D:\SteamLibrary" }, GameLibraries.ParseSteamLibraries(vdf));
    }

    [Fact]
    public void An_epic_manifest_gives_its_install_location_and_bad_json_gives_nothing()
    {
        Assert.Equal(@"E:\Epic\Fortnite", GameLibraries.ParseEpicManifest("""{ "DisplayName": "Fortnite", "InstallLocation": "E:\\Epic\\Fortnite" }"""));
        Assert.Null(GameLibraries.ParseEpicManifest("not json"));
        Assert.Null(GameLibraries.ParseEpicManifest("{}"));
    }

    [Fact]
    public void Libraries_come_from_every_launcher_and_only_folders_that_exist()
    {
        var registry = new FakeRegistry()
            .Set(RegHive.CurrentUser, @"Software\Valve\Steam", "SteamPath", "c:/steam")
            .Set(RegHive.LocalMachine, @"SOFTWARE\WOW6432Node\GOG.com\Games\1207658924", "path", @"D:\GOG Games\Witcher")
            .Set(RegHive.LocalMachine, @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs\5", "InstallDir", "D:/Ubisoft/Game/")
            .Set(RegHive.LocalMachine, Uninstall + @"\{ea1}", "Publisher", "Electronic Arts")
            .Set(RegHive.LocalMachine, Uninstall + @"\{ea1}", "DisplayName", "Need for Speed Heat")
            .Set(RegHive.LocalMachine, Uninstall + @"\{ea1}", "InstallLocation", @"D:\Games\Origin\NFS Heat\")
            .Set(RegHive.LocalMachine, Uninstall + @"\{eaapp}", "Publisher", "Electronic Arts")
            .Set(RegHive.LocalMachine, Uninstall + @"\{eaapp}", "DisplayName", "EA app")
            .Set(RegHive.LocalMachine, Uninstall + @"\{eaapp}", "InstallLocation", @"C:\Program Files\Electronic Arts\EA Desktop\");

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"c:\steam\steamapps\libraryfolders.vdf"] = "\"path\" \"c:\\\\steam\"\n\"path\" \"E:\\\\Library\"",
        };
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"c:\steam\steamapps\common", @"E:\Library\steamapps\common", @"D:\GOG Games\Witcher", @"D:\Ubisoft\Game\", @"F:\XboxGames",
            @"D:\Games\Origin\NFS Heat\", @"C:\Program Files\Electronic Arts\EA Desktop\",
        };

        var found = GameLibraries.Find(registry, existing.Contains, p => files.GetValueOrDefault(p),
            _ => Array.Empty<string>(), new[] { @"C:\", @"F:\" });

        Assert.Equal(new[] { "Steam", "Steam", "GOG", "Ubisoft Connect", "EA", "Xbox" }, found.Select(l => l.Launcher));
        Assert.DoesNotContain(found, l => l.Path == @"C:\XboxGames");
    }

    // --------------------------------------------------------------- engine --

    sealed class FakeTable : IProcessTable
    {
        public Dictionary<int, RunningProcess> Processes { get; } = new();
        public HashSet<int> Refuse { get; } = new();

        public FakeTable Add(int id, string name, string? path, ProcessPriorityClass priority = ProcessPriorityClass.Normal)
        {
            Processes[id] = new RunningProcess(id, name, path, priority);
            return this;
        }

        public ProcessPriorityClass? Priority(int id) => Processes[id].Priority;

        public IReadOnlyList<RunningProcess> Snapshot() => Processes.Values.ToList();

        public bool TrySetPriority(int id, ProcessPriorityClass priority)
        {
            if (Refuse.Contains(id) || !Processes.ContainsKey(id)) return false;
            Processes[id] = Processes[id] with { Priority = priority };
            return true;
        }
    }

    const string Library = @"D:\SteamLibrary\steamapps\common";
    const string Uninstall = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    [Fact]
    public void A_running_game_is_raised_and_background_apps_lowered_then_restored_when_it_exits()
    {
        var table = new FakeTable()
            .Add(1, "eldenring", Library + @"\ELDEN RING\Game\eldenring.exe")
            .Add(2, "chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe")
            .Add(3, "OneDrive", @"C:\Users\me\AppData\Local\Microsoft\OneDrive\OneDrive.exe", ProcessPriorityClass.AboveNormal)
            .Add(4, "Discord", @"C:\Users\me\AppData\Local\Discord\Discord.exe")
            .Add(5, "notepad", @"C:\Windows\notepad.exe");

        var engine = new GameBoostEngine(new[] { Library });
        engine.Tick(table);

        Assert.Equal(ProcessPriorityClass.AboveNormal, table.Priority(1));
        Assert.Equal(ProcessPriorityClass.BelowNormal, table.Priority(2));
        Assert.Equal(ProcessPriorityClass.BelowNormal, table.Priority(3));
        Assert.Equal(ProcessPriorityClass.Normal, table.Priority(4)); // voice chat is never lowered
        Assert.Equal(ProcessPriorityClass.Normal, table.Priority(5)); // not on the list

        table.Processes.Remove(1);
        engine.Tick(table);

        Assert.False(engine.Boosting);
        Assert.Equal(ProcessPriorityClass.Normal, table.Priority(2));
        Assert.Equal(ProcessPriorityClass.AboveNormal, table.Priority(3));
    }

    [Fact]
    public void Nothing_happens_without_a_game_and_helpers_in_a_library_are_not_games()
    {
        var table = new FakeTable()
            .Add(1, "UnityCrashHandler64", Library + @"\Game\UnityCrashHandler64.exe")
            .Add(2, "EasyAntiCheat_EOS", Library + @"\Game\EasyAntiCheat\EasyAntiCheat_EOS.exe")
            .Add(3, "chrome", @"C:\chrome.exe");

        var engine = new GameBoostEngine(new[] { Library });
        engine.Tick(table);

        Assert.False(engine.Boosting);
        Assert.All(table.Processes.Values, p => Assert.Equal(ProcessPriorityClass.Normal, p.Priority));
    }

    [Fact]
    public void A_priority_the_user_chose_is_never_overridden_or_restored_over()
    {
        var table = new FakeTable()
            .Add(1, "game", Library + @"\G\game.exe", ProcessPriorityClass.High)   // user set High
            .Add(2, "chrome", @"C:\chrome.exe", ProcessPriorityClass.Idle)          // user set Idle
            .Add(3, "slack", @"C:\slack.exe");

        var engine = new GameBoostEngine(new[] { Library });
        engine.Tick(table);

        Assert.Equal(ProcessPriorityClass.High, table.Priority(1));
        Assert.Equal(ProcessPriorityClass.Idle, table.Priority(2));
        Assert.Equal(ProcessPriorityClass.BelowNormal, table.Priority(3));

        // The user changes Slack themselves mid-game; the restore must leave it alone.
        table.TrySetPriority(3, ProcessPriorityClass.High);
        table.Processes.Remove(1);
        engine.Tick(table);

        Assert.Equal(ProcessPriorityClass.High, table.Priority(3));
    }

    [Fact]
    public void A_reused_process_id_is_not_restored_as_the_old_process()
    {
        var table = new FakeTable()
            .Add(1, "game", Library + @"\G\game.exe")
            .Add(2, "chrome", @"C:\chrome.exe");

        var engine = new GameBoostEngine(new[] { Library });
        engine.Tick(table);

        table.Processes[2] = new RunningProcess(2, "explorer", @"C:\Windows\explorer.exe", ProcessPriorityClass.BelowNormal);
        table.Processes.Remove(1);
        engine.Tick(table);

        Assert.Equal(ProcessPriorityClass.BelowNormal, table.Priority(2));
    }

    [Fact]
    public void A_process_that_refuses_is_skipped_and_the_keeper_restores_on_stop()
    {
        var table = new FakeTable()
            .Add(1, "game", Library + @"\G\game.exe")
            .Add(2, "chrome", @"C:\chrome.exe");
        table.Refuse.Add(1); // an elevated game

        var ticks = 0;
        GameBoostKeeper.Run(table, () => new[] { Library }, _ => ++ticks == 2);

        Assert.Equal(ProcessPriorityClass.Normal, table.Priority(1));
        Assert.Equal(ProcessPriorityClass.Normal, table.Priority(2)); // restored as the keeper stopped
    }

    // ----------------------------------------------------------------- tool --

    [Fact]
    public async Task Game_Boost_turns_on_with_a_sign_in_entry_and_off_again()
    {
        var registry = new FakeUserRegistry();
        var keeper = new FakeGameBoost();
        var tool = new GameBoostTool(registry, keeper,
            () => new[] { new GameLibrary("Steam", Library) }, () => @"C:\Apps\osXos.exe");

        Assert.Equal("Off", (await tool.ReadStateAsync(default)).Label);
        var on = await tool.RunAsync(await tool.InspectAsync(default), default);

        Assert.True(on.Ok);
        Assert.Equal(new[] { @"C:\Apps\osXos.exe" }, keeper.Started);
        Assert.Equal("\"C:\\Apps\\osXos.exe\" --game-boost", registry.GetString(GameBoostTool.RunKey, GameBoostTool.RunValue));
        Assert.Equal("On", (await tool.ReadStateAsync(default)).Label);

        var off = await tool.RunAsync(await tool.InspectAsync(default), default);
        Assert.True(off.Ok);
        Assert.Equal(1, keeper.Stops);
        Assert.Null(registry.GetString(GameBoostTool.RunKey, GameBoostTool.RunValue));
    }

    [Fact]
    public async Task Game_Boost_is_blocked_when_there_is_no_game_library()
    {
        var tool = new GameBoostTool(new FakeUserRegistry(), new FakeGameBoost(), Array.Empty<GameLibrary>, () => "osXos.exe");
        var preview = await tool.InspectAsync(default);
        Assert.False(preview.CanRun);
        Assert.Contains("No game library", preview.Blocker);
    }

    // ---------------------------------------------------------------- Nagle --

    [Fact]
    public async Task Nagle_sets_two_values_on_each_interface_with_an_address()
    {
        const string key = NagleTool.InterfacesKey;
        var registry = new FakeRegistry()
            .Set(RegHive.LocalMachine, key + @"\{wifi}", "DhcpIPAddress", "192.168.1.20")
            .Set(RegHive.LocalMachine, key + @"\{static}", "IPAddress", new[] { "10.0.0.5" })
            .Set(RegHive.LocalMachine, key + @"\{idle}", "DhcpIPAddress", "0.0.0.0")
            .AddKey(RegHive.LocalMachine, key + @"\{never}");

        var tool = new NagleTool(registry, new FakeUserRegistry(), new FakeShellController(), new FakeRunner(),
            new ElevationService(new FakeRunner()));

        Assert.True(((ITool)tool).RequiresElevation);
        Assert.Equal(new[] { "10.0.0.5", "192.168.1.20" }, tool.Interfaces().Select(i => i.Address).OrderBy(a => a));

        var preview = await tool.InspectAsync(default);
        Assert.Equal(4, preview.Items.Count);
        Assert.True(preview.NeedsElevation);
        Assert.Equal("Nagle on", preview.State?.Label);
    }

    [Fact]
    public async Task Nagle_is_blocked_without_a_connected_interface()
    {
        var tool = new NagleTool(new FakeRegistry(), new FakeUserRegistry(), new FakeShellController(), new FakeRunner(),
            new ElevationService(new FakeRunner()));
        Assert.False((await tool.InspectAsync(default)).CanRun);
        Assert.Equal(StateTone.Unavailable, (await tool.ReadStateAsync(default)).Tone);
    }

    // -------------------------------------------------------------- reports --

    [Fact]
    public async Task The_graphics_driver_report_shows_version_age_and_the_makers_page()
    {
        const string key = GraphicsDriverTool.DisplayClass;
        var registry = new FakeRegistry()
            .Set(RegHive.LocalMachine, key + @"\0000", "DriverDesc", "NVIDIA GeForce RTX 4070")
            .Set(RegHive.LocalMachine, key + @"\0000", "ProviderName", "NVIDIA")
            .Set(RegHive.LocalMachine, key + @"\0000", "DriverVersion", "32.0.15.6094")
            .Set(RegHive.LocalMachine, key + @"\0000", "DriverDate", "8-14-2025")
            .Set(RegHive.LocalMachine, key + @"\Properties", "DriverDesc", "not an adapter");

        var tool = new GraphicsDriverTool(registry, () => new DateTime(2026, 11, 28));
        var preview = await tool.InspectAsync(default);

        Assert.Equal(2, preview.Items.Count);
        Assert.Equal("NVIDIA GeForce RTX 4070", preview.Items[0].Label);
        Assert.Contains("15 months old", preview.Items[0].Detail);
        Assert.Contains("older than six months", preview.Items[0].Detail);
        Assert.Equal("https://www.nvidia.com/Download/index.aspx", preview.Items[1].Detail);
        Assert.StartsWith("1 of 1", preview.Summary);
    }

    [Fact]
    public async Task The_installed_apps_report_skips_what_Settings_hides_and_puts_the_biggest_first()
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        var registry = new FakeRegistry()
            .Set(RegHive.LocalMachine, key + @"\Small", "DisplayName", "Small App")
            .Set(RegHive.LocalMachine, key + @"\Small", "EstimatedSize", 1024)
            .Set(RegHive.LocalMachine, key + @"\Big", "DisplayName", "Big Game")
            .Set(RegHive.LocalMachine, key + @"\Big", "EstimatedSize", 50 * 1024 * 1024)
            .Set(RegHive.LocalMachine, key + @"\Big", "InstallDate", "20250301")
            .Set(RegHive.LocalMachine, key + @"\Runtime", "DisplayName", "Hidden Runtime")
            .Set(RegHive.LocalMachine, key + @"\Runtime", "SystemComponent", 1)
            .Set(RegHive.LocalMachine, key + @"\Patch", "DisplayName", "Patch KB1")
            .Set(RegHive.LocalMachine, key + @"\Patch", "ParentKeyName", "Big")
            .Set(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Mine", "DisplayName", "Per-user Tool");

        var preview = await new InstalledAppsTool(registry).InspectAsync(default);

        Assert.Equal(new[] { "Big Game", "Small App", "Per-user Tool" }, preview.Items.Select(i => i.Label));
        Assert.Contains("installed 2025-03-01", preview.Items[0].Detail);
        Assert.Contains("you only", preview.Items[2].Detail);
    }

    [Fact]
    public async Task The_disk_usage_report_ranks_folders_and_marks_the_ones_apps_own()
    {
        using var dir = new TempDir();
        dir.File(@"AppData\Local\big.bin", 4096);
        dir.File(@"Videos\clip.mp4", 8192);
        dir.File(@"Documents\a.txt", 16);
        dir.File("loose.txt", 10);

        var preview = await new DiskUsageTool(OSKind.Windows, dir.Path).InspectAsync(default);

        Assert.True(preview.CanRun);
        var top = preview.Items.Where(i => !i.Label.StartsWith(' ')).ToList();
        Assert.EndsWith("Videos", top[0].Label);
        Assert.EndsWith("AppData", top[1].Label);
        Assert.Contains("protected", top[1].Detail);
        Assert.DoesNotContain("protected", top[0].Detail);
        Assert.Contains(preview.Items, i => i.Label.TrimStart().EndsWith(Path.Combine("AppData", "Local")));
        Assert.All(preview.Items, i => Assert.Null(i.Bytes)); // a report has nothing reclaimable
    }

    [Fact]
    public async Task An_empty_home_blocks_the_disk_usage_report()
    {
        using var dir = new TempDir();
        Assert.False((await new DiskUsageTool(OSKind.Linux, dir.Path).InspectAsync(default)).CanRun);
    }
}
