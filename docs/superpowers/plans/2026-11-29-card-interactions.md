# Card Interactions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Switch-shaped tools flip from their card in one click, families of exclusive options become one picker card, one-shot jobs get a button, and everything that deletes keeps its Explain → Review → Result window.

**Architecture:** Each tool declares a `CardInteraction` (default `Window`) looked up from one audited table, `CardAudit`. A `CardRunner` drives the tool's existing `InspectAsync` → `RunAsync` from the card, serialising elevated runs, then re-reads state. Renames ("Toggle X") and merged do/undo pairs live in hand-written C# (`CardNames`, `PairSwitchTool`), because the WinUtil generator needs a WinUtil checkout this machine does not have and regenerating would pull in upstream changes. The generated `WinUtilTweaks.cs`/`WinUtilScripts.cs` are not edited.

**Tech Stack:** C# / .NET 8, Avalonia 11 + ReactiveUI, xUnit, `Tests/osXos.Shots` (headless Skia renders).

**Spec:** `docs/superpowers/specs/2026-11-29-card-interactions-design.md`

## Global Constraints

- `InspectAsync` stays read-only; `RunAsync` acts only on a preview from `InspectAsync`.
- Elevation only through `IElevationService`; `ElevationTests.MayElevate` is unchanged.
- No network requests.
- Generated files `Tools/Windows/WinUtilTweaks.cs` and `Tools/Windows/WinUtilScripts.cs` are not edited.
- Tool ids do not change (settings are keyed on them).
- Every switch's name is `"Toggle " + <thing>` and its switch is on when that thing is on.
- The status label stays visible beside every switch; it reads `"Working…"` while a flip runs.
- A destructive tool (`IsDestructive`) is never a Switch or an Action.
- Cancelled UAC (exit code 1223) → switch returns to its prior position, message `"Cancelled — nothing changed"`.
- Commit messages: plain title and body, no `Co-Authored-By` or AI attribution (AGENTS.md).
- Design is verified with `Tests/osXos.Shots` (default and Operation Theatre themes, light and dark).
- Test command: `dotnet test Tests/osXos.Tests` (baseline 514 passing).

## Review Focus

- A second click on a switch while its first flip is still running is ignored, not queued (Task 5).
- Two elevated flips started on different cards produce UAC prompts one at a time, never overlapping (Task 5).
- A state read that throws after a flip leaves the switch showing "Unknown" rather than the position the user clicked (Task 5).
- A tweak whose target is absent ("Not on this PC") is still flippable; a bespoke tool whose preview is blocked shows a disabled switch with the blocker as its reason (Task 5).
- A machine whose DNS matches no option (custom server, or adapters that disagree) shows the picker as "Custom" and does not preselect an option (Task 4).

---

## File Structure

- Create `Tools/CardAudit.cs` — `CardInteraction` enum, the audited id sets, picker definitions.
- Create `Tools/CardNames.cs` — id → Toggle name and on-means-applied flag; old names as aliases.
- Create `Tools/Windows/PairSwitchTool.cs` — one switch over a WinUtil do/undo pair.
- Create `Tools/Windows/PickerStates.cs` — DNS and Windows Update state readers.
- Create `Tools/Windows/NetworkInterfaces.cs` — interfaces-with-an-address, shared by Nagle and DNS.
- Create `ViewModels/CardRunner.cs` — runs a tool from a card.
- Create `ViewModels/PickerCardViewModel.cs`.
- Modify `Tools/ToolModel.cs` (ITool defaults), `Tools/ToolCatalog.cs`, `Tools/ToolRegistry.cs` (aliases), `Tools/Windows/RegistryTweakTool.cs`, `Tools/Windows/WinUtilScriptTool.cs`, `Tools/Windows/NagleTool.cs`, `Tools/Windows/GamingTweaks.cs`, the bespoke switch/action tool files, `ViewModels/CategoryViewModel.cs`, `Views/CategoryView.axaml`, `Views/SearchView.axaml`, `App.axaml` (styles), `Tests/osXos.Shots/Program.cs`, `README.md`, `Views/MainWindow.axaml` (About text).
- Tests: create `Tests/osXos.Tests/CardAuditTests.cs`, `CardNameTests.cs`, `PairSwitchTests.cs`, `PickerStateTests.cs`, `CardRunnerTests.cs`.

