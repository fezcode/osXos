namespace OsXos.Tools.Windows;

/// <summary>The TCP/IP interfaces Windows has an address for — the ones a network setting can matter on.</summary>
public static class NetworkInterfaces
{
    public const string Key = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    /// <summary>
    /// Interfaces with a static or DHCP address. An adapter that has never connected
    /// has neither, and its settings say nothing about this machine's network.
    /// </summary>
    public static IReadOnlyList<(string Guid, string Address)> WithAddress(IRegistryAccess registry)
    {
        var found = new List<(string, string)>();
        foreach (var guid in registry.SubKeyNames(RegHive.LocalMachine, Key))
        {
            var key = Key + "\\" + guid;
            var address = Usable(registry.GetValue(RegHive.LocalMachine, key, "DhcpIPAddress"))
                       ?? Usable(registry.GetValue(RegHive.LocalMachine, key, "IPAddress"));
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
}
