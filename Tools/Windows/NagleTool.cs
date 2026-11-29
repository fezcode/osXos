namespace OsXos.Tools.Windows;

/// <summary>
/// Nagle's algorithm off, the way gaming guides do it: TcpAckFrequency and
/// TCPNoDelay set to 1 on every network interface that has an address. The values
/// live under each interface's own key, so the set of values is only known by
/// looking — this tool finds the interfaces on Review and hands the rest to the
/// ordinary <see cref="RegistryTweakTool"/> engine, which writes, reads back and
/// undoes exactly as every other tweak does.
/// </summary>
public sealed class NagleTool : ITool, IHasState
{
    public const string InterfacesKey = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    readonly IRegistryAccess _registry;
    readonly Func<RegistryTweak, RegistryTweakTool> _engine;
    RegistryTweakTool? _inspected;

    public NagleTool(IRegistryAccess registry, IUserRegistry broadcast, IShellController shell,
        IProcessRunner runner, IElevationService elevation)
        : this(registry, t => new RegistryTweakTool(t, registry, broadcast, shell, runner, elevation)) { }

    public NagleTool(IRegistryAccess registry, Func<RegistryTweak, RegistryTweakTool> engine)
    {
        _registry = registry;
        _engine = engine;
    }

    public string Id => "windows.nagle-off";
    public OSKind Platform => OSKind.Windows;
    public ToolCategory Category => ToolCategory.Gaming;
    public string Name => CardNames.Switches[Id].Name;

    public string? Effect(ToolState? state) => state?.Tone == StateTone.On
        ? CardTags.Line(false, "Small TCP packets are sent and acknowledged immediately.")
        : CardTags.Line(true, "TCP batches small packets again.");
    public bool NeedsReboot => true;
    public string Summary => "Send small TCP packets immediately instead of batching them, on every connected network interface.";
    public string IconKey => "IconNetwork";
    public bool IsDestructive => false;
    public bool RequiresElevation => true;
    public string? Warning => "Takes effect for new connections after a restart. Most games use UDP, which Nagle never touched — this helps the ones that use TCP.";

    public IReadOnlyList<ToolStep> Steps { get; } = new ToolStep[]
    {
        new("What Nagle's algorithm does",
            "TCP normally waits a moment to batch small packets together, and waits to acknowledge what it receives. That saves bandwidth, and adds up to a few hundred milliseconds of delay to games and apps that send many tiny TCP messages."),
        new("Find your network interfaces",
            @"Every interface Windows has an address for, under HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces. Review lists each one by its address."),
        new("Set two values on each",
            "TcpAckFrequency = 1, so every packet is acknowledged at once, and TCPNoDelay = 1. Windows honours TcpAckFrequency; TCPNoDelay is kept because some network stacks and drivers read it. A game that already sets TCP_NODELAY on its own sockets — many do — gains nothing."),
        new("Administrator rights, and undo by running again",
            "The interfaces are machine-wide, so Windows asks for administrator rights once, for the one reg import osXos shows on Review. Running the tool again removes both values from every interface, which is Windows' default."),
    };

    /// <summary>
    /// Interfaces with a static or DHCP address. An adapter that has never connected
    /// has neither, and setting values there would only clutter its key.
    /// </summary>
    public IReadOnlyList<(string Guid, string Address)> Interfaces()
    {
        var found = new List<(string, string)>();
        foreach (var guid in _registry.SubKeyNames(RegHive.LocalMachine, InterfacesKey))
        {
            var key = InterfacesKey + "\\" + guid;
            var address = Usable(_registry.GetValue(RegHive.LocalMachine, key, "DhcpIPAddress"))
                       ?? Usable(_registry.GetValue(RegHive.LocalMachine, key, "IPAddress"));
            if (address is not null) found.Add((guid, address));
        }
        return found;
    }

    static string? Usable(object? value)
    {
        var text = value switch
        {
            string s => s,
            string[] many => many.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && a != "0.0.0.0"),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(text) || text == "0.0.0.0" ? null : text;
    }

    RegistryTweak Tweak(IReadOnlyList<(string Guid, string Address)> interfaces) => new(
        Slug: "nagle-off",
        Category: Category,
        Name: Name,
        Summary: Summary,
        IconKey: IconKey,
        Values: interfaces.SelectMany(i => new[]
        {
            new TweakValue(RegHive.LocalMachine, InterfacesKey + "\\" + i.Guid, "TcpAckFrequency", RegValueKind.DWord, "1", null,
                $"{i.Address} · acknowledge every packet"),
            new TweakValue(RegHive.LocalMachine, InterfacesKey + "\\" + i.Guid, "TCPNoDelay", RegValueKind.DWord, "1", null,
                $"{i.Address} · send without batching"),
        }).ToList(),
        RestartsExplorer: false,
        AppliedText: "small TCP packets are sent and acknowledged immediately.",
        RevertedText: "TCP batches small packets again.",
        Steps: Steps)
    {
        NeedsRestart = true,
        AppliedLabel = "Nagle off",
        NotAppliedLabel = "Nagle on",
    };

    public async Task<ToolState> ReadStateAsync(CancellationToken ct)
    {
        var interfaces = Interfaces();
        if (interfaces.Count == 0)
            return new ToolState("No network", StateTone.Unavailable, "No network interface has an address yet.");
        return await _engine(Tweak(interfaces)).ReadStateAsync(ct).ConfigureAwait(false);
    }

    public async Task<ToolPreview> InspectAsync(CancellationToken ct)
    {
        var interfaces = Interfaces();
        if (interfaces.Count == 0)
        {
            _inspected = null;
            return ToolPreview.Blocked("No network interface has an address yet. Connect to a network first, then run this again.");
        }

        // Run acts on the interfaces Review listed, never a fresh look.
        _inspected = _engine(Tweak(interfaces));
        return await _inspected.InspectAsync(ct).ConfigureAwait(false);
    }

    public Task<ToolResult> RunAsync(ToolPreview preview, CancellationToken ct, IProgress<ToolProgress>? progress = null) =>
        _inspected is { } engine && preview.CanRun
            ? engine.RunAsync(preview, ct, progress)
            : Task.FromResult(ToolResult.Failure("Nothing to change", preview.Blocker ?? "Inspect first."));
}
