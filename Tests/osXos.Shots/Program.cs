using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.ReactiveUI;
using OsXos;
using OsXos.Menus;
using OsXos.Models;
using OsXos.Services;
using OsXos.Tools;
using OsXos.ViewModels;
using OsXos.Views;

namespace OsXos.Shots;

/// <summary>
/// Renders the real windows off-screen and writes them to PNG. Every shot goes
/// through the same XAML the app uses, so what lands in out/ is what the app draws.
/// </summary>
static class Program
{
    static string OutDir = "";

    [STAThread]
    static void Main(string[] args)
    {
        OutDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "out");
        Directory.CreateDirectory(OutDir);

        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .UseReactiveUI()
            .AfterSetup(_ =>
            {
                if (args.Contains("--reviews")) CaptureReviewsOnly();
                else if (args.Contains("--operation-theatre")) CaptureOperationTheatre();
                else Capture();
            })
            .SetupWithoutStarting();

        Console.WriteLine($"shots written to {OutDir}");
    }

    static void Capture()
    {
        var services = new AppServices();

        // Every palette, on the page with the most surface types on it.
        foreach (var theme in new[] { "default", "harbor-night", "blueprint", "orchid-dusk", "operation-theatre" })
        {
            // The view model has to be built first: SettingsViewModel's constructor
            // applies the saved theme, so applying one before this would be undone.
            var vm = new MainWindowViewModel(services);
            ThemeManager.ApplyTheme(ThemeCatalog.FindTheme(theme));
            ThemeManager.ApplyFont(ThemeCatalog.FindFont("neo-grotesque"));

            Shoot($"main-{theme}", new MainWindow { DataContext = vm }, 1180, 760);
        }

        ThemeManager.ApplyTheme(ThemeCatalog.FindTheme("default"));

        // All Tools, after a real (read-only) scan of this machine, with a few ticked.
        var allVm = new MainWindowViewModel(services);
        allVm.SelectedNav = allVm.NavItems.First(n => n.Vm is AllToolsViewModel);
        var scan = allVm.AllTools.RefreshAsync();
        while (!scan.IsCompleted) Pump();
        foreach (var item in allVm.AllTools.Items.Where(i => i.IsSelectable).Take(3)) item.IsChecked = true;
        Shoot("all-tools", new MainWindow { DataContext = allVm }, 1180, 900);
        allVm.AllTools.ReviewCommand.Execute().Subscribe(_ => { });
        Shoot("all-tools-confirm", new MainWindow { DataContext = allVm }, 1180, 900);

        // The run report, from stand-in tools: a real batch would change this machine.
        var reportVm = new MainWindowViewModel(services);
        var stubs = new ITool[]
        {
            new ReportStub("stub.temp", "Empty Temp Folder", "IconTrash", ToolResult.Success(
                "720.1 MB reclaimed from 647 items",
                "Removed 631 of 647 items, reclaiming 720.1 MB.",
                "16 left in place — held open by a running program.")),
            new ReportStub("stub.shader", "Clear Shader Caches", "IconImage", ToolResult.Success(
                "22.1 MB reclaimed from 3 locations",
                "Removed 1,204 items across 3 locations, reclaiming 22.1 MB.",
                "Shaders are compiled again the first time something needs them.")),
            new ReportStub("stub.update", "Clear Windows Update Cache", "IconDownload", ToolResult.Failure(
                "Cancelled", "Administrator rights were declined, so nothing was changed.")),
            new ReportStub("stub.menu", "Classic Right-Click Menu", "IconViewList", ToolResult.Success(
                "The classic right-click menu is on",
                "Right-clicking now shows the full menu straight away.",
                "Explorer was restarted.")),
        };
        var stubPage = new AllToolsViewModel(new ToolRegistry(OSKind.Windows, stubs), OSKind.Windows);
        var stubScan = stubPage.RefreshAsync();
        while (!stubScan.IsCompleted) Pump();
        foreach (var item in stubPage.Items) item.IsChecked = true;
        var stubRun = stubPage.RunSelectedAsync();
        while (!stubRun.IsCompleted) Pump();
        Shoot("all-tools-report", new Window
        {
            Content = new AllToolsView { DataContext = stubPage },
            Background = Avalonia.Media.Brushes.Transparent,
        }, 1000, 760);

        // Every category page, so a new tool's card is seen in place.
        var catVm = new MainWindowViewModel(services);
        foreach (var nav in catVm.NavItems.Where(n => n.Vm is CategoryViewModel).ToList())
        {
            var vm = new MainWindowViewModel(services);
            vm.SelectedNav = vm.NavItems.First(n => n.Name == nav.Name);
            Shoot("category-" + nav.Name.ToLowerInvariant().Replace(" & ", "-").Replace(' ', '-'),
                new MainWindow { DataContext = vm }, 1180, 900);
        }

        // Switch, action and picker cards, in the default palette and Operation Theatre:
        // the whole Network page (its DNS picker sits below the fold), and a page of
        // cards caught mid-flip, after a failure and after a flip that needs a reboot.
        foreach (var theme in new[] { "default", "operation-theatre" })
        {
            var netVm = new MainWindowViewModel(services);
            ThemeManager.ApplyTheme(ThemeCatalog.FindTheme(theme));
            netVm.SelectedNav = netVm.NavItems.First(n => n.Name == "Network");
            if (netVm.SelectedNav.Vm is CategoryViewModel net) net.RefreshStates();
            Pump();
            Shoot($"cards-network-{theme}", new MainWindow { DataContext = netVm }, 1180, 2700);

            var busy = new CardStub("stub.busy", "Toggle Telemetry", hang: true);
            var failed = new CardStub("stub.failed", "Toggle IPv6", fail: true);
            var reboot = new CardStub("stub.reboot", "Toggle Hardware-Accelerated GPU Scheduling", reboot: true);
            var page = new CategoryViewModel(CategoryCatalog.Find(OSKind.Windows, ToolCategory.Gaming)!, OSKind.Windows,
                new ITool[] { busy, failed, reboot }, _ => Task.CompletedTask,
                // Its own gate, wide enough that the hanging stub does not hold up the other two.
                runner: new CardRunner(new SemaphoreSlim(3, 3)));
            page.RefreshStates();
            Pump();
            foreach (var card in page.Cards.OfType<ToolCardViewModel>()) _ = card.FlipAsync();
            Pump();
            Shoot($"cards-states-{theme}", new Window
            {
                Content = new CategoryView { DataContext = page },
                Background = Avalonia.Media.Brushes.Transparent,
            }, 1000, 640);
        }
        ThemeManager.ApplyTheme(ThemeCatalog.FindTheme("default"));

        // Settings, and the main window with About open.
        var settingsVm = new MainWindowViewModel(services);
        settingsVm.SelectedNav = settingsVm.NavItems[^1];
        Shoot("settings", new MainWindow { DataContext = settingsVm }, 1180, 760);

        // Tall enough that the whole settings stream is on one canvas: the cards
        // below the fold are exactly the ones a scrolled screenshot never shows.
        var tallVm = new MainWindowViewModel(services);
        tallVm.SelectedNav = tallVm.NavItems[^1];
        Shoot("settings-tall", new MainWindow { DataContext = tallVm }, 1180, 1560);

        // Both modes through the Settings switch rather than ApplyTheme, so the switch
        // is drawn in the state the app puts it in. A throwaway data directory, so
        // nothing here can reach the real settings file.
        var modeDir = Path.Combine(Path.GetTempPath(), "osxos-shots-" + Guid.NewGuid().ToString("N"));
        try
        {
            var modeServices = new AppServices(modeDir);
            foreach (var dark in new[] { false, true })
            {
                var modeVm = new MainWindowViewModel(modeServices);
                modeVm.Settings.IsDarkMode = dark;
                modeVm.SelectedNav = modeVm.NavItems[^1];
                Shoot(dark ? "mode-dark" : "mode-light", new MainWindow { DataContext = modeVm }, 1180, 760);
            }
        }
        finally
        {
            try { Directory.Delete(modeDir, recursive: true); } catch { }
        }
        CaptureOperationTheatre();
        ThemeManager.ApplyTheme(ThemeCatalog.FindTheme("default"));

        var aboutVm = new MainWindowViewModel(services);
        aboutVm.OpenAboutCommand.Execute().Subscribe(_ => { });
        Shoot("about", new MainWindow { DataContext = aboutVm }, 1180, 760);

        // Search results.
        var searchVm = new MainWindowViewModel(services);
        searchVm.Query = "cache";
        Shoot("search", new MainWindow { DataContext = searchVm }, 1180, 760);

        // Build the native menu for real. This cannot prove macOS *draws* it, but it
        // does prove the tree converts without throwing and that every row survives.
        DumpNativeMenu(services);

        // The tool window, at each of its three stages.
        var tool = services.Tools.Tools.First(t => t.Id == "windows.icon-cache");

        var explain = new ToolWindowViewModel(tool, services.OS, alwaysExplain: true);
        Shoot("tool-explain", new ToolWindow { DataContext = explain }, 660, 580);

        var review = new ToolWindowViewModel(tool, services.OS, alwaysExplain: false);
        Pump();
        Shoot("tool-review", new ToolWindow { DataContext = review }, 660, 580);

        // A forty-thousand-row preview, which is what a real temp folder looks like
        // and what froze the window before the list virtualized.
        var bigSw = System.Diagnostics.Stopwatch.StartNew();
        var big = new ToolWindowViewModel(new BigStub(40000), services.OS, alwaysExplain: false);
        Pump();
        Console.WriteLine($"  40k rows ready in {bigSw.ElapsedMilliseconds} ms ({big.Rows.Count} rows)");
        var shootSw = System.Diagnostics.Stopwatch.StartNew();
        Shoot("tool-bigsweep", new ToolWindow { DataContext = big }, 660, 580);
        Console.WriteLine($"  40k rows rendered in {shootSw.ElapsedMilliseconds} ms");

        // Mid-run, with the progress readout up.
        var runTool = new SlowStub();
        var running = new ToolWindowViewModel(runTool, services.OS, alwaysExplain: false);
        Pump();
        running.RunCommand.Execute().Subscribe(_ => { }, _ => { });
        Pump();
        Shoot("tool-running", new ToolWindow { DataContext = running }, 660, 580);
        runTool.Release();

        CaptureReviews(services, "review-", 660, 580);

        // A blocked preview: the honest "nothing to do here" path.
        var blocked = new ToolWindowViewModel(
            new BlockedStub(), services.OS, alwaysExplain: false);
        Pump();
        Shoot("tool-blocked", new ToolWindow { DataContext = blocked }, 660, 580);
    }

    /// <summary>
    /// The reports, and a sweep whose rows can be unticked, on this machine's own
    /// data. Inspection only: nothing here presses Run.
    /// </summary>
    static void CaptureReviews(AppServices services, string prefix, int width, int height)
    {
        foreach (var id in new[]
        {
            "windows.installed-drivers", "windows.network-connections", "windows.network-configuration",
            "windows.sleep-states", "windows.developer-caches", "windows.startup-apps", "windows.path-health",
        })
        {
            if (services.Tools.Tools.FirstOrDefault(t => t.Id == id) is not { } real) continue;
            var vm = new ToolWindowViewModel(real, services.OS, alwaysExplain: false);
            for (var i = 0; i < 100 && vm.Inspecting; i++) { Thread.Sleep(100); Pump(); }
            if (id == "windows.developer-caches" && vm.Rows.Count > 1) vm.Rows[1].IsChecked = false;
            Pump();
            Shoot(prefix + id.Split('.')[1], new ToolWindow { DataContext = vm }, width, height);
        }
    }

    /// <summary>Just the Review stage and the switch cards, in both looks: the quick check after touching either.</summary>
    static void CaptureReviewsOnly()
    {
        var services = new AppServices();
        foreach (var theme in new[] { "default", "operation-theatre" })
        {
            var vm = new MainWindowViewModel(services);
            ThemeManager.ApplyTheme(ThemeCatalog.FindTheme(theme));
            ThemeManager.ApplyFont(ThemeCatalog.FindFont("neo-grotesque"));
            vm.SelectedNav = vm.NavItems.First(n => n.Name.StartsWith("Privacy", StringComparison.Ordinal));
            var main = new MainWindow { DataContext = vm };
            Shoot($"cards-{theme}", main, 1180, 1100, close: false);
            for (var i = 0; i < 30; i++) { Thread.Sleep(100); Pump(); }
            Shoot($"cards-{theme}", main, 1180, 1100);

            var theatre = theme == "operation-theatre";
            CaptureReviews(services, $"review-{theme}-", theatre ? 1180 : 660, theatre ? 680 : 580);
            var big = new ToolWindowViewModel(new BigStub(40000), services.OS, alwaysExplain: false);
            Pump();
            Shoot($"review-{theme}-bigsweep", new ToolWindow { DataContext = big }, theatre ? 1180 : 660, theatre ? 680 : 580);
        }
    }

    static void CaptureOperationTheatre()
    {
        // Exercise the real picker and live resource changes without touching the
        // user's saved appearance. PATH inspection and reporting are read-only.
        var dataDir = Path.Combine(Path.GetTempPath(), "osxos-shots-" + Guid.NewGuid().ToString("N"));
        MainWindow? main = null;
        ToolWindow? toolWindow = null;
        try
        {
            var services = new AppServices(dataDir);
            var vm = new MainWindowViewModel(services);
            vm.Settings.SelectedTheme = ThemeCatalog.FindTheme("operation-theatre");
            vm.SelectedNav = vm.NavItems.First(n => n.Name == "Developer");
            main = new MainWindow { DataContext = vm };
            Shoot("operation-theatre-developer", main, 1180, 760, close: false);

            vm.SelectedNav = vm.NavItems[^1];
            Shoot("operation-theatre-settings", main, 1180, 1000, close: false);
            Shoot("operation-theatre-settings-minimum", main, 920, 600, close: false);

            // Save only to this harness's temporary directory so leaving Settings
            // exercises normal navigation rather than the unsaved-changes prompt.
            vm.Settings.Save();
            vm.SelectedNav = vm.NavItems.First(n => n.Vm is AllToolsViewModel);
            Shoot("operation-theatre-all-tools", main, 1180, 760, close: false);
            vm.OpenAboutCommand.Execute().Subscribe();
            Shoot("operation-theatre-about", main, 1180, 760, close: false);
            vm.CloseAboutCommand.Execute().Subscribe();

            var path = services.Tools.Tools.First(t => t.Id == "windows.path-health");
            var toolVm = new ToolWindowViewModel(path, services.OS, alwaysExplain: true);
            toolWindow = new ToolWindow { DataContext = toolVm };
            Shoot("operation-theatre-tool-explain", toolWindow, 1180, 680, close: false);
            while (toolVm.Inspecting) Pump();
            if (!toolVm.CanRun)
                throw new InvalidOperationException("PATH report could not be inspected: " + toolVm.Blocker);
            toolVm.ContinueCommand.Execute().Subscribe();
            Shoot("operation-theatre-tool-review", toolWindow, 1180, 680, close: false);

            var complete = false;
            Exception? error = null;
            using var run = toolVm.RunCommand.Execute().Subscribe(
                _ => { },
                ex => { error = ex; complete = true; },
                () => complete = true);
            while (!complete) Pump();
            if (error != null) throw new InvalidOperationException("PATH report did not finish.", error);
            if (!toolVm.IsResult) throw new InvalidOperationException("PATH report did not reach Result.");
            Shoot("operation-theatre-tool-result", toolWindow, 1180, 680);
            toolWindow = null;

            // These previews cover dense and exceptional layouts without running
            // a destructive tool or requesting administrator rights.
            var elevatedVm = new ToolWindowViewModel(new ElevatedStub(), services.OS, alwaysExplain: true);
            toolWindow = new ToolWindow { DataContext = elevatedVm };
            Shoot("operation-theatre-tool-minimum", toolWindow, 920, 600, close: false);
            while (elevatedVm.Inspecting) Pump();
            elevatedVm.ContinueCommand.Execute().Subscribe();
            Shoot("operation-theatre-tool-administrator", toolWindow, 1180, 680);
            toolWindow = null;

            var blockedVm = new ToolWindowViewModel(new BlockedStub(), services.OS, alwaysExplain: false);
            while (blockedVm.Inspecting) Pump();
            Shoot("operation-theatre-tool-blocked", new ToolWindow { DataContext = blockedVm }, 1180, 680);

            var bigVm = new ToolWindowViewModel(new BigStub(40000), services.OS, alwaysExplain: false);
            while (bigVm.Inspecting) Pump();
            Shoot("operation-theatre-tool-bigsweep", new ToolWindow { DataContext = bigVm }, 1180, 680);

            // Keep a tool window alive across the theme change as well: its
            // compact chrome and original stage layout must be restored in place.
            toolWindow = new ToolWindow
            {
                DataContext = new ToolWindowViewModel(path, services.OS, alwaysExplain: true),
            };
            toolWindow.Show();
            Pump();
            vm.Settings.SelectedTheme = ThemeCatalog.FindTheme("default");
            Shoot("operation-theatre-tool-restored-default", toolWindow, 660, 580);
            toolWindow = null;

            // Keep the same window alive: colors, selected-row ink and rounded
            // corners must restore when the picker leaves Operation Theatre.
            vm.SelectedNav = vm.NavItems.First(n => n.Name == "Developer");
            vm.Settings.SelectedTheme = ThemeCatalog.FindTheme("blueprint");
            Shoot("operation-theatre-restored-blueprint", main, 1180, 760, close: false);
            vm.Settings.IsDarkMode = true;
            vm.Settings.SelectedTheme = ThemeCatalog.FindTheme("harbor-night");
            Shoot("operation-theatre-restored-harbor-night", main, 1180, 760, close: false);
            vm.Settings.IsDarkMode = false;
            vm.Settings.SelectedTheme = ThemeCatalog.FindTheme("default");
            Shoot("operation-theatre-restored-default", main, 1180, 760);
            main = null;
        }
        finally
        {
            toolWindow?.Close();
            main?.Close();
            try { Directory.Delete(dataDir, recursive: true); } catch { }
            ThemeManager.ApplyTheme(ThemeCatalog.FindTheme("default"));
        }
    }

    static void DumpNativeMenu(AppServices services)
    {
        var vm = new MainWindowViewModel(services);
        var model = new AppMenuModel(vm, services.Tools, services.OS);
        var native = NativeMenuBridge.Build(model);

        Console.WriteLine("  native menu:");
        void Walk(Avalonia.Controls.NativeMenu menu, int depth)
        {
            foreach (var entry in menu.Items)
            {
                if (entry is Avalonia.Controls.NativeMenuItemSeparator)
                {
                    Console.WriteLine(new string(' ', 4 + depth * 2) + "---");
                    continue;
                }
                var item = (Avalonia.Controls.NativeMenuItem)entry;
                var gesture = item.Gesture != null ? "  [" + item.Gesture + "]" : "";
                var check = item.ToggleType != Avalonia.Controls.NativeMenuItemToggleType.None
                    ? (item.IsChecked ? " (on)" : " (off)") : "";
                Console.WriteLine(new string(' ', 4 + depth * 2) + item.Header + gesture + check);
                if (item.Menu != null) Walk(item.Menu, depth + 1);
            }
        }
        Walk(native, 0);
    }

    /// <summary>Lets the inspection tasks queued on the dispatcher finish.</summary>
    static void Pump()
    {
        for (var i = 0; i < 40; i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            // Headless has no render loop. Tick it while time advances so live
            // palette transitions settle before the frame is captured.
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Thread.Sleep(15);
        }
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    static void Shoot(string name, Window window, int width, int height, bool close = true)
    {
        window.Width = width;
        window.Height = height;
        if (!window.IsVisible) window.Show();
        Pump();

        var frame = window.CaptureRenderedFrame();
        var path = Path.Combine(OutDir, name + ".png");
        using (var stream = File.Create(path)) frame?.Save(stream);
        if (close) window.Close();

        Console.WriteLine($"  {name}.png");
    }

    /// <summary>A switch whose flip hangs, fails, or succeeds needing a reboot — for the card-state shots.</summary>
    sealed class CardStub : ITool, IHasState
    {
        readonly bool _hang, _fail;
        bool _on;

        public CardStub(string id, string name, bool hang = false, bool fail = false, bool reboot = false)
        {
            Id = id;
            Name = name;
            _hang = hang;
            _fail = fail;
            NeedsReboot = reboot;
        }

        public string Id { get; }
        public string Name { get; }
        public OSKind Platform => OSKind.Windows;
        public ToolCategory Category => ToolCategory.Gaming;
        public string Summary => "A switch on a card, caught in one of the states a flip can leave it in.";
        public string IconKey => "IconPlay";
        public string? Warning => null;
        public bool IsDestructive => false;
        public bool RequiresElevation => true;
        public bool NeedsReboot { get; }
        public CardInteraction Interaction => CardInteraction.Switch;
        public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[] { new("Step", "Detail") };
        public string? Effect(ToolState? state) => _on ? "Switch off: puts Windows back." : "Switch on: sets the values.";

        public Task<ToolState> ReadStateAsync(CancellationToken ct) =>
            Task.FromResult(_on ? new ToolState("On", StateTone.On) : new ToolState("Off", StateTone.Off));

        public Task<ToolPreview> InspectAsync(CancellationToken ct) =>
            Task.FromResult(new ToolPreview(new[] { new PreviewItem("value") }, "will flip"));

        public async Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
        {
            if (_hang) await Task.Delay(Timeout.Infinite, ct);
            if (_fail) return ToolResult.Failure("The setting did not change", "reg import exited with code 1.");
            _on = true;
            return ToolResult.Success("Done");
        }
    }

    /// <summary>A preview with tens of thousands of rows, to prove the list virtualizes.</summary>
    sealed class BigStub : ITool
    {
        readonly int _count;
        public BigStub(int count) => _count = count;

        public string Id => "stub.big";
        public OSKind Platform => OSKind.Windows;
        public ToolCategory Category => ToolCategory.Maintenance;
        public string Name => "Empty Temp Folder";
        public string Summary => "Delete what installers and applications left behind in your personal temp folder.";
        public string IconKey => "IconTrash";
        public string? Warning => "Deleted files do not go to the Recycle Bin. Close any installer that is mid-run first - its working files are in here.";
        public bool IsDestructive => true;
        public bool PicksItems => true;

        public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
        {
            new("Look in your personal temp folder", "That is %TEMP%."),
        };

        public Task<ToolPreview> InspectAsync(CancellationToken ct)
        {
            var items = Enumerable.Range(0, _count)
                .Select(i => new PreviewItem(
                    $"wct{i:X4}.tmp", @"C:\Users\you\AppData\Local\Temp\wct" + i.ToString("X4") + ".tmp", 105_472))
                .ToList();
            return Task.FromResult(new ToolPreview(items,
                items.Count.ToString("N0") + @" items · 2.2 GB to reclaim · C:\Users\you\AppData\Local\Temp\"));
        }

        public Task<ToolResult> RunAsync(
            ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
            Task.FromResult(ToolResult.Success("done"));
    }

    /// <summary>A run that stays in flight, so the progress readout can be shot.</summary>
    sealed class SlowStub : ITool
    {
        readonly SemaphoreSlim _gate = new(0);
        public void Release() => _gate.Release();

        public string Id => "stub.slow";
        public OSKind Platform => OSKind.Windows;
        public ToolCategory Category => ToolCategory.Maintenance;
        public string Name => "Empty Temp Folder";
        public string Summary => "Delete what installers and applications left behind in your personal temp folder.";
        public string IconKey => "IconTrash";
        public string? Warning => "Deleted files do not go to the Recycle Bin.";
        public bool IsDestructive => true;
        public bool PicksItems => true;

        public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
        {
            new("Look in your personal temp folder", "That is %TEMP%."),
        };

        public Task<ToolPreview> InspectAsync(CancellationToken ct) => Task.FromResult(
            new ToolPreview(
                Enumerable.Range(0, 200)
                    .Select(i => new PreviewItem("wct" + i.ToString("X4") + ".tmp",
                        "C:/Temp/wct" + i.ToString("X4") + ".tmp", 105_472))
                    .ToList(),
                "40,647 items to delete"));

        public async Task<ToolResult> RunAsync(
            ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null)
        {
            progress?.Report(new ToolProgress(16_284, 40_647, "wctA479.tmp"));
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            return ToolResult.Success("done");
        }
    }

    /// <summary>Stands in for a tool whose preview blocks, to shoot that state.</summary>
    /// <summary>A tool that scans instantly and returns a fixed result, for the report shot.</summary>
    sealed class ReportStub : ITool
    {
        readonly ToolResult _result;

        public ReportStub(string id, string name, string icon, ToolResult result)
        {
            Id = id;
            Name = name;
            IconKey = icon;
            _result = result;
        }

        public string Id { get; }
        public OSKind Platform => OSKind.Windows;
        public ToolCategory Category => ToolCategory.Maintenance;
        public string Name { get; }
        public string Summary => "";
        public string IconKey { get; }
        public string? Warning => null;
        public bool IsDestructive => true;
        public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[] { new("a", "b") };

        public Task<ToolPreview> InspectAsync(CancellationToken ct) =>
            Task.FromResult(new ToolPreview(new[] { new PreviewItem("x", "y", 1024) }, "Ready."));

        public Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
            Task.FromResult(_result);
    }

    /// <summary>A long title plus warning and elevation notices; never run.</summary>
    sealed class ElevatedStub : ITool
    {
        public string Id => "stub.elevated";
        public OSKind Platform => OSKind.Windows;
        public ToolCategory Category => ToolCategory.Maintenance;
        public string Name => "Clear Windows Update Download Cache and Restart Services";
        public string Summary => "Remove downloaded update files after temporarily stopping the services that own them.";
        public string IconKey => "IconDownload";
        public string? Warning => "Windows Update services are stopped for the cleanup and restarted afterward. Finish any update already in progress first.";
        public bool IsDestructive => true;
        public bool RequiresElevation => true;
        public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
        {
            new("Review the update download cache", "The preview lists only downloaded update payloads and their sizes."),
            new("Stop the services that hold these files", "The Review stage says administrator rights are required before Windows shows a prompt."),
            new("Remove the reviewed files and restart services", "Only the files shown in Review are passed to the run; personal files and settings stay in place."),
        };

        public Task<ToolPreview> InspectAsync(CancellationToken ct) => Task.FromResult(
            new ToolPreview(new[]
            {
                new PreviewItem("Downloaded update payload", @"C:\Windows\SoftwareDistribution\Download\payload", 734003200),
            }, "1 download location · 700 MB to reclaim"));

        public Task<ToolResult> RunAsync(
            ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
            throw new NotSupportedException("This screenshot stub must never run.");
    }

    sealed class BlockedStub : ITool
    {
        public string Id => "stub.blocked";
        public OSKind Platform => OSKind.Windows;
        public ToolCategory Category => ToolCategory.Network;
        public string Name => "Flush DNS Cache";
        public string Summary => "Discard remembered DNS lookups so names resolve fresh.";
        public string IconKey => "IconNetwork";
        public string? Warning => null;
        public bool IsDestructive => false;

        public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
        {
            new("Check for systemd-resolved", "osXos looks for resolvectl before it runs anything."),
        };

        public Task<ToolPreview> InspectAsync(CancellationToken ct) => Task.FromResult(
            ToolPreview.Blocked(
                "systemd-resolved does not appear to be in use — resolvectl is not installed. If this machine caches DNS at all it is doing so through something else (dnsmasq, nscd or unbound), each of which is cleared differently, so osXos will not guess."));

        public Task<ToolResult> RunAsync(
            ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
            throw new NotSupportedException();
    }
}
