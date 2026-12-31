<div align="center">
  <img src="installer/assets/app-icon.png" alt="Vitals app icon" width="88" />
  <h1>Vitals</h1>
  <p><strong>Smart PC care, with you in control.</strong></p>
  <p>A lightweight Windows app for understanding and caring for your PC — without silent changes or risky one-click tweaks.</p>
  <p>
    <a href="https://github.com/CodeWithAi-Beep/Vitals/releases/latest">
      <img src="https://img.shields.io/github/v/release/CodeWithAi-Beep/Vitals?style=for-the-badge&label=Download&color=2EA44F" alt="Download the latest Vitals installer" />
    </a>
  </p>
  <p>
    <img src="https://img.shields.io/badge/Windows-10%2F11-0078D4?logo=windows11&logoColor=white" alt="Windows 10 and 11" />
    <img src="https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white" alt=".NET 8" />
    <img src="https://img.shields.io/badge/UI-WPF-6B4FBB" alt="WPF" />
    <img src="https://img.shields.io/badge/Dependencies-None-2EA44F" alt="No NuGet dependencies" />
  </p>
</div>

---

Vitals brings everyday PC maintenance into one calm, clear dashboard. See what's
using your resources, review recommendations, and choose exactly what to change.
It starts without administrator privileges, and asks before taking action.

## What you can do

| | |
|:--|:--|
| **📊 Monitor** | Keep an eye on live CPU, GPU, memory, and disk usage, plus the apps using the most RAM. |
| **🧠 Manage memory** | Review running apps, see their combined memory use, and end selected apps after confirmation. |
| **🧮 Calm CPU usage** | See which apps are using the most CPU right now, then **Calm** them (lower priority and Windows efficiency mode) or end them after confirmation. Critical Windows processes and Vitals itself are never touched. |
| **🖥️ GPU usage** | See the live 3D GPU load and card VRAM, and which apps are using the graphics card right now with their GPU share and memory. Search the list, then Calm, Restore or End apps with the same safety rules as CPU usage. |
| **🚀 Manage startup** | Choose which apps launch when you sign in; nothing is uninstalled. |
| **🧹 Clean up** | Review measured temporary files and caches, then select what to remove. Optional deep clean adds browser, GPU, installed-app and home-folder caches, app logs, Windows logs, Delivery Optimization, uninstalled app leftovers and other user profiles, with per-app checkboxes so you choose exactly which app data is removed. Files in use are skipped. |
| **⚡ Optimize** | Access focused actions for power, memory, Explorer, DNS, and startup behavior, and see laptop battery charge and charging state. |
| **🗄️ Storage** | See every fixed drive's used and free space, then scan Downloads, Documents, Desktop, Pictures, Videos, Music and app data to find the largest folders. Read-only and measured on this PC. |
| **🎮 Game mode** | A live gaming HUD with VRAM, automatic game detection, per-game profiles, optional auto-boost and auto-end, Keep game first, a right-GPU routing check, reversible app parking, one-click boost that raises the game's CPU priority and graphics preference, automatic idle-memory clean during the session, heat and battery advisories, and a session scorecard. |
| **🩺 Pulse** | System Pulse scores the whole PC — memory, processor, storage space and activity, temperatures, startup, services, stability, protection, updates, network and battery — shows what is good and what is not, and explains each thing worth a look. |
| **🕘 See what changed** | A local change timeline records startup, service, task, cleanup, power and gaming changes, alongside Windows' own crash, boot and update history. |
| **↩️ Undo safely** | The Undo Center collects every system change Vitals made and verifies the restore against Windows. |
| **🔄 Stay current** | Open **Settings → Updates** and install a new version in one click. The setup is downloaded, checked against its SHA-256 hash, and reopened automatically. |
| **📄 Share a report** | Build a local, plain-text support report you can read before sharing. Nothing is uploaded. |
| **🎨 Make it yours** | Choose from six accent themes; your selection is remembered. |

## Safety first