---

### Task 1: Interactions, the audit table, and its pins

**Files:**
- Create: `Tools/CardAudit.cs`
- Modify: `Tools/ToolModel.cs` (ITool)
- Test: `Tests/osXos.Tests/CardAuditTests.cs`

**Interfaces:**
- Produces:
  - `public enum CardInteraction { Window, Switch, Action }`
  - `ITool.CardInteraction Interaction => CardAudit.For(Id);` (default member)
  - `ITool.string? Effect(ToolState? state) => null;` (default member; filled in Task 3)
  - `ITool.string? ActionVerb => null;` (default member; Actions override or get it from `CardAudit.Verbs`)
  - `public static class CardAudit { IReadOnlySet<string> Switches; IReadOnlySet<string> Actions; IReadOnlyDictionary<string,string> Verbs; IReadOnlyList<PickerSpec> Pickers; CardInteraction For(string id); }`
  - `public sealed record PickerSpec(string Id, string Name, string Summary, IReadOnlyList<string> OptionIds, IReadOnlySet<string> ConfirmIds, string ConfirmText);`

- [ ] **Step 1: Write the failing tests** in `CardAuditTests.cs`:
  - `Every_switch_and_action_in_the_audit_exists`: every id in `CardAudit.Switches`, `CardAudit.Actions` and every picker option resolves to a tool in `TestCatalog.Windows() ∪ MacOS ∪ Linux`.
  - `The_switch_list_is_pinned`: the count (76 once Task 4 merges the two readable pairs) — for now assert the explicit list from the spec §4 (46 registry tweak ids; `windows.dark-mode`, `macos.dark-mode`, `linux.dark-mode`, `windows.hidden-files`, `macos.finder-hidden-files`, `macos.finder-bars`, `macos.screenshot-folder`, `windows.classic-context-menu`, `windows.clock-seconds`, `windows.full-path-title`, `windows.hide-taskbar`, `windows.game-boost`, `windows.nagle-off`; `windows.winutil-telemetry`, `-location-tracking`, `-hibernation`, `-visual-effects`, `-teredo`, `-ipv6`, `-start-recommendations`, `-taskbar-centered`, `-razer-autoinstall`; `windows.winutil-dotnet`, `-hyperv`, `-legacymedia`, `-wsl`, `-nfs`, `-sandbox`; plus the merged pair ids added in Task 4).
  - `The_action_list_is_pinned`: `windows.flush-dns`, `macos.flush-dns`, `linux.flush-dns`, `windows.restart-explorer`, `macos.restart-dock`, `linux.restart-audio`, `macos.quicklook-cache`, `linux.icon-cache-rebuild`, `windows.winutil-restore-point`, `windows.winutil-ultimate-performance`, `windows.winutil-fix-ntppool`, `windows.winutil-sshserver`, `windows.winutil-regbackup`, and every `ScriptKind.Launcher` entry.
  - `No_destructive_tool_is_a_switch_or_action`: `Assert.All(all.Where(t => t.Interaction != CardInteraction.Window), t => Assert.False(t.IsDestructive, t.Id))`.
  - `Every_switch_has_a_state`: `Assert.All(switches, t => Assert.IsAssignableFrom<IHasState>(t))`.
  - `Critical_tools_keep_their_window`: `windows.winutil-default-power-plans`, `windows.winutil-bitlocker`, `windows.winutil-services-manual`, `windows.winutil-fix-network`, `windows.winutil-fix-update`, `windows.winutil-panel-dism`, `windows.winutil-widgets-remove`, `windows.ai-sandbox-accounts`, every `IsReadOnly` tool and every `LocationCleanupTool` → `CardInteraction.Window`.
  - `Pickers_are_DNS_and_Windows_Update`: two specs; DNS options = the nine `windows.winutil-dns-*` ids; Update options = `-updates-default`, `-updates-security`, `-updates-disable`, with `ConfirmIds = { "windows.winutil-updates-disable" }`.
