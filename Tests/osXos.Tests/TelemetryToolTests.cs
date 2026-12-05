using OsXos.Tools;
using OsXos.Tools.Windows;
using Xunit;

namespace OsXos.Tests;

/// <summary>
/// Toggle Developer Tool Telemetry (environment variables through the registry-tweak
/// engine) and Toggle VS Code &amp; Editor Telemetry (one line of settings.json).
/// Nothing real is touched: the registry is in memory, the editors' settings live in
/// a temporary folder.
/// </summary>
public class TelemetryToolTests
{
    // ------------------------------------------------- developer tools --

    [Fact]
    public void Developer_telemetry_is_per_user_strings_in_the_environment_key()
    {
        var t = OsXosTweaks.DeveloperTelemetry;
        Assert.False(t.MachineWide);
        Assert.Equal("Environment", t.Broadcast);
        Assert.All(t.Values, v =>
        {
            Assert.Equal(RegHive.CurrentUser, v.Hive);
            Assert.Equal(OsXosTweaks.EnvironmentKey, v.KeyPath);
            Assert.Equal(RegValueKind.String, v.Kind);
            Assert.Null(v.Original);
        });
        Assert.Contains(t.Values, v => v.Name == "GH_TELEMETRY" && v.Value == "false");
        Assert.Contains(t.Values, v => v.Name == "DOTNET_CLI_TELEMETRY_OPTOUT");
        Assert.Contains(t.Values, v => v.Name == "DO_NOT_TRACK");
        Assert.Equal(t.Values.Count, t.Values.Select(v => v.Name).Distinct().Count());
    }

    [Fact]
    public void Developer_telemetry_reg_file_writes_strings_and_removes_them_on_undo()
    {
        var values = OsXosTweaks.DeveloperTelemetry.Values;
        var on = RegistryTweakTool.RegFile(values.Select(v => (v, (string?)v.Value)));
        Assert.Contains(@"[HKEY_CURRENT_USER\Environment]", on);
        Assert.Contains("\"GH_TELEMETRY\"=\"false\"", on);
        var off = RegistryTweakTool.RegFile(values.Select(v => (v, v.Original)));
        Assert.Contains("\"GH_TELEMETRY\"=-", off);
    }

    [Fact]
    public void Other_tweaks_still_broadcast_policy()
    {
        Assert.All(OsXosTweaks.All.Where(t => t != OsXosTweaks.DeveloperTelemetry), t => Assert.Equal("Policy", t.Broadcast));
    }

    [Fact]
    public void Developer_telemetry_is_a_switch_in_the_catalogue()
    {
        var tool = TestCatalog.Windows().Single(t => t.Id == "windows.dev-telemetry");
        Assert.Equal(CardInteraction.Switch, tool.Interaction);
        Assert.False(tool.RequiresElevation);
        Assert.Equal("Toggle Developer Tool Telemetry", tool.Name);
    }

    // ------------------------------------------------------- editors --

    [Theory]
    [InlineData("{\n    \"a\": 1\n}", "{\n    \"telemetry.telemetryLevel\": \"off\",\n    \"a\": 1\n}")]
    [InlineData("{}", "{\n    \"telemetry.telemetryLevel\": \"off\"\n}")]
    [InlineData("", "{\n    \"telemetry.telemetryLevel\": \"off\"\n}\n")]
    [InlineData("{\n  // keep me\n  \"telemetry.telemetryLevel\": \"all\", \"b\": 2\n}", "{\n  // keep me\n  \"telemetry.telemetryLevel\": \"off\", \"b\": 2\n}")]
    public void WithLevel_writes_only_the_one_line(string before, string after) =>
        Assert.Equal(after, EditorTelemetryTool.WithLevel(before, "off"));

    [Fact]
    public void Level_reads_the_value_or_null()
    {
        Assert.Equal("error", EditorTelemetryTool.Level("{ \"telemetry.telemetryLevel\" : \"error\" }"));
        Assert.Null(EditorTelemetryTool.Level("{ \"redhat.telemetry.enabled\": false }"));
    }

