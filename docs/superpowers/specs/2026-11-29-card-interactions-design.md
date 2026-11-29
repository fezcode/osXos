# Card interactions: switches, pickers and one-click actions

Date: 2026-11-29 · Status: draft for approval

## Why

Every osXos tool opens the same window — Explain, Review, Result — whatever it does.
For a cleanup that deletes gigabytes that is the point. For the rest it is friction:
switching Windows to dark mode takes five clicks (open the card, read Explain, go to
Review, Run, close) and is quicker in Windows Settings. The user's words: "if
something is critical then maybe the current way, but for the rest let's make user's
life simpler", and "if something is toggleable, let's give enough detail and toggle".

Success: a switch-shaped tool is one click from its category page, with enough on the
card to know what that click does; the window remains for the tools where seeing the
list first is the point.

## Goals

- Every tool gets one of four **interactions**, chosen per tool from the audit below:
  **Switch**, **Picker**, **Action**, or **Window** (today's flow, unchanged).
- A switch flips from the card in one click. Flipping it back is the undo.
- The card carries the detail the Explain stage used to: one line saying what
  flipping it changes, plus tags — *Admin*, *Restarts Explorer*, *Needs reboot*,
  *Not on this PC*.
- Families of mutually exclusive tools (DNS providers, Windows Update modes) become
  one card with a dropdown.
- One-shot, non-destructive jobs get a button on the card and report their result on
  the card.
- The full window stays one click away for every tool (the card's arrow), so nothing
  that was explained before is lost.

## Non-goals

- **Reports.** The 21 read-only reports keep today's window. Redesigning them to lead
  with findings ("2 devices have problems…") is the next, separate piece of work.
- **The All Tools page.** Its checklist and batch run stay as they are; switches and
  actions remain batchable there through their existing Inspect/Run.
- **New tools or new system behaviour.** Every interaction drives the tool's existing
  `InspectAsync` → `RunAsync`. No tool learns to do something it could not do before,
  with the two exceptions spelled out under Pairs and Features.

## Anti-goals (a failure even if it works)

- A click that changes something the card did not describe. If the card cannot say
  what a flip does, that tool is not a switch.
- A switch that shows a state it did not verify. After every flip the state is read
  back from the system, as today; a failed or partial flip shows as such.
- Anything that deletes files, removes accounts, resets a subsystem or decrypts a
  drive losing its Review stage.
- A UAC prompt with no warning: a switch tagged *Admin* is the warning.

## Constraints

- osXos's rules stay: `InspectAsync` is read-only; `RunAsync` acts on a preview;
  elevation goes through `IElevationService` for one named command; the allow-list in
  `ElevationTests.MayElevate` is unchanged; no network requests.
- The headline promise changes and the README must say so: "Nothing on your system
  changes until you press the button on Review" becomes — for switches, pickers and
  actions — "a switch changes things when you flip it and undoes by flipping back; an
  action runs when you press it; everything that deletes or is hard to undo still
  shows you its Review first".
- Windows is verified here; macOS and Linux are cross-compiled only.
- Design changes are checked with `Tests/osXos.Shots`, in every theme including
  Operation Theatre.

## Approaches considered

1. **Switch on the card, detail on the card** — chosen by the user. One click; the
   promise is reworded for switches.
2. Switch plus a confirm popover listing the exact changes. Two clicks; keeps the
   promise, but a confirm on dark mode is the friction being removed.
3. Clicking a card opens the window straight on Review. Three clicks; still slower
   than Windows Settings.

## The design

### 1. Interaction is declared by the tool

`ITool` gains `CardInteraction Interaction { get; }` with values `Window` (default),
`Switch`, `Action`, plus picker membership (below). The default keeps every tool not
listed in the audit exactly as it is. A test pins the audit: lists of ids per
interaction, in the style of `ReadOnlyToolTests.Reports`, so a tool cannot quietly
lose its Review stage. Any tool that is destructive (`IsDestructive`) may not be a
Switch, Picker option (other than as described for Windows Update) or Action — a test
enforces it.

A Switch must implement `IHasState`; its state's tone decides the switch position
(On → on, Off → off, Partial → shown as partial, Unavailable → disabled with the
reason as tooltip, but still flippable for registry tweaks, which today can be applied
where the feature is absent — see "Not on this PC" below).

### 2. Naming: every switch is "Toggle X"

The user's answer: "Toggle Copilot, Toggle Telemetry…". Every switch card is named
**Toggle** followed by the thing it controls, and the switch is on when that thing is
on: "Disable Telemetry" → **Toggle Telemetry**, "Turn Off Copilot" → **Toggle
Copilot**, "Turn Off Bing in Start Search" → **Toggle Bing in Start Search**,
"Disable IPv6" → **Toggle IPv6**, "Switch Dark / Light Mode" → **Toggle Dark Mode**,
"Mouse Acceleration" → **Toggle Mouse Acceleration**. All 79 switches follow the
pattern, preferences included, so the list reads uniformly (*builder's call* to
include preferences). Pickers, actions and windows keep their names.

Search keeps matching the old names as aliases, so "disable telemetry" still finds
Toggle Telemetry. WinUtil-derived names change in the generator, not by hand. Ids
(`windows.tweak-...`) do not change, so settings keyed on them survive.

### 2b. What the card shows

For a **Switch**: name, summary, an *effect line* (what flipping it does now, in the
current direction — e.g. "Turns on: sets AppsUseLightTheme and SystemUsesLightTheme
to 0, redraws the taskbar"), tags, the switch, and the arrow to the full window.

- The effect line comes from the tool: a new `string? Effect(ToolState state)` member
  or equivalent. For `RegistryTweakTool` it is generated from `AppliedText`/
  `RevertedText` and the value names; for the bespoke tools it is written by hand.
- Tags come from data the tools already have: `RequiresElevation` → *Admin*;
  `RestartsExplorer` → *Restarts Explorer*; `NeedsRestart` → *Needs reboot*;
  `StateTone.Unavailable` → *Not on this PC*; a tool's `Warning`/`Caution` becomes the
  tooltip of a small caution tag.
- The current status stays visible as text beside the switch — the existing state
  label ("Copilot on", "Recall off", "Partly applied", "Not on this PC"), coloured by
  tone as the pill is today, with its detail as tooltip. The user asked for it
  explicitly ("with their current status shown"): the switch shows position, the
  label says in words what is true right now. It updates after every flip from the
  re-read state, and reads "Working…" while a flip runs.

For an **Action**: name, summary, effect line, tags, a button labelled with the verb
("Flush", "Restart", "Create", "Open"), and the arrow.

For a **Picker**: name, summary, the current choice read from the system shown as
the same status label ("Cloudflare", "Automatic", "Custom"), a dropdown
of the options, tags, and the arrow (opens the window for the selected option).

For **Window**: today's card, unchanged.

### 3. What a click does

- **Switch flip:** the card runs the tool's `InspectAsync` and then `RunAsync` on that
  preview, off the UI thread, with the switch showing progress. If the preview is
  blocked, nothing runs and the card shows the blocker. If UAC is declined (exit code
  1223 today), the switch returns to where it was with "Cancelled — nothing changed".
  On success the state is re-read and the switch reflects it. On failure the switch
  reflects the re-read state and the card shows the result headline plus first line;
  the full Result is available by clicking the message (opens the window on Result).
  *Needs reboot* tools show "Restart Windows to finish" on the card after a flip.
- **Action press:** same sequence; the result headline appears on the card for a few
  seconds, failures persist until dismissed.
- **Picker change:** runs the chosen option's tool. Options flagged critical (Windows
  Update → Disable) first show a one-step confirm naming the consequence; others run
  immediately.
- Only one card operation per tool at a time; the card is busy until it finishes.
  Several different cards may run at once, except that elevated operations are
  serialised so UAC prompts arrive one at a time.

### 4. The audit (approved by the user, 2026-11-29)

**Switch (79** — 46 + 13 + 9 + 6 + 5; the 87 quoted in conversation was a miscount, and Registry Backup moved to Action, below).
- All 46 registry tweaks (osXos's own, gaming, and WinUtil's).
- osXos's own: Dark Mode (Windows, macOS, Linux), Hidden Files & Extensions, Finder
  Hidden Files, Finder Path & Status Bars, Save Screenshots to Pictures, Classic
  Right-Click Menu, Seconds on the Taskbar Clock, Full Path in Explorer Titles, Hide
  the Taskbar, Game Boost, Turn Off Nagle's Algorithm.
- WinUtil toggles: Disable Telemetry, Disable Location Tracking, Disable Hibernation,
  Visual Effects for Best Performance, Disable Teredo, Disable IPv6, Start Menu
  Recommendations, Taskbar Centered Icons, Disable Razer Software Auto-Install.
- WinUtil features: .NET Framework, Hyper-V, Legacy Media, WSL, NFS, Windows Sandbox.
- WinUtil do/undo pairs, each merged into one switch: Reserved Storage, File Explorer
  Automatic Folder Discovery, Logitech Download Assistant Auto-Install, Microsoft Store
  Recommended Search Results, Legacy F8 Boot Recovery.

**Picker (2).**
- DNS: Google, Cloudflare, Cloudflare (malware), Cloudflare (malware + adult),
  OpenDNS, Quad9, AdGuard (ads + trackers), AdGuard (ads + trackers + malware +
  adult), Automatic (DHCP).
- Windows Update: Default, Security Only (Recommended), Disable (confirm first).

**Action.**
- Flush DNS Cache (Windows, macOS, Linux), Restart Explorer, Restart Dock, Restart
  Audio, Reset Quick Look Cache, Rebuild Icon Cache (Linux), Create Restore Point,
  Enable Ultimate Performance Power Plan, NTP Server (pool.ntp.org), OpenSSH Server,
  Registry Backup (button "Turn on": it is not a Windows feature, has no undo and no
  state to show — *builder's call*).
- The 14 legacy panels: button "Open".

**Window (unchanged).**
- Every cleanup: all `LocationCleanupTool` sweeps, the four AI cleanups per platform,
  Icon Cache, Temp Folder, Recycle Bin, Windows Update Cache, Rebuild Open With
  Lists, Remove Dead App Associations, Recent Files & Jump Lists, Explorer & Run
  History, macOS Icon Services Cache, User Caches, Empty Trash, Unavailable
  Simulators, Linux Thumbnail Cache, User Cache, Unused Flatpak Runtimes, Package
  Cache, Run Disk Cleanup, Remove Temporary Files.
- Remove AI Sandbox Accounts, Disable BitLocker (and its undo), Set Services to
  Manual, Reset Network, Reset Windows Update, System Corruption Scan, Remove Widgets,
  Restore Default Power Plans (it is marked destructive — it deletes Ultimate
  Performance and every custom plan — so it keeps its Review; *builder's call*).
- All 21 reports (until the reports redesign).

### 5. Pairs, pickers and features — the places behaviour changes

- **Merged pairs.** Today each pair is two Action entries ("Disable X" and "Undo
  Disable X"). Merged, they become one switch whose state must be read from the
  system. Where WinUtil's entry gives no readable state, the builder derives it from
  the same registry values / commands the scripts write; where no reliable read
  exists, that pair stays as two Actions instead and the README says why. The
  generator (`scripts/gen-winutil-scripts.py`) produces the merged entries; the
  generated files are not hand-edited.
- **Picker state.** Today the DNS and Windows Update entries are Actions with no
  state. Each picker gains a read-only state read: DNS from the IPv4 DNS servers of
  connected adapters (`Get-DnsClientServerAddress` or the registry), Windows Update
  from the policy values its three scripts write. When the system matches an option,
  that option is selected; when it matches none — a custom server, adapters that
  disagree, a policy set by something else — the picker shows **Custom** (with the
  actual servers or values as tooltip) and no option selected; choosing an option
  then applies it. *Builder's call.*
- **Features.** WinUtil only turns features on. As switches they turn on; when a
  feature is already on, the switch is shown on and locked, with a tooltip saying to
  turn it off from Windows Features (`optionalfeatures`). Turning features off is not
  added. *(Builder's call recorded here, flagged for the user.)*

### 6. Not on this PC

A registry tweak whose target is absent (Recall off a Copilot+ PC, Brave not
installed) can still be applied today. As a switch it stays flippable, tagged *Not on
this PC*, with the reason as tooltip. A bespoke tool that is blocked on this machine
(e.g. Classic Right-Click Menu on Windows 10) shows a disabled switch with the reason.

### 7. Search and the All Tools page

Search results use the same card template, so they get the same switches, pickers and
actions. The All Tools page is untouched: picker options remain separate rows there,
merged pairs appear as one row.

### 8. Documentation

README: the "How a tool works" section gains the four interactions and the reworded
promise; the tool tables mark switches, pickers and actions. The About panel's
summary sentence is updated to match.

## Left to the builder

- Visual design of the switch, tags, busy state and inline messages, within the
  existing design language and every theme; verified with `osXos.Shots`.
- The exact shape of the effect-line API and of picker membership (a group key on
  the option tools, or a picker object wrapping them).
- Effect-line wording for each bespoke tool.
- Whether success messages auto-dismiss and after how long.
- How the window, opened from a card's arrow, refreshes the card's state when closed
  (today `RefreshStates` does this for the category page).
