using OsXos.Tools;
using OsXos.Tools.Windows;
using Xunit;

namespace OsXos.Tests;

public class WindowsReportsTests
{
    const string DriverCsv =
        "\"Module Name\",\"Display Name\",\"Description\",\"Driver Type\",\"Start Mode\",\"State\",\"Status\",\"Accept Stop\",\"Accept Pause\",\"Paged Pool(bytes)\",\"Code(bytes)\",\"BSS(bytes)\",\"Link Date\",\"Path\",\"Init(bytes)\"\r\n" +
        "\"3ware\",\"3ware\",\"3ware\",\"Kernel \",\"Manual\",\"Stopped\",\"OK\",\"FALSE\",\"FALSE\",\"0\",\"81,920\",\"0\",\"\",\"C:\\WINDOWS\\system32\\drivers\\3ware.sys\",\"4,096\"\r\n" +
        "\"ACPI\",\"Microsoft ACPI Driver\",\"Microsoft ACPI Driver\",\"Kernel \",\"Boot\",\"Running\",\"OK\",\"TRUE\",\"FALSE\",\"184,320\",\"466,944\",\"0\",\"\",\"C:\\WINDOWS\\system32\\drivers\\ACPI.sys\",\"24,576\"\r\n" +
        "\"Ntfs\",\"NTFS, the \"\"file system\"\"\",\"Ntfs\",\"File System \",\"Manual\",\"Running\",\"OK\",\"TRUE\",\"FALSE\",\"0\",\"0\",\"0\",\"\",\"C:\\WINDOWS\\system32\\drivers\\Ntfs.sys\",\"0\"\r\n";

    [Fact]
    public void Drivers_are_grouped_by_state_and_named_with_their_file()
    {
        var report = WindowsReports.Drivers(DriverCsv)!;

        Assert.Equal(new[] { "Running · 2", "Microsoft ACPI Driver", "NTFS, the \"file system\"", "Stopped · 1", "3ware" },
            report.Items.Select(i => i.Label));
        Assert.Equal(PreviewKind.Heading, report.Items[0].Kind);
        Assert.Equal(@"ACPI · Kernel · Boot · C:\WINDOWS\system32\drivers\ACPI.sys", report.Items[1].Detail);
        Assert.StartsWith("3 drivers: 2 running, 1 stopped.", report.Summary);
    }

    [Theory]
    [InlineData("Module 1\nModule 2")]
    [InlineData("")]
    public void Output_that_is_not_the_expected_table_is_left_to_be_shown_as_it_came(string text)
    {
        Assert.Null(WindowsReports.Drivers(text));
        Assert.Null(WindowsReports.Connections(text));
        Assert.Null(WindowsReports.SleepStates(text));
        Assert.Null(WindowsReports.NetworkConfiguration(text));
    }

    // German Windows: the heading and the state column are translated, the shape is not.
    const string Netstat = """

        Aktive Verbindungen

          Proto  Lokale Adresse         Remoteadresse          Status           PID
          TCP    0.0.0.0:445            0.0.0.0:0              ABHÖREN         4
          TCP    [::]:445               [::]:0                 ABHÖREN         4
          TCP    127.0.0.1:5354         0.0.0.0:0              ABHÖREN         900
          TCP    192.168.1.8:52311      142.250.1.1:443        HERGESTELLT     1234
          UDP    0.0.0.0:5353           *:*                                    1234
          UDP    [::1]:1900             *:*                                    900
        """;

    [Fact]
    public void Connections_name_the_program_and_separate_network_listeners_from_local_ones()
    {
        var report = WindowsReports.Connections(Netstat,
            pid => pid switch { 4 => "System", 1234 => "chrome", _ => null })!;

        Assert.Equal(new[]
        {
            "Listening for the network · 2", "chrome", "System",
            "Listening for this PC only · 2", "Process 900", "Process 900",
            "Open connections · 1", "chrome",
        }, report.Items.Select(i => i.Label));

        var smb = report.Items[2];
        Assert.Equal("TCP 445", smb.Value);
        Assert.Equal("PID 4 · on 0.0.0.0, [::]", smb.Detail);

        var open = report.Items[^1];
        Assert.Equal("142.250.1.1:443", open.Value);
        Assert.Contains("HERGESTELLT", open.Detail);

        Assert.StartsWith("2 ports listening for the network from 2 programs, 2 for this PC only, 1 open connection.", report.Summary);
    }

    const string Sleep =
        "The following sleep states are available on this system:\r\n" +
        "    Standby (S3)\r\n" +
        "    Hibernate\r\n" +
        "\r\n" +
        "The following sleep states are not available on this system:\r\n" +
        "    Standby (S1)\r\n" +
        "\tThe system firmware does not support this standby state.\r\n" +
        "\r\n" +
        "    Hybrid Sleep\r\n" +
        "\tThe hypervisor does not support this standby state.\r\n";

    [Fact]
    public void Sleep_states_carry_their_reason_and_the_summary_names_the_available_ones()
    {
        var report = WindowsReports.SleepStates(Sleep)!;

        Assert.Equal(new[]
        {
            "The following sleep states are available on this system", "Standby (S3)", "Hibernate",
            "The following sleep states are not available on this system", "Standby (S1)", "Hybrid Sleep",
        }, report.Items.Select(i => i.Label));
        Assert.Null(report.Items[1].Detail);
        Assert.Equal("The hypervisor does not support this standby state.", report.Items[^1].Detail);
        Assert.Equal("The following sleep states are available on this system: Standby (S3), Hibernate.", report.Summary);
    }

    const string IpConfig = """

        Windows IP Configuration

           Host Name . . . . . . . . . . . . : DESKTOP
           Primary Dns Suffix  . . . . . . . : 

        Wireless LAN adapter Wi-Fi:

           Media State . . . . . . . . . . . : Media disconnected
           Physical Address. . . . . . . . . : 68-54-5A-DC-57-30

        Ethernet adapter Ethernet:

           Connection-specific DNS Suffix  . : 
           Link-local IPv6 Address . . . . . : fe80::9e5c:546:9de2:19b8%20(Preferred) 
           IPv4 Address. . . . . . . . . . . : 192.168.1.8(Preferred) 
           Subnet Mask . . . . . . . . . . . : 255.255.255.0
           DNS Servers . . . . . . . . . . . : fe80::1%20
                                               1.1.1.1
                                                 DoH: https://cloudflare-dns.com/dns-query
        """;

    [Fact]
    public void Network_configuration_puts_connected_adapters_first_and_drops_empty_values()
    {
        var report = WindowsReports.NetworkConfiguration(IpConfig)!;

        Assert.Equal(new[]
        {
            "Ethernet adapter Ethernet · 192.168.1.8",
            "Link-local IPv6 Address", "IPv4 Address", "Subnet Mask", "DNS Servers",
            "Windows IP Configuration", "Host Name",
            "Wireless LAN adapter Wi-Fi", "Media State", "Physical Address",
        }, report.Items.Select(i => i.Label));

        Assert.Equal("fe80::9e5c:546:9de2:19b8%20(Preferred)", report.Items[1].Detail);
        Assert.Equal("fe80::1%20, 1.1.1.1, DoH: https://cloudflare-dns.com/dns-query", report.Items[4].Detail);
        Assert.Equal(PreviewKind.Fact, report.Items[1].Kind);
        Assert.StartsWith("1 of 2 adapters has an address: Ethernet adapter Ethernet (192.168.1.8).", report.Summary);
    }
}
