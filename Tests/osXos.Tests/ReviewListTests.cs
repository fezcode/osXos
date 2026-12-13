using OsXos.Tools;
using OsXos.Tools.Windows;
using OsXos.ViewModels;
using Xunit;

namespace OsXos.Tests;

public class ReviewListTests
{
    static ToolPreview Caches() => new(new PreviewItem[]
    {
        new("npm cache", @"C:\u\npm-cache", 1024 * 1024),
        new("NuGet packages", @"C:\u\.nuget", 3 * 1024 * 1024),
        new("Gradle cache", @"C:\u\.gradle", 4 * 1024 * 1024),
    }, "3 locations, 8 MB.");

    [Fact]
    public void Everything_is_ticked_to_begin_with_and_the_tools_own_summary_stands()
    {
        var list = new ReviewList(Caches(), picks: true);

        Assert.True(list.Picks);
        Assert.All(list.Visible(""), r => Assert.True(r.CanPick && r.IsChecked));
        Assert.Equal(3, list.Selected().Count);
        Assert.Equal("3 locations, 8 MB.", list.Summary);
    }

    [Fact]
    public void An_unticked_row_is_not_handed_to_the_run_and_the_summary_says_what_is_left()
    {
        var list = new ReviewList(Caches(), picks: true);
        var changes = 0;
        list.Changed += () => changes++;

        list.Visible("")[1].IsChecked = false;

        Assert.Equal(new[] { "npm cache", "Gradle cache" }, list.Selected().Select(i => i.Label));
        Assert.Equal("2 of 3 ticked — 5 MB. Unticked rows are left exactly as they are.", list.Summary);
        Assert.Equal(1, changes);
        Assert.True(list.AnythingToRun);
    }

    [Fact]
    public void None_then_one_runs_one_and_nothing_ticked_cannot_run()
    {
        var list = new ReviewList(Caches(), picks: true);
        var changes = 0;
        list.Changed += () => changes++;

        list.SetAll(list.Visible(""), false);
        Assert.Equal(1, changes);
        Assert.False(list.AnythingToRun);
        Assert.Empty(list.Selected());

        list.Visible("")[2].IsChecked = true;
        Assert.Equal("Gradle cache", Assert.Single(list.Selected()).Label);
    }

    [Fact]
    public void All_and_None_reach_only_the_rows_the_filter_shows()
    {
        var list = new ReviewList(Caches(), picks: true);

        list.SetAll(list.Visible("nuget"), false);

        Assert.Equal(new[] { "npm cache", "Gradle cache" }, list.Selected().Select(i => i.Label));
    }

    [Fact]
    public void A_tool_that_does_not_pick_has_no_boxes_and_runs_everything()
    {
        var list = new ReviewList(Caches(), picks: false);

        Assert.False(list.Picks);
        Assert.All(list.Visible(""), r => Assert.False(r.CanPick));
        list.SetAll(list.Visible(""), false);
        Assert.True(list.AnythingToRun);
    }

    static ReviewList Report() => new(new ToolPreview(new[]
    {
        PreviewItem.Heading("Ethernet adapter Ethernet"),
        PreviewItem.Fact("IPv4 Address", "192.168.1.8"),
        PreviewItem.Fact("DNS Servers", "1.1.1.1"),
        PreviewItem.Heading("Wireless LAN adapter Wi-Fi"),
        PreviewItem.Fact("Media State", "Media disconnected"),
    }, "1 of 2 adapters has an address."), picks: false);

    [Fact]
    public void A_filter_keeps_the_heading_of_whatever_it_finds()
    {
        Assert.Equal(new[] { "Ethernet adapter Ethernet", "DNS Servers" },
            Report().Visible("1.1.1").Select(r => r.Label));
    }

    [Fact]
    public void A_filter_that_matches_a_heading_keeps_its_whole_section()
    {
        Assert.Equal(new[] { "Wireless LAN adapter Wi-Fi", "Media State" },
            Report().Visible("  wi-fi ").Select(r => r.Label));
    }

    [Fact]
    public void Report_rows_are_short_and_found_items_are_tall()
    {
        Assert.Equal(26, Report().RowHeight);
        Assert.Equal(38, new ReviewList(Caches(), true).RowHeight);
    }

    [Fact]
    public void The_copied_report_reads_as_headed_text()
    {
        Assert.Equal(
            "\nEthernet adapter Ethernet\n  IPv4 Address: 192.168.1.8\n  DNS Servers: 1.1.1.1\n\nWireless LAN adapter Wi-Fi\n  Media State: Media disconnected",
            Report().Text());
    }

    /// <summary>
    /// The tools that let rows be unticked. Each must delete exactly the rows it is
    /// handed: one that also runs a fixed command, or lists rows it does not act on,
    /// does not belong here.
    /// </summary>
    [Fact]
    public void Only_the_plain_sweeps_let_rows_be_unticked()
    {
        var runner = new FakeRunner();
        var picking = TestCatalog.Windows(runner).Concat(ToolCatalog.MacOS(runner)).Concat(ToolCatalog.Linux(runner))
            .Where(t => t.PicksItems).ToList();

        Assert.All(picking, t => Assert.True(t.IsDestructive && !t.IsReadOnly && !t.RequiresElevation, t.Id));
        Assert.All(picking, t => Assert.True(
            t is LocationCleanupTool or OsXos.Tools.Ai.AiCleanupTool or TempFolderTool or IconCacheTool or RecentItemsTool
                or OsXos.Tools.Linux.ThumbnailCacheTool or OsXos.Tools.Linux.UserCacheTool or OsXos.Tools.MacOS.UserCachesTool, t.Id));
        Assert.Contains(picking, t => t is TempFolderTool);
    }

    [Fact]
    public async Task Running_with_one_row_unticked_leaves_that_file_on_disk()
    {
        var dir = Directory.CreateTempSubdirectory("osxos-pick").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "keep.tmp"), "keep");
            File.WriteAllText(Path.Combine(dir, "drop.tmp"), "drop");

            var tool = new TempFolderTool(dir);
            var preview = await tool.InspectAsync(default);
            var list = new ReviewList(preview, tool.PicksItems);
            list.Visible("keep.tmp").Single().IsChecked = false;

            var result = await tool.RunAsync(preview with { Items = list.Selected() }, default);

            Assert.True(result.Ok);
            Assert.True(File.Exists(Path.Combine(dir, "keep.tmp")));
            Assert.False(File.Exists(Path.Combine(dir, "drop.tmp")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