- [ ] **Step 2: Run** `dotnet test Tests/osXos.Tests --filter CardAuditTests` — Expected: FAIL (types missing).
- [ ] **Step 3: Implement** `CardAudit.cs` and the three ITool default members. Verbs: Flush DNS → "Flush", restarts → "Restart", Quick Look/icon cache → "Reset"/"Rebuild", restore point → "Create", power plan/NTP/SSH/registry backup → "Turn on", launchers → "Open". The Windows Update `ConfirmText`: `"Disabling Windows Update stops all updates, including security fixes, and deletes the downloaded update cache (C:\\Windows\\SoftwareDistribution). Continue?"`.
- [ ] **Step 4: Run** the filter again — Expected: PASS. Run full suite — Expected: 514 + new, all pass.
- [ ] **Step 5: Commit** `Card interactions: audit table and pins`.

### Task 2: "Toggle X" names, on-means-on, and search aliases

**Files:**
- Create: `Tools/CardNames.cs`
- Modify: `Tools/ToolCatalog.cs` (apply names when building tweak/script tools), `Tools/ToolRegistry.cs` (`Search`), `Tools/Windows/GamingTweaks.cs`, bespoke switch files (`Tools/Windows/DarkModeTool.cs`, `HiddenFilesTool.cs`, `ClassicContextMenuTool.cs`, `ExplorerToggleTool.cs`, `HideTaskbarTool.cs`, `GameBoost.cs`, `NagleTool.cs`, `Tools/MacOS/*` switches, `Tools/Linux/DarkModeTool.cs`)
- Test: `Tests/osXos.Tests/CardNameTests.cs`

**Interfaces:**
- Consumes: `CardAudit.Switches` (Task 1).
- Produces:
  - `public sealed record CardName(string Name, bool OnWhenApplied);`
  - `public static class CardNames { IReadOnlyDictionary<string, CardName> Switches; RegistryTweak Apply(string id, RegistryTweak t); WinUtilScript Apply(string id, WinUtilScript s); IReadOnlyList<string> Aliases(string id); }`
  - `Apply` returns `t with { Name = n.Name, IsPreference = n.OnWhenApplied || t.IsPreference }` — a tweak whose switch is on when *applied* (e.g. "Enable End Task With Right Click" → "Toggle End Task on Right Click") becomes a preference so its applied state reads tone On. A "Disable/Turn Off X" tweak keeps `OnWhenApplied = false`: not applied ⇒ tone On ⇒ switch on.
  - `Aliases(id)` returns the tool's original name.

- [ ] **Step 1: Write the failing tests:**
  - `Every_switch_is_named_Toggle_something`: `Assert.All(switches, t => Assert.StartsWith("Toggle ", t.Name))`.
  - `Non_switches_keep_their_names`: a Window tool (`windows.temp-folder`) and an Action (`windows.flush-dns`) do not start with "Toggle ".
  - `Toggle_Copilot_is_on_when_Copilot_is_on`: with an empty `FakeRegistry`, the `windows.copilot-off` tool is named `"Toggle Copilot"` and `ReadStateAsync` tone is `StateTone.On`; with all three values set, tone is `Off`.
  - `Toggle_End_Task_is_on_when_applied`: the `windows.tweak-end-task-taskbar` tool with its value set reads tone `On`.
  - `Games_scheduler_and_timer_resolution_read_on_when_applied`: `GamingTweaks.GamesScheduler.IsPreference` and `TimerResolution.IsPreference` are true.
  - `Old_names_still_find_the_tool`: `new ToolRegistry(OSKind.Windows, TestCatalog.Windows()).Search("disable telemetry")` contains `windows.winutil-telemetry`; `Search("turn off copilot")` contains `windows.copilot-off`.
  - `Ids_do_not_change`: the set of Windows ids equals the set before renaming (compare against `CardAudit.Switches ∪ …` — simplest: assert specific ids still present).
