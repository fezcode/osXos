namespace OsXos.Tools.Sweeps;

/// <summary>
/// The web caches desktop apps keep: game launchers, which are browsers wearing a
/// store front, and the Electron chat and music apps. Only the folders Chromium
/// names as caches — Cache, Code Cache, GPUCache — and the documented streaming
/// cache of Spotify, never settings, logins or message history.
/// </summary>
public static class AppCaches
{
    static readonly string[] Electron = { "Cache", "Code Cache", "GPUCache" };

    static IEnumerable<Location> ElectronCaches(string product, string dataDir) =>
        Electron.Select(c => new Location(product, c.ToLowerInvariant(), Path.Combine(dataDir, c)));

    /// <summary>Steam, Epic Games and Battle.net's built-in browser caches (Windows).</summary>
    public static LocationJob GameLaunchers => new(
        Slug: "launcher-caches",
        Platform: OSKind.Windows,
        Category: ToolCategory.Gaming,
        Name: "Clear Game Launcher Caches",
        Summary: "Delete the web caches Steam, the Epic Games Launcher and Battle.net keep for their store pages — never games, saves or logins.",
        IconKey: "IconPlay",
        Warning:
            "Close the launchers first — a running one holds its cache open and those files are skipped. " +
            "You stay signed in, and no game, download or save is touched. Store pages load a little slower the first time afterwards.",
        Steps: new ToolStep[]
        {
            new("Launchers are browsers",
                "The Steam client, the Epic Games Launcher and Battle.net draw their store, library and friends pages with an embedded Chromium browser, and each keeps a web cache that grows with every page. A corrupt one is the usual cause of a blank or endlessly loading store page."),
            new("Take only the web caches",
                @"Steam's htmlcache under %LOCALAPPDATA%\Steam, the Epic Games Launcher's webcache folders under %LOCALAPPDATA%\EpicGamesLauncher\Saved, and Battle.net's BrowserCaches under %LOCALAPPDATA%\Battle.net."),
            new("Leave everything that is yours",
                "Installed games, downloads, cloud saves, screenshots and your login live elsewhere and are not in the map this tool works from. The cache folders themselves stay, emptied, for the launchers to refill."),
            new("Delete, and let the launcher rebuild",
                "Files a running launcher holds open are skipped, counted and named afterwards."),
        },
        Map: p => new Location[]
        {
            new("Steam", "web cache", Path.Combine(p.AppCache, "Steam", "htmlcache")) { ContentsOnly = true },
            new("Epic Games Launcher", "web caches", Path.Combine(p.AppCache, "EpicGamesLauncher", "Saved", "webcache*")) { IsPattern = true },
            new("Battle.net", "web caches", Path.Combine(p.AppCache, "Battle.net", "BrowserCaches")) { ContentsOnly = true },
        },
        NothingFound: "Nothing to clear — none of Steam, the Epic Games Launcher or Battle.net has a web cache on this machine.",
        Afterwards: "Launchers rebuild their caches as you browse their store pages.");

    /// <summary>Discord, Slack, Microsoft Teams (classic) and Spotify's caches.</summary>
    public static LocationJob ChatApps(OSKind os) => new(
        Slug: "chat-app-caches",
        Platform: os,
        Category: ToolCategory.Maintenance,
        Name: "Clear Chat & Music App Caches",
        Summary: "Delete the caches Discord, Slack, classic Teams and Spotify build up — never messages, settings or logins.",
        IconKey: "IconTrash",
        Warning:
            "Quit the apps first, including from the tray or menu bar — a running one holds its cache open and those files are skipped. " +
            "You stay signed in. Spotify re-downloads songs it had cached, and offline downloads are not touched.",
        Steps: new ToolStep[]
        {
            new("Chat apps are browsers too",
                "Discord, Slack and classic Microsoft Teams are Electron apps: each keeps Chromium's HTTP cache, compiled-code cache and GPU cache beside its settings, and they grow to gigabytes of images, emoji and attachments you have already seen."),
            new("Take only the caches",
                "For each app, the Cache, Code Cache and GPUCache folders, and nothing else in its data folder. For Spotify, its streaming cache — the folder its own Settings → Storage → Clear cache button empties."),
            new("Leave everything that is yours",
                "Messages live on the apps' servers; settings, logins, local storage and Spotify's offline downloads sit in other folders and are not in the map this tool works from."),
            new("Delete, and let the apps rebuild",
                "Files a running app holds open are skipped, counted and named afterwards. Images and songs load fresh the first time you see or play them again."),
        },
        Map: p => Map(os, p),
        NothingFound: "Nothing to clear — none of Discord, Slack, classic Teams or Spotify has a cache on this machine.",
        Afterwards: "You are still signed in everywhere. Images and songs load fresh the first time.");

    static IReadOnlyList<Location> Map(OSKind os, ProfileRoots p)
    {
        // Electron keeps its data under the roaming/config root on all three systems.
        var data = p.AppSupport;
        var list = new List<Location>();
        list.AddRange(ElectronCaches("Discord", Path.Combine(data, "discord")));
        list.AddRange(ElectronCaches("Slack", Path.Combine(data, "Slack")));
        if (os != OSKind.Linux)
            list.AddRange(ElectronCaches("Teams (classic)", Path.Combine(data, "Microsoft", "Teams")));

        list.Add(os switch
        {
            OSKind.Windows => new Location("Spotify", "streaming cache", Path.Combine(p.AppCache, "Spotify", "Data")) { ContentsOnly = true },
            OSKind.MacOS => new Location("Spotify", "streaming cache", Path.Combine(p.AppCache, "com.spotify.client", "Data")) { ContentsOnly = true },
            _ => new Location("Spotify", "streaming cache", Path.Combine(p.AppCache, "spotify", "Data")) { ContentsOnly = true },
        });
        return list;
    }
}