- Vitals opens in limited mode. Administrative changes require an explicit elevation.
- Service guidance protects critical and unknown services from being stopped.
- Changes to services and gaming settings are saved so they can be restored.
- The Pulse check and the Storage page are read-only: they measure and explain, and never change a setting or remove a file. Storage folder scans skip shortcuts and junctions.
- Every startup and service change Vitals makes appears in the Undo Center, which verifies each restore.
- Recycle Bin and Windows crash dumps are opt-in because they permanently remove files or diagnostic evidence.
- Leftover cleanup only removes cache and log folders from apps Windows does not list as installed; settings, saves, documents and sign-ins are never targeted. Each leftover app is listed by name and selected individually.
- Installed-app cleanup only removes cache, log, crash-report and shader-cache folders; other user-profile cleanup only removes temp and cache folders. Default, Public and system-managed profiles are never touched.
- Apps you choose to close may contain unsaved work; review your selection first.
- Parking uses Windows efficiency mode and is restored when you end the session
  or exit Vitals. A boost is also restored on sign-out or shutdown, and recovered
  on the next launch if the PC loses power.

## Get started

### Install

[Download the latest installer](https://github.com/CodeWithAi-Beep/Vitals/releases/latest),
or run `Vitals-<version>-Setup.exe` from the release. It installs for the current
Windows user in `%LOCALAPPDATA%\Programs\Vitals` — no administrator prompt and no
separate .NET runtime. It adds Start Menu and desktop shortcuts and registers an
uninstaller in Windows Settings. Your Vitals data stays in `%LOCALAPPDATA%\Vitals`
and is kept when you uninstall.

### Update

Open **Settings → Updates** and choose **Check for updates**. Vitals contacts
GitHub only when you ask; it does not check in the background. If a newer
release exists, **Update to …** downloads it, verifies the attached SHA-256
checksum, closes Vitals, installs quietly, and reopens the app. Your settings,
history and reports stay in `%LOCALAPPDATA%\Vitals`. An active gaming boost is
restored before the app closes, so Windows never keeps gaming settings after
Vitals exits.

You can still install `Vitals-<version>-Setup.exe` manually from the
[latest release](https://github.com/CodeWithAi-Beep/Vitals/releases/latest).
Close Vitals from the notification area first; the setup asks for this
automatically. Uninstalling keeps `%LOCALAPPDATA%\Vitals`; delete that folder
manually if you also want to remove settings, history and reports.

### Requirements

- Windows 10 1809 or later, or Windows 11
- .NET 8 SDK to build; the installer includes the runtime for end users

### Build

```powershell
dotnet publish .\Vitals.csproj -c Release -o .\dist
```

Run `.\dist\Vitals.exe` after publishing. The output is a folder you can copy to
another Windows PC with the .NET 8 Desktop Runtime installed. Some maintenance
actions require administrator approval; the app will prompt when needed.

### Build the installer

The release setup is self-contained and bundled with Inno Setup 6:

```powershell
.\installer\Build-Installer.ps1
```

This writes `release\Vitals-<major>.<minor>\Vitals-<version>-Setup.exe` and a
SHA-256 checksum. Each version line has its own folder (for example
`release\Vitals-1.9\`, `release\Vitals-2.0\` and `release\Vitals-2.1\`), so a
new build never overwrites an older release's files. Version folders are created automatically from
`<Version>` in `Vitals.csproj`. It needs the .NET 8 SDK and Inno Setup 6
(`winget install JRSoftware.InnoSetup -e --scope user`).
The setup is not code-signed yet, so Windows SmartScreen may show an
"Unknown publisher" warning until a trusted code-signing certificate is used.

### Build the Microsoft Store MSIX

```powershell
.\msix\Build-Msix.ps1
```

This publishes the Store build (`StoreBuild=true`, multi-file self-contained)
and packs it into `release\Vitals-<major>.<minor>\Vitals-<version>.msix`, for
example `release\Vitals-2.1\Vitals-2.1.0.msix`. The package version and
identity version come from `<Version>` in `Vitals.csproj`. No local signing is
needed for a Store upload; Microsoft signs the MSIX after submission.

### Release checklist

Every version gets its own annotated tag and GitHub Release:

1. Update `<Version>` in `Vitals.csproj` and add the new section to `CHANGELOG.md`.
2. Run `.\installer\Build-Installer.ps1` and `.\msix\Build-Msix.ps1` so the
   installer, checksum and Store MSIX land in `release\Vitals-<major>.<minor>\`.
3. Commit the release, tag it with `git tag -a v<version> -m "Vitals <version>"`,
   and push `main` plus the tag.
4. Publish the GitHub Release for that tag with `Vitals-<version>-Setup.exe` and
   `Vitals-<version>-Setup.exe.sha256` attached. The README download badge reads
   the latest GitHub Release.
5. Keep older `release\Vitals-<major>.<minor>\` folders, tags and Releases intact.

Vitals opens in a centered window, never maximized. Under **Settings → Startup &
Tray** you can start Vitals with Windows and keep it in the notification area.
Closing the window then tucks it into the tray, where **Open Vitals** and **Exit
Vitals** stay available. Sign-in launches open the same normal window.

## Explore the app

| Page | Details |
|:--|:--|
| **Dashboard** | A health score ring, a live CPU/RAM/GPU chart you can switch, one-tap quick actions, top memory users, and practical suggestions. When the system drive is nearly full, the health card names that first and points to Storage. |
| **Memory** | Running apps grouped with their total RAM use, plus an app X-ray that shows the individual processes, executable path, publisher and window behind any row. |
| **CPU usage** | A live total-load chart, the top CPU consumers grouped by app, a search box, and Calm / Restore / End actions with confirmation. Calming lowers an app's priority and puts it in Windows efficiency mode without closing it; Restore puts it back. |
| **GPU usage** | A live total 3D-load chart and sparkline, card-wide VRAM in use, the top GPU consumers grouped by app with their GPU share and working memory, a search box, and the same Calm / Restore / End actions with confirmation. Opens from the rail or the Dashboard GPU tile's **Details ›** shortcut. |
| **Startup** | A straightforward way to manage sign-in apps. |
| **Cleanup** | A measured review of temp files, browser and app caches, developer caches (cargo, npm, Steam shaders), update and setup logs, and the Recycle Bin, with an Everyday / Deep clean switch, animated selection meter, expandable per-app rows and an **Auto clean** strip (Off by default, or Every 6 / 12 / 24 hours with a live next-clean countdown). Deep clean adds every browser profile, GPU shader caches, installed-app and home-folder caches, app run caches and logs, caches left by uninstalled apps, other user profiles, developer package caches, Windows logs, Delivery Optimization and optional Windows crash dumps. |
| **Optimize** | Power plan, idle-memory release, Explorer restart, DNS flush, and start-with-Windows. On a laptop, the This PC card adds battery charge, whether the PC is plugged in, charging or on battery, and the estimated time left when Windows reports it. |
| **Storage** | Fixed drives with label, file system, used/free meters and a **Low space** tag when a drive is nearly full. **Scan folders** measures Downloads, Desktop, Documents, Pictures, Videos, Music and local/roaming app data, ranks them largest first with size, path and share bars, and offers **Open** for each folder; a long scan can be cancelled and keeps what was measured. Header shortcuts open Cleanup and Windows Storage settings. Scans never follow shortcuts or junctions and never delete anything. |
| **Gaming** | A command centre: live CPU/GPU/RAM/latency HUD with VRAM and CPU, GPU and system temperatures, a right-GPU routing check, a pre-flight checklist, reversible app parking, one-click boost that also raises the game's priority and sets its Windows graphics preference to High performance, automatic memory clean every 5 / 10 / 15 / 30 minutes while boosting, optional auto-boost, auto-end and Keep game first help, per-game profiles, heat and battery advisories, and a session scorecard. |
| **Pulse** | System Pulse: a 0–100 health ring, a calm grade, a two-column “what was checked” checklist with good / check / attention states, findings with one action and what helps, and an expandable “Why this matters” with what to avoid and confidence. |
| **History** | A local timeline of changes, 14-day reliability findings, Windows boot sessions, recent updates, and the Undo Center. |
| **Antivirus (Vitals Shield)** | Live protection status, interactive protection shields, quick, full and folder scans, read-only deep checks, a scan report with detections, background install checks, break-in watch and a tabbed protection details card. |
| **Settings** | Appearance studio with live preview, administrator access up front with why it is needed, start-with-Windows and notification-area controls, one-click updates with checksum verification and in-app release notes, recent session details, and the local recovery ledger. |

**Deep clean** is opt-in. An **Everyday / Deep clean** switch at the top swaps
the list to the deeper categories, which fit without scrolling while every group
is collapsed. The header shows the selected total counting up, an animated
selection meter, and a **Select safe** shortcut in Deep clean. Categories that
cover several apps or sources have a **Show apps** (or **Show browsers / vendors
/ caches / folders / profiles**) button: expanding one glides open and lists
each app, browser or source with its own checkbox, measured size and what data
is removed. Settings, sign-ins and documents are never included, and hovering a
row shows the exact folders. The category checkbox selects or clears all of its
rows, and a partly selected category shows a dash. **Select safe** ticks every
safe app and category that has files; you can still uncheck any individual app
before choosing **Clean selected**, and nothing is removed until you confirm.

**Auto clean** lives in the Cleanup header on the **Everyday** view only and is **Off** by default. Pick
**Every 6h**, **Every 12h** or **Every 24h** and confirm once; the strip then
shows the next clean time (for example `Every 12 hours · next clean in 5h 59m`).
Each automatic run cleans only safe **Everyday** items — temporary files,
browser caches, thumbnails, update and setup leftovers, and app crash dumps —
and skips files in use. The Recycle Bin, every Deep clean category and anything
marked CAREFUL are never touched automatically. Auto clean runs while Vitals is
running (including in the tray), waits while Gaming mode is on, shows a calm
toast with what was freed, and records each run in History. If Vitals was closed
or the PC was asleep when a clean was due, it catches up after the next start
and schedules the following run from then. Choosing **Off** needs no
confirmation and clears the schedule.

**App run caches & logs** includes installed apps that keep cache, log, crash or
webview data in AppData, plus home-folder tool caches such as `.cache`, NuGet,
Gradle and Maven. Apps with their own category are skipped so nothing is counted
twice, and only cache/log folders are touched — settings, sign-ins and personal
data stay.

**Other user profiles** lists each additional Windows profile that has
disposable temp, browser, GPU or crash caches. Default, Public and
system-managed accounts are protected, and profiles that cannot be read without
administrator access are skipped quietly. Documents, desktop, downloads and
settings are never targeted.

**Uninstalled app leftovers** names the apps Windows does not list as installed
directly on the category row and expands into one row per app. Only leftover
cache, log, shader-cache and crash-report folders are targeted — settings,
saves, documents and sign-ins stay. Windows crash dumps stay off unless you pick
them because they can help explain a blue screen.

Press **Ctrl+K** or use the long search bar in the top bar to open the command
palette and jump to any page. Every page is also one hover away in the floating
navigation pill on the left.

### Pulse (System Pulse)

Pulse is the full system check. It states plainly what is good and what is not,
without alarm:

- **Score and grade** — a 0–100 ring, a calm grade (Running great, Mostly
  healthy, A few things to check, or Needs attention), and a one-line verdict
  that says where to start.
- **What was checked** — memory, processor, storage space, storage activity,
  temperatures, startup apps, background services, stability, protection,
  updates & restart, network, and battery when the PC has one, each with its
  measured reading and a good / check / attention / info badge.
- **What needs a look** — every finding has an icon, a plain-language title, a
  measured detail, one sensible next step, and a **What helps** box. Expand
  **Why this matters** for the mechanism, the tempting “fix” to avoid
  (registry cleaners, RAM boosters, disabling Defender or the page file) and
  the confidence behind the conclusion.
- **Top consumers** — the apps using the most memory and CPU during the check,
  plus a compact **Also looking good** list and a **How this was checked** card.
- **No changes** — the check never cleans, disables or tweaks anything. Buttons
  open the relevant page where you decide what to do.
- **Support report** — writes a readable, local text file to
  `%LOCALAPPDATA%\Vitals\reports`, including the Pulse score and checklist. It
  includes app names and paths, so skim it before sharing. Nothing is uploaded.

All pages share the same motion language: a soft staggered entrance for page
cards and list rows, count-up hero numbers, animated meters and rings, and
sliding switches. Animations run on the render thread only, move opacity and
transforms rather than layout, and switch off when Windows' “Show animations”
setting is off.

### The gaming dashboard

The gaming page is built to answer "is my PC ready to play?" at a glance:

- **Live telemetry** — CPU, GPU (3D engine), memory, network latency, and
  temperatures for the CPU, GPU, and system, sampled every 1.5 seconds with
  sparklines. The GPU tile also shows graphics memory in use when it can be
  read (NVIDIA through NVML, other cards through the `GPU Adapter Memory`
  Windows counter and the adapter size stored in the registry) and stays
  compact when unavailable. GPU load and CPU/system temperatures come from
  Windows' own performance counters through `pdh.dll`; NVIDIA GPU temperatures
  come from NVML. No driver or third-party tool is needed, and anything the
  machine does not expose shows `—` instead of a guess.
- **Game detection** — recognises a running game by process name or by its
  install folder under Steam, Epic, GOG, Xbox, Riot, Ubisoft, or EA, then tunes
  the boost to that title.
- **Right-GPU guard** — laptop games can silently land on the integrated GPU.
  Vitals matches the game's process against NVIDIA's graphics-process list and
  the per-process GPU Engine counters, then shows whether it is rendering on
  the RTX (with live 3D load) or on the integrated chip, with a shortcut to
  Windows graphics settings.
- **Park instead of close** — selected background apps are placed in Windows
  efficiency mode (EcoQoS) for the session. They stay open, keep their state,
  and give the game priority. Parking is reversible: **End session** returns
  every app to normal scheduling, and closing Vitals restores every boost
  setting. Choosing **Close** keeps the original behaviour of ending selected
  apps.
- **More for the game itself** — when a session starts, the detected game is
  raised to High CPU priority and its per-game Windows graphics preference is
  set to High performance (DirectX GPU preference), so Windows keeps it on the
  fast GPU. Both are recorded per process and put back on **End session**.
- **Automatic memory clean** — while a session runs, Vitals frees idle memory
  on its own every 5, 10, 15 or 30 minutes (default 10, or Off). Pick the
  interval on the gaming page; the status line shows the next clean and how
  much has been freed. It stops the moment the session ends and never runs
  outside a session.
- **Automatic help** — three small toggles at the bottom of Pre-flight, all on
  by default:
  - **Auto-boost** watches while Vitals runs (about every three seconds) and
    starts a session with the game's saved profile when a game launches.
  - **Auto-end** ends that session and restores every setting when the game
    process exits. Ending a session manually is respected until the game exits.
  - **Keep game first** slows background apps that keep using at least 35% of
    total CPU while you play: they are parked in efficiency mode and lowered to
    Below normal priority, recorded in the session, and restored on End
    session. Vitals, Windows processes, recorders, voice apps, launchers and GPU
    tools are skipped, and at most one app is calmed per check.
  Each automatic step shows a calm toast or tray notice and is recorded in
  History. Nothing runs while Vitals is closed.
- **Per-game profiles** — Vitals remembers the Park / Close choice, selected
  apps and automatic memory-clean interval you last used for each game
  (keyed by process name in `state.json`), pre-selects them when that game is
  detected, and shows a small "Saved setup for …" hint beside the selection
  summary only while a game is running.
- **Heat and battery advisories** — during a session, if the GPU stays around
  93 °C or the CPU around 95 °C for three checks in a row, or the laptop moves
  to battery, Vitals shows one gentle advisory toast per component or session.
  Nothing is changed for these notices.
- **Pre-flight checks** — power source, power plan, Windows Game Mode,
  background recording, hardware GPU scheduling, GPU routing, free disk,
  memory pressure, VRAM (with a warning when graphics memory is nearly full),
  latency, the busiest background CPU app, and the game's GPU preference and
  priority. Safe fixes (elevate, free memory, open cleanup, graphics settings,
  ping test, CPU usage) are one click; everything tied to the boost is applied
  and undone with it.
- **Session scorecard** — after **End session**, the page shows how long you
  played, how much RAM was freed, how many apps were parked or closed, how many
  automatic cleans ran, whether Keep game first calmed any apps, whether the
  game priority was boosted, whether auto-boost or auto-end was involved, and
  that the settings were restored.

Gaming mode remembers the original power plan and Windows settings — including
whether each registry value existed at all — plus the game's previous priority
and GPU preference. Select **End session** to put them back exactly. Parked
apps return to normal speed; apps closed during a session stay closed.

### Navigation, header and motion

- **Side rail** — a minimal icon pill on the left that never widens. Hovering
  any icon zooms that icon in a little and pops its page name out in a small
  bubble beside the rail; moving away fades the bubble and zooms the icon back.
  The rail lives in a slim 96 px lane, right beside the page, so there is no
  empty gap and it never covers page content.
- **Top bar** — the Vitals mark sits separately in the top-left corner with a
  slow ripple ring and gently breathing bolt (hovering it zooms the tile a
  little). The bar itself shows the page title on the left, and the Back button
  and compact search icon grouped together on the right, beside minimize and
  close. Back returns to the previously visited page and also works with
  Alt+Left, Backspace or the mouse back button; the search icon opens the
  command palette (Ctrl+K).
- **Motion** — animations move opacity and render transforms only (no layout
  work, no shadow effects), and every one of them settles instantly when
  Windows' "Show animations" setting is off.

A boost is session-scoped. Exiting Vitals, signing out or shutting down restores
the original settings first. If the PC loses power or Vitals crashes, the next
launch detects the unfinished session, restores the originals and shows it as
**ended by a restart** — a boost is never left active across a reboot.

### Pulse: is my PC healthy?

The Pulse page runs a short, read-only check and answers in plain language:

- **Live evidence** — CPU, memory, system-drive space, processor queue, disk
  activity and queue length, CPU/GPU temperatures, startup load, network
  latency, battery when present, and the apps using the most CPU, memory and
  I/O.
- **What was checked** — every subsystem gets a measured detail and a calm
  state, so you can see at a glance that most things are fine.
- **What this means / what helps / what to avoid** — every finding expands to
  explain the mechanism, gives one practical next step, and names the tempting
  “fix” that does not work (registry cleaners, RAM boosters, disabling Defender
  or the page file).
- **Honest confidence** — findings say whether they come from a live
  measurement, a Windows event log, a firmware sensor, or a short sample.
- **No changes** — the check never cleans, disables or tweaks anything. Buttons
  open the relevant page where you decide what to do.
- **Support report** — writes a readable, local text file to
  `%LOCALAPPDATA%\Vitals\reports`. It includes app names and paths, so skim it
  before sharing. Nothing is uploaded.

### History and the Undo Center

Vitals compares startup apps, services and scheduled tasks when it opens and
when the History page is refreshed. Meaningful differences become timeline
entries, alongside actions you took in Vitals. Windows' own Application and
System logs provide recent crashes, hangs, service failures and boot sessions.
If Windows does not record a boot duration, History says **not recorded** rather
than estimating one.

Every reversible startup and service change collects in the Undo Center with a
single **Restore** action. Restores are verified against live system state, and
the ledger is cleaned up if a change was already undone outside Vitals.

The timeline lives in `%LOCALAPPDATA%\Vitals\history.json`; it never rewrites
`state.json`.

## Themes

Choose **System**, **Light**, or **Dark** for the interface — System follows
your Windows theme and updates live. Layer any of six accents on top:
**Aurora**, **Ocean**, **Violet**, **Ember**, **Forest**, or **Steel**.
Theme accents never change the meaning of safety colors. Your choices are
stored in `%LOCALAPPDATA%\Vitals\state.json`.

Vitals is drawn as clean soft UI: a flat soft-black or soft-white backdrop with
no grain, glow or bloom layers, raised cards and buttons with gentle bottom-right
shadows and a light top rim, and recessed fields and rows. Light mode has its own
soft-white finish rather than an inverted dark one, and the single accent you
choose tints highlights, meters, rings and the active pill. The side navigation
is a minimal icon pill on the left; hovering an icon zooms it slightly and pops
its page name out beside it - all with short, reduced-motion-aware animations
that never reflow the page. The Vitals mark has its own tile in the top-left
corner with a slow ripple. Shadows were removed in 2.0.0; depth now comes only from flat gradients
and light rims, which keeps the UI smooth on slower PCs.

## Diagnostics

Run these commands from the published app's folder:

```powershell
.\Vitals.exe --selftest
.\Vitals.exe --gamingtest
.\Vitals.exe --render
```

The self-test writes to `%TEMP%\vitals-selftest.txt` and includes a gaming probe
(GPU counter, CPU/GPU/system temperatures, game detection, latency test, and
pre-flight summary), the event-log probe (boot sessions, reliability, updates),
disk/queue counters, grouped process usage, security posture, a full diagnostic
run, the history and undo counts, and support-report generation.
`--gamingtest` boosts and reverts once, then proves every power plan and registry
value returned to its original state (`%TEMP%\vitals-gamingtest.txt`). The render
output goes to `%TEMP%\vitals-render`. Runtime errors are recorded in
`%LOCALAPPDATA%\Vitals\error.log`.

## Project details

- **Target:** `net8.0-windows` (WPF)
- **External packages:** none
- **Installed app:** `%LOCALAPPDATA%\Programs\Vitals`
- **Installer script:** `installer\Vitals.iss`
- **App state:** `%LOCALAPPDATA%\Vitals\state.json`
- **Change timeline:** `%LOCALAPPDATA%\Vitals\history.json`
- **Support reports:** `%LOCALAPPDATA%\Vitals\reports`
- **Error log:** `%LOCALAPPDATA%\Vitals\error.log`

---

<div align="center">
  <sub>Built for Windows. Designed to keep you in control.</sub>
</div>