- [ ] **Step 2: Run** `--filter CardNameTests` — Expected: FAIL.
- [ ] **Step 3: Implement** `CardNames` with an entry for every switch id. Naming rule: name the thing, not the action — strip "Disable", "Turn Off", "Enable", "Set … to", "Show"; e.g. `windows.bing-search` → "Toggle Bing in Start Search", `windows.recall-off` → "Toggle Recall & Click to Do", `windows.winutil-ipv6` → "Toggle IPv6", `windows.hide-taskbar` → "Toggle Taskbar Hiding" (its state "Hidden" is tone On), `windows.game-dvr-off` → "Toggle Game Bar Background Recording", `windows.games-scheduler` → "Toggle Game Priority in the Multimedia Scheduler". Set `IsPreference = true` on `GamingTweaks.GamesScheduler` and `TimerResolution` in source. Rename bespoke tools' `Name` in their own source files. In `ToolRegistry.Search`, also match `CardNames.Aliases(t.Id)`.
- [ ] **Step 4: Run** the filter, then full suite — Expected: PASS. Fix any existing test that asserted an old name by updating it to the new one.
- [ ] **Step 5: Commit** `Name every switch Toggle X, on when the thing is on`.

### Task 3: Effect lines and tags

**Files:**
- Modify: `Tools/ToolModel.cs` (tag helper), `Tools/Windows/RegistryTweakTool.cs`, `Tools/Windows/WinUtilScriptTool.cs`, `Tools/Windows/NagleTool.cs`, bespoke switch and action files
- Test: `Tests/osXos.Tests/CardAuditTests.cs` (append)

