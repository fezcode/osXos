namespace OsXos.Tools.Windows;

/// <summary>
/// Telemetry policies for the applications that read them machine-wide. Unlike
/// <see cref="OsXosTweaks"/>, every value here is under HKEY_LOCAL_MACHINE, so this
/// tweak asks for administrator rights — which is why it lives apart from them, and
/// is on <c>ElevationTests.MayElevate</c>. Windows' own telemetry is not here:
/// WinUtil's Telemetry switch already covers it.
/// </summary>
public static class TelemetryTweaks
{
    static TweakValue Machine(string key, string name, int value, string label) =>
        new(RegHive.LocalMachine, key, name, RegValueKind.DWord, value.ToString(), null, label);

    public static readonly RegistryTweak AppPolicies = new(
        Slug: "app-telemetry-policies",
        Category: ToolCategory.Privacy,
        Name: "Turn Off App Telemetry Policies",
        Summary: "Turn off telemetry in Visual Studio, Microsoft Edge, Google Chrome, Firefox and Thunderbird with each one's documented policy.",
        IconKey: "IconPrivacy",
        Values: new[]
        {
            Machine(@"SOFTWARE\Policies\Microsoft\VisualStudio\SQM", "OptIn", 0, "Visual Studio Customer Experience Improvement Program"),
            Machine(@"SOFTWARE\Policies\Microsoft\Edge", "DiagnosticData", 0, "Microsoft Edge diagnostic data"),
            Machine(@"SOFTWARE\Policies\Google\Chrome", "MetricsReportingEnabled", 0, "Google Chrome usage and crash reports"),
            Machine(@"SOFTWARE\Policies\Mozilla\Firefox", "DisableTelemetry", 1, "Firefox telemetry"),
            Machine(@"SOFTWARE\Policies\Mozilla\Thunderbird", "DisableTelemetry", 1, "Thunderbird telemetry"),
        },
        RestartsExplorer: false,
        AppliedText: "Visual Studio and the browsers send no telemetry.",
        RevertedText: "Visual Studio and the browsers follow their own telemetry settings again.",
        Steps: new ToolStep[]
        {
            new("What it covers",
                "Visual Studio's Customer Experience Improvement Program, Microsoft Edge's diagnostic data, Google Chrome's usage and crash reports, and Firefox's and Thunderbird's telemetry. An app that is not installed never reads its policy, so the values are harmless."),
            new("Set each app's own policy",
                @"One value per app under HKEY_LOCAL_MACHINE\SOFTWARE\Policies — the Group Policy setting each vendor documents. Browsers show ""managed by your organization"" while a policy is set: that is these policies speaking, not an employer."),
            new("Restart the apps",
                "Each app reads its policies when it starts, so restart a browser or Visual Studio that is open."),
            new("Administrator rights, and undo by running again",
                "The values are machine-wide, so Windows asks for administrator rights once, for the one reg import shown on Review. Running it again removes every value, which is each app's default."),
        })
    {
        AppliedLabel = "Telemetry off",
        NotAppliedLabel = "Telemetry on",
    };

    public static IReadOnlyList<RegistryTweak> All => new[] { AppPolicies };
}
