namespace OsXos.Tools.Windows;

/// <summary>
/// Which option of a picker the machine is on now. <paramref name="SelectedId"/> is
/// null when it matches none of them, and <paramref name="Label"/> then reads "Custom".
/// </summary>
public sealed record PickerState(string? SelectedId, string Label, string? Detail = null);

/// <summary>
/// Read-only state for the DNS and Windows Update pickers: registry reads only, so a
/// card can ask cheaply and without administrator rights.
/// </summary>
public static class PickerStates
{
    /// <summary>Each provider's primary IPv4 server, as WinUtil's DNS entries set them.</summary>
    static readonly (string Id, string Label, string Primary)[] Providers =
    {
        ("windows.winutil-dns-google", "Google", "8.8.8.8"),
        ("windows.winutil-dns-cloudflare", "Cloudflare", "1.1.1.1"),
        ("windows.winutil-dns-cloudflare-malware", "Cloudflare (malware)", "1.1.1.2"),
        ("windows.winutil-dns-cloudflare-malware-adult", "Cloudflare (malware + adult)", "1.1.1.3"),
        ("windows.winutil-dns-open-dns", "OpenDNS", "208.67.222.222"),
        ("windows.winutil-dns-quad9", "Quad9", "9.9.9.9"),
        ("windows.winutil-dns-adguard-ads-trackers", "AdGuard", "94.140.14.14"),
        ("windows.winutil-dns-adguard-ads-trackers-malware-adult", "AdGuard (family)", "94.140.14.15"),
    };

    const string Dhcp = "windows.winutil-dns-dhcp";

    static string[] Servers(object? value) => (value as string ?? "")
        .Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static Task<PickerState> Dns(IRegistryAccess registry, CancellationToken ct)
    {
        var adapters = NetworkInterfaces.WithAddress(registry)
            .Select(i => (i.Address, Servers: Servers(registry.GetValue(RegHive.LocalMachine, NetworkInterfaces.Key + "\\" + i.Guid, "NameServer"))))
            .ToList();

        if (adapters.Count == 0)
            return Task.FromResult(new PickerState(null, "No network", "No network adapter has an address yet."));

        if (adapters.All(a => a.Servers.Length == 0))
            return Task.FromResult(new PickerState(Dhcp, "Automatic", "Every adapter uses the DNS servers its network hands out."));

        var primaries = adapters.Select(a => a.Servers.FirstOrDefault() ?? "").Distinct().ToList();
        var detail = string.Join("; ", adapters.Select(a => $"{a.Address}: {(a.Servers.Length == 0 ? "automatic" : string.Join(", ", a.Servers))}"));

        if (primaries.Count == 1 && Providers.FirstOrDefault(p => p.Primary == primaries[0]) is { Id: not null } match)
            return Task.FromResult(new PickerState(match.Id, match.Label, detail));

        return Task.FromResult(new PickerState(null, "Custom", detail));
    }

    const string AU = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
    const string Drivers = @"SOFTWARE\Policies\Microsoft\Windows\DriverSearching";

    public static Task<PickerState> WindowsUpdate(IRegistryAccess registry, CancellationToken ct)
    {
        var noAuto = registry.GetValue(RegHive.LocalMachine, AU, "NoAutoUpdate");
        var auOptions = registry.GetValue(RegHive.LocalMachine, AU, "AUOptions");
        var noDrivers = registry.GetValue(RegHive.LocalMachine, Drivers, "DontSearchWindowsUpdate");

        if (noAuto is 1)
            return Task.FromResult(new PickerState("windows.winutil-updates-disable", "Disabled", "Automatic updates are turned off by policy."));
        // WinUtil's Security Only script removes NoAutoUpdate, sets AUOptions = 3 and turns
        // driver updates off; that combination is its own, not "something else".
        if (noAuto is null && noDrivers is 1 && auOptions is null or 3)
            return Task.FromResult(new PickerState("windows.winutil-updates-security", "Security only", "Driver updates through Windows Update are off."));
        if (noAuto is not null || auOptions is not null)
            return Task.FromResult(new PickerState(null, "Custom",
                $"Windows Update policy is set by something else (NoAutoUpdate = {noAuto ?? "not set"}, AUOptions = {auOptions ?? "not set"})."));
        if (noDrivers is 1)
            return Task.FromResult(new PickerState("windows.winutil-updates-security", "Security only", "Driver updates through Windows Update are off."));
        return Task.FromResult(new PickerState("windows.winutil-updates-default", "Default", "No Windows Update policy is set."));
    }
}