**Interfaces:**
- Consumes: `ITool.Effect`, `CardInteraction` (Task 1).
- Produces:
  - `public enum CardTag { Admin, RestartsExplorer, NeedsReboot, NotOnThisPC, Caution }`
  - `public static class CardTags { IReadOnlyList<CardTag> For(ITool tool, ToolState? state); }` — Admin from `RequiresElevation`; RestartsExplorer from `RegistryTweak.RestartsExplorer` or a bespoke tool's own flag (add `bool RestartsShell => false` default member to ITool, set true on Classic Right-Click Menu, Hide Taskbar's none, Dark Mode none); NeedsReboot from `RegistryTweak.NeedsRestart` / `WinUtilScript.NeedsRestart`; NotOnThisPC from `StateTone.Unavailable`; Caution when `Warning` is non-null (its text is the tag's tooltip).
  - `Effect(state)` returns what the *next* flip does, prefixed `"Turns on: "` or `"Turns off: "` by switch direction, e.g. RegistryTweakTool: `"Turns off: " + AppliedText` when currently on and not a preference.

- [ ] **Step 1: Write the failing tests:**
  - `Every_switch_and_action_says_what_it_does`: for each switch with its state read from fakes, `Effect(state)` is non-empty; for each Action, `Effect(null)` is non-empty.
  - `A_registry_tweak_effect_names_the_direction`: Toggle Copilot with empty registry → `Effect` starts with `"Turns off: "`; with values set → `"Turns on: "`.
  - `Tags_come_from_what_the_tool_already_knows`: `windows.games-scheduler` → contains `Admin` and `NeedsReboot`; `windows.bing-search` → contains `RestartsExplorer`, not `Admin`; `windows.recall-off` with `Availability.Recall` reporting absent (FakeRunner returning empty) → contains `NotOnThisPC`.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** `Effect` overrides: RegistryTweakTool from `AppliedText`/`RevertedText`; WinUtilScriptTool Toggle from its `Summary` (direction prefix) and Feature as `"Turns on: " + Summary` (features only turn on); NagleTool delegates to its engine; bespoke switches and actions hand-written one-liners (e.g. Dark Mode: `"Turns on: apps and the taskbar switch to dark, open windows redraw"`).
- [ ] **Step 4: Run** — PASS; full suite PASS.
- [ ] **Step 5: Commit** `Effect lines and tags for switches and actions`.

### Task 4: Merged pairs and picker state

**Files:**
- Create: `Tools/Windows/PairSwitchTool.cs`, `Tools/Windows/PickerStates.cs`, `Tools/Windows/NetworkInterfaces.cs`
- Modify: `Tools/ToolCatalog.cs`, `Tools/Windows/NagleTool.cs` (use `NetworkInterfaces`), `Tools/CardAudit.cs`
- Test: `Tests/osXos.Tests/PairSwitchTests.cs`, `Tests/osXos.Tests/PickerStateTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class PairSwitchTool : ITool, IHasState` — `PairSwitchTool(ITool apply, ITool undo, Func<CancellationToken, Task<bool?>> isApplied, string thingName)`; `Id` = apply's id; `Name` from `CardNames`; `Inspect`/`Run` delegate to `apply` when not applied, to `undo` when applied; state: applied ⇒ tone Off (the thing is switched off), not applied ⇒ On, `null` ⇒ `Unavailable` "Could not read".
  - Merged in this task (readable without admin): `windows.winutil-explorer-folder-discovery` (applied ⇔ `HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell` `FolderType == "NotSpecified"`) and `windows.winutil-store-search` (applied ⇔ `store.db` ACL has a Deny rule for `S-1-1-0`; read via `System.IO.FileSystemAclExtensions.GetAccessControl` behind a `Func<string, bool?>` so tests can fake it). The catalog replaces each apply/undo pair with one `PairSwitchTool`; the `-undo` id disappears from the catalogue.
  - Not merged, stay two Actions, README says why: Reserved Storage and Legacy F8 Boot Recovery (their state reads — `DISM /Get-ReservedStorageState`, `bcdedit /enum` — need administrator rights, so they cannot be the cheap read a card makes), Logitech Download Assistant (its script deletes files and changes ACLs with no single readable marker). Add their four ids to `CardAudit.Actions`.
  - `public static class NetworkInterfaces { IReadOnlyList<(string Guid, string Address)> WithAddress(IRegistryAccess r); }` — moved from `NagleTool.Interfaces()`.
  - `public static class PickerStates { Task<PickerState> Dns(IRegistryAccess r, CancellationToken ct); Task<PickerState> WindowsUpdate(IRegistryAccess r, CancellationToken ct); }`, `public sealed record PickerState(string? SelectedId, string Label, string? Detail);`
  - DNS rule: over `WithAddress` interfaces, read `NameServer` (static). All empty ⇒ `windows.winutil-dns-dhcp`, label "Automatic". All start with the same option's primary IPv4 ⇒ that option (primaries: Google 8.8.8.8, Cloudflare 1.1.1.1, Cloudflare malware 1.1.1.2, malware+adult 1.1.1.3, OpenDNS 208.67.222.222, Quad9 9.9.9.9, AdGuard 94.140.14.14, AdGuard family 94.140.14.15). Otherwise `SelectedId = null`, label "Custom", detail lists each interface's servers.
  - Windows Update rule: `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU\NoAutoUpdate == 1` ⇒ Disable; else `HKLM\SOFTWARE\Policies\Microsoft\Windows\DriverSearching\DontSearchWindowsUpdate == 1` ⇒ Security Only; neither ⇒ Default; anything else unexpected (e.g. `AUOptions` set without `NoAutoUpdate`) ⇒ "Custom".

- [ ] **Step 1: Write the failing tests:**
  - `PairSwitchTests`: not applied → state On and Run calls apply only (fake ITools record calls); applied → Run calls undo only; unreadable → `Unavailable`; catalogue has `windows.winutil-explorer-folder-discovery` once and no `windows.winutil-explorer-folder-discovery-undo`; Reserved Storage still has both ids as Actions.
  - `PickerStateTests`: all interfaces empty NameServer → "Automatic"; both `1.1.1.1,1.0.0.1` → Cloudflare id; one `1.1.1.1` and one `8.8.8.8` → "Custom", `SelectedId == null`; `192.168.1.1` → "Custom"; Update: NoAutoUpdate=1 → disable id; DontSearchWindowsUpdate=1 → security id; nothing → default id; AUOptions=3 alone → "Custom".
  - Update `CardAuditTests.The_switch_list_is_pinned` to assert 76 (46 + 13 + 9 + 6 + 2) with the two merged ids, and the action list with the four unmerged pair ids.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** as specified.
- [ ] **Step 4: Run** — PASS; full suite PASS.
- [ ] **Step 5: Commit** `Merge readable WinUtil pairs into switches; read picker state`.

### Task 5: Running from a card

**Files:**
- Create: `ViewModels/CardRunner.cs`, `ViewModels/PickerCardViewModel.cs`
- Modify: `ViewModels/CategoryViewModel.cs` (`ToolCardViewModel`, `CategoryViewModel`, `SearchViewModel`)
- Test: `Tests/osXos.Tests/CardRunnerTests.cs`

**Interfaces:**
- Consumes: `CardInteraction`, `ITool.Effect`, `CardTags.For`, `CardAudit.Pickers`, `PickerStates` (Tasks 1–4).
- Produces:
  - `public sealed class CardRunner { CardRunner(SemaphoreSlim elevatedGate); Task<CardOutcome> RunAsync(ITool tool, CancellationToken ct); }` — Inspect; if `!preview.CanRun` return `CardOutcome.Blocked(preview.Blocker)`; if `tool.RequiresElevation || preview.NeedsElevation` wait on the shared gate around Run; map a failure whose lines say "Cancelled" / exit 1223 to `CardOutcome.Cancelled`. One gate instance is shared app-wide (owned by `MainWindowViewModel`).
  - `public sealed record CardOutcome(CardOutcomeKind Kind, string Message, ToolResult? Result);` with `enum CardOutcomeKind { Done, Failed, Blocked, Cancelled }`; Cancelled's Message is exactly `"Cancelled — nothing changed"`.
  - `ToolCardViewModel` gains: `bool IsSwitch`, `bool IsAction`, `bool SwitchOn`, `bool SwitchEnabled`, `bool Busy`, `string StatusText` (the state label, or `"Working…"` while busy), `string? Effect`, `IReadOnlyList<CardTag> Tags`, `string? Message`, `bool MessageIsError`, `ReactiveCommand<Unit,Unit> FlipCommand`, `ReactiveCommand<Unit,Unit> ActCommand`, `ReactiveCommand<Unit,Unit> OpenResultCommand` (opens the window; keep the existing `OpenCommand` for the arrow). `SwitchEnabled` is false while busy, when a bespoke tool's preview is blocked, and for a Feature already on (tooltip: `"Turn it off from Windows Features (optionalfeatures)"`). A registry tweak with `StateTone.Unavailable` stays enabled.
  - After every run the card re-reads state; if the read throws, `StatusText = "Unknown"` and `SwitchOn` stays unchanged from the re-read's absence (not the clicked position). NeedsReboot tools set `Message = "Restart Windows to finish"` on success.
  - `PickerCardViewModel(PickerSpec spec, IReadOnlyList<ITool> options, Func<CancellationToken, Task<PickerState>> read, CardRunner runner, Func<string, Task<bool>> confirm)` with `Options`, `Selected`, `StatusText`, `Busy`, `Message`; choosing an option in `ConfirmIds` awaits `confirm(spec.ConfirmText)` first; false ⇒ selection reverts, nothing runs.
  - `CategoryViewModel` and `SearchViewModel` build `PickerCardViewModel`s for picker groups whose options are in the page (one card at the position of the first option, the option tools themselves not shown as separate cards). Cards collection becomes `IReadOnlyList<object>` holding both card kinds; the view picks the template by type.

- [ ] **Step 1: Write the failing tests** (fake tools with controllable Inspect/Run/state; `FakeRunner`; no UI):
  - `A_flip_runs_inspect_then_run_and_rereads_state`.
  - `A_second_flip_while_busy_is_ignored`: start flip on a tool whose Run awaits a `TaskCompletionSource`; invoke `FlipCommand` again; Run called once.
  - `Elevated_runs_never_overlap`: two elevated fake tools whose Run records concurrent count; start both; max concurrency 1.
  - `Declined_UAC_reverts_with_the_cancelled_message`: Run returns `ToolResult.Failure("Cancelled", …)` → `Message == "Cancelled — nothing changed"`, `SwitchOn` equals its value before the click.
  - `A_state_read_that_throws_shows_Unknown`.
  - `A_blocked_bespoke_switch_is_disabled_with_its_reason` and `An_unavailable_tweak_is_still_flippable`.
  - `A_feature_that_is_on_is_locked`.
  - `Choosing_disable_asks_first_and_declining_runs_nothing`; `Choosing_cloudflare_runs_the_cloudflare_tool`.
  - `The_category_page_shows_one_DNS_card_instead_of_nine`.
- [ ] **Step 2: Run** `--filter CardRunnerTests` — FAIL.
- [ ] **Step 3: Implement** per Interfaces. `MainWindowViewModel` owns `new SemaphoreSlim(1, 1)` and passes a `CardRunner` into `CategoryViewModel`/`SearchViewModel` constructors (update their call sites and the existing tests that construct them). Confirm uses a new `Func<string, Task<bool>>? ConfirmAsync` on `MainWindowViewModel`, set by `MainWindow` to show the existing confirm dialog style used by All Tools' "Run selected".
- [ ] **Step 4: Run** — PASS; full suite PASS.
- [ ] **Step 5: Commit** `Run switches, actions and pickers from their cards`.

### Task 6: The cards on screen

**Files:**
- Modify: `Views/CategoryView.axaml`, `Views/SearchView.axaml`, `App.axaml` (styles for `toggleCard`, tags, status label, inline message, action button, picker), `Views/MainWindow.axaml(.cs)` (confirm hook), `Tests/osXos.Shots/Program.cs`
- Test: `Tests/osXos.Shots` renders

**Interfaces:**
- Consumes: Task 5 view-model members, unchanged names.

- [ ] **Step 1: Add shots** in `Tests/osXos.Shots/Program.cs`: render the Gaming, Privacy and Network category pages (Network shows the DNS picker), a switch card mid-flip (`Busy = true`), a card with an error message, and one with "Restart Windows to finish" — in default and Operation Theatre themes, light and dark. Name them `cards-*.png`.
- [ ] **Step 2: Run** `dotnet run --project Tests/osXos.Shots -- <scratch>/shots` — Expected: renders fail or show old cards.
- [ ] **Step 3: Implement the templates.** Switch card: icon, name, summary, effect line (muted, one line, wraps), tag pills, status label coloured by tone (reuse the existing `pill` on/partial/unavailable classes as text colour), Avalonia `ToggleSwitch` bound to `SwitchOn` (one-way; click invokes `FlipCommand`), arrow button bound to `OpenCommand`. The card is no longer one big button for switch/action/picker cards — only the arrow opens the window; Window cards keep the whole-card button. Action card: same layout with a button showing `ActionVerb`. Picker card: `ComboBox` of option names (strip the "Set DNS to " / "Windows Update: " prefixes for display) with `StatusText` beside it. Inline `Message` row under the summary; error messages are clickable (`OpenResultCommand`).
- [ ] **Step 4: Run** Shots; open each `cards-*.png` and check: nothing clipped at 1180 px wide, status label legible in all four theme/mode combinations, switch aligned with the arrow column. Run the full test suite — PASS.
- [ ] **Step 5: Commit** `Switch, action and picker cards`.

### Task 7: Words

**Files:**
- Modify: `README.md`, `Views/MainWindow.axaml` (About sentence), `AGENTS.md` ("Working in this codebase": one bullet on `CardAudit`)

- [ ] **Step 1:** README "How a tool works": add the four interactions and replace the promise with: "Switches change things when you flip them and undo when you flip back; actions run when you press them. Everything that deletes or is hard to undo still shows you its Review first." In the tool tables, prefix switches' names with their new "Toggle …" names and mark actions/pickers. Say why Reserved Storage, Legacy F8 Boot Recovery and Logitech stay as two buttons. Note that macOS and Linux switches are cross-compiled, not verified.
- [ ] **Step 2:** About panel sentence mentions switches undo by flipping back. AGENTS.md: "A tool's card interaction comes from `Tools/CardAudit.cs`; a new switch or action must be added there, and `CardAuditTests` pins the lists. Destructive tools stay `Window`."
- [ ] **Step 3:** Full test suite — PASS. Shots — render.
- [ ] **Step 4: Commit** `Document card switches, pickers and actions`.