    static (EditorTelemetryTool Tool, string Code, string Cursor) Editors(string? codeText, string? cursorText)
    {
        var root = Path.Combine(Path.GetTempPath(), "osxos-editor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var code = Path.Combine(root, "code-settings.json");
        var cursor = Path.Combine(root, "cursor-settings.json");
        if (codeText is not null) File.WriteAllText(code, codeText);
        if (cursorText is not null) File.WriteAllText(cursor, cursorText);
        return (new EditorTelemetryTool(() => new[] { ("VS Code", code), ("Cursor", cursor) }), code, cursor);
    }

    [Fact]
    public async Task Editors_turn_off_then_back_to_default()
    {
        var (tool, code, cursor) = Editors("{\n  // mine\n  \"editor.fontSize\": 14\n}", null);
        Assert.Equal(StateTone.On, (await tool.ReadStateAsync(default)).Tone);

        var result = await tool.RunAsync(await tool.InspectAsync(default), default);
        Assert.True(result.Ok, string.Join("\n", result.Lines));
        Assert.Equal("off", EditorTelemetryTool.Level(File.ReadAllText(code)));
        Assert.Contains("// mine", File.ReadAllText(code));
        Assert.Equal("off", EditorTelemetryTool.Level(File.ReadAllText(cursor)));
        Assert.Equal(StateTone.Off, (await tool.ReadStateAsync(default)).Tone);

        var undo = await tool.RunAsync(await tool.InspectAsync(default), default);
        Assert.True(undo.Ok);
        Assert.Equal("all", EditorTelemetryTool.Level(File.ReadAllText(code)));
        Assert.Equal(StateTone.On, (await tool.ReadStateAsync(default)).Tone);
    }

    [Fact]
    public async Task One_editor_off_reads_partly()
    {
        var (tool, _, _) = Editors("{ \"telemetry.telemetryLevel\": \"off\" }", "{}");
        Assert.Equal(StateTone.Partial, (await tool.ReadStateAsync(default)).Tone);
    }

    [Fact]
    public async Task No_editor_installed_is_unavailable_and_blocked()
    {
        var tool = new EditorTelemetryTool(() => Array.Empty<(string, string)>());
        Assert.Equal(StateTone.Unavailable, (await tool.ReadStateAsync(default)).Tone);
        Assert.False((await tool.InspectAsync(default)).CanRun);
    }

    [Fact]
    public void Antigravity_is_one_of_the_editors() =>
        Assert.Contains(EditorTelemetryTool.Editors, e => e.Folder == "Antigravity");

    // ---------------------------------------------------------- Codex --

    const string CodexConfig = "model = \"x\"\n\n[windows]\nsandbox = \"elevated\"\n\n[projects.'D:\\a']\ntrust_level = \"trusted\"\n";

    [Fact]
    public void Codex_appends_the_analytics_table_and_keeps_everything_else()
    {
        var after = CodexAnalyticsTool.WithEnabled(CodexConfig, false);
        Assert.StartsWith(CodexConfig.TrimEnd(), after);
        Assert.EndsWith("[analytics]\nenabled = false\n", after);
        Assert.False(CodexAnalyticsTool.Enabled(after));
        Assert.Null(CodexAnalyticsTool.Enabled(CodexConfig));
    }

    [Fact]
    public void Codex_rewrites_an_existing_line_inside_the_table_only()
    {
        var text = "[analytics]\nenabled = true # mine\n\n[features]\nenabled = true\n";
        var after = CodexAnalyticsTool.WithEnabled(text, false);
        Assert.Equal("[analytics]\nenabled = false\n\n[features]\nenabled = true\n", after);
        // Undo removes only the analytics line.
        Assert.Equal("[analytics]\n\n[features]\nenabled = true\n", CodexAnalyticsTool.WithEnabled(after, null));
    }

    [Fact]
    public void Codex_keeps_crlf_line_endings()
    {
        var after = CodexAnalyticsTool.WithEnabled("model = \"x\"\r\n", false);
        Assert.Equal("model = \"x\"\r\n\r\n[analytics]\r\nenabled = false\r\n", after);
    }

    [Fact]
    public async Task Codex_switch_turns_off_then_back_to_default()
    {
        var dir = Path.Combine(Path.GetTempPath(), "osxos-codex-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "config.toml");
        File.WriteAllText(file, CodexConfig);
        var tool = new CodexAnalyticsTool(() => file);

        Assert.Equal(StateTone.On, (await tool.ReadStateAsync(default)).Tone);
        Assert.True((await tool.RunAsync(await tool.InspectAsync(default), default)).Ok);
        Assert.Equal(StateTone.Off, (await tool.ReadStateAsync(default)).Tone);
        Assert.Contains("trust_level = \"trusted\"", File.ReadAllText(file));

        Assert.True((await tool.RunAsync(await tool.InspectAsync(default), default)).Ok);
        Assert.Null(CodexAnalyticsTool.Enabled(File.ReadAllText(file)));
    }

    [Fact]
    public async Task Codex_never_run_is_unavailable()
    {
        var tool = new CodexAnalyticsTool(() => null);
        Assert.Equal(StateTone.Unavailable, (await tool.ReadStateAsync(default)).Tone);
        Assert.False((await tool.InspectAsync(default)).CanRun);
    }

    // ---------------------------------------------- app policies (HKLM) --

    [Fact]
    public void App_policies_are_machine_wide_policy_values()
    {
        var t = TelemetryTweaks.AppPolicies;
        Assert.True(t.MachineWide);
        Assert.All(t.Values, v =>
        {
            Assert.Equal(RegHive.LocalMachine, v.Hive);
            Assert.StartsWith(@"SOFTWARE\Policies\", v.KeyPath);
            Assert.Null(v.Original);
        });
        var tool = TestCatalog.Windows().Single(x => x.Id == "windows.app-telemetry-policies");
        Assert.Equal(CardInteraction.Switch, tool.Interaction);
        Assert.True(tool.RequiresElevation);
    }

    [Fact]
    public void Editor_telemetry_is_a_switch_in_the_catalogue()
    {
        var tool = TestCatalog.Windows().Single(t => t.Id == "windows.editor-telemetry");
        Assert.Equal(CardInteraction.Switch, tool.Interaction);
        Assert.False(tool.RequiresElevation);
    }
}
