# Changelog

## 2.1.1 - 2026-12-31

### Added

- **Always run as administrator**: a new toggle on the Settings > Access card
  lets Vitals restart itself elevated each time it starts, so administrator
  actions (stop services, change power plans, park background apps) work
  without a separate "Run as administrator" step. Off by default; existing
  limited-mode behavior is unchanged. The one-shot **Run as administrator**
  button remains for a single elevated launch.

## 2.1.0 - 2026-12-31

### Added

- **Storage page**: a new page in the side rail (and command palette) shows
  every fixed drive at a glance - letter, label, file system, used and free
  space, a used-space meter and a **Low space** tag when a drive is nearly
  full. **Scan folders** measures Downloads, Desktop, Documents, Pictures,
  Videos, Music and local/roaming app data on this PC, lists the largest
  folders first with their size, share bar and path, and offers **Open** for
  each folder. A long scan can be cancelled by clicking **Cancel scan** and
  keeps the folders already measured. Scans skip reparse points, never follow
  shortcuts or junctions and never change or delete anything. **Open Cleanup**
  and **Storage settings** sit in the header.
- **Battery status on Optimize**: on a laptop, the **This PC** card adds a
  **Battery** row with charge level and whether the PC is plugged in, charging
  or on battery, plus the estimated time left when Windows reports it. Desktop
  PCs hide the row.
- **Storage self-test**: `--selftest` now reports fixed drives and folder
  roots, checks the Storage folder scanner against a throwaway tree, and shows
  the battery summary. `--render` adds the Storage page and a `storage:`
  layout line while keeping every 2.0 layout line.

### Changed

- **Low-space guidance on the Dashboard**: when the system drive is nearly
  full (92% used or less than 10 GB free, the same rule Pulse uses), the
  health card says the drive is running low on space and points to Storage
  before mentioning memory or processor load.
- **Rail spacing for the new page**: rail items are 38 px tall instead of 40
  px so all 13 icons and the separator fit comfortably at the minimum window
  height without touching the Vitals mark. Hover zoom, names and layout are
  otherwise unchanged.
- Version refreshed to 2.1.0 across the app, installer and Microsoft Store
  MSIX. All 2.0.0 features are carried forward.

## 2.0.0 - 2026-12-21

### Changed

- **Smoother on slower PCs**: every shader-based drop shadow was removed from
  the styles, the tool window and the pages. Depth now comes from flat
  gradients and light rims only. Page entrance no longer scales the page, so
  glyphs are not re-rasterised on every navigation; only opacity and small
  offsets animate, and everything still settles instantly when Windows'
  animation setting is off.
- **Slim icon rail with hover names**: the rail stays a minimal 56 px icon
  pill and never widens. Hovering an icon zooms the icon a little with a soft
  overshoot and pops its page name out in a small bubble beside it; moving away
  fades the bubble and zooms the icon back. The rail's lane is now only 96 px
  wide, so there is no wide empty gap between the rail and the page, and the
  rail still never overlaps page content.
- **New top bar**: the Vitals mark moves out of the bar into its own tile in
  the top-left corner, with a slow ripple ring and a gently breathing bolt
  (hover zooms it slightly). The top bar now holds the page title on the left
  and the Back (also Alt+Left, Backspace and the mouse back button) and compact
  search icon (command palette, Ctrl+K) buttons together on the right, beside
  minimize and close.
- **Gaming mode does more for games**:
  - the running game is raised to High CPU priority and restored on exit;
  - its per-game Windows graphics preference is set to High performance and
    restored on exit;
  - idle memory is freed automatically every 5, 10, 15 or 30 minutes (default
    10, or Off) for as long as the session runs, and stops when it ends;
  - **automatic help**: a quiet three-second watcher while Vitals runs can
    boost automatically when a game starts (using that game's saved setup) and
    end the session, restoring every setting, when the game exits. A calm toast
    or tray notice confirms each step, every automatic boost and end is written
    to History, manual **End session** is respected until the game exits, and
    nothing runs while Vitals is closed or during render and self-tests;
  - **per-game profiles**: Vitals remembers each game's Park / Close choice,
    selected background apps and automatic memory-clean interval in
    `state.json` keyed by process name, pre-selects them when that game is
    detected, and shows a small "Saved setup for" hint only while a game is
    present;
  - **Keep game first**: while a session runs, a slow check calms non-game apps
    that keep using at least 35% of total CPU by parking them in efficiency
    mode and lowering their priority to Below normal. Calmed apps are recorded
    in the session and restored on End session; Vitals, Windows processes,
    recorders, voice apps, launchers and GPU tools are skipped, with at most
    one calm action per check;
  - **VRAM in the HUD and pre-flight**: the GPU tile shows dedicated memory in
    use (for example `VRAM 1.9 GB / 8.0 GB`) when it can be read - NVIDIA cards
    through NVML, other adapters through the `GPU Adapter Memory` Windows
    performance counter and the adapter size from the registry - and collapses
    when unavailable. Pre-flight adds a warning when VRAM is nearly full;
  - **heat and battery advisories**: during a session, sustained GPU (about
    93 °C or higher) or CPU (about 95 °C or higher) heat for three checks, or
    switching to battery, shows one gentle advisory toast per
    component/session; these notices are informational only and change nothing;
  - the hero now shows four stats (power plan, Game Mode, game priority,
    memory) plus the auto-clean interval strip, and the pre-flight checks add
    the busiest background CPU app, VRAM, the game's GPU preference and its
    priority. Its footer holds **Auto-boost**, **Auto-end** and **Keep game
    first** toggles, all on by default and remembered in `state.json`; existing
    layouts and render-harness strings are unchanged.
- **CPU usage page replaces Background services**: a live total-load chart,
  per-app CPU share grouped by name, memory, a calm neutral tag for ordinary
  apps, search, and **Calm** (Below normal priority + Windows efficiency mode),
  **Restore**, **Refresh** and **End** actions. Calmed apps are remembered in
  `state.json` and can be restored at any time; critical Windows processes and
  Vitals itself are never calmed or ended. The Dashboard suggestion and tile
  now point to CPU usage instead of background services.
- **GPU usage page**: sits right after CPU usage in the side rail, and the
  Dashboard GPU tile's **Details ›** shortcut opens it. Shows the live total
  3D GPU load with a 90-second chart, card-wide VRAM in use, and the apps using
  the graphics card right now grouped by name with their 3D share and working
  memory. Includes search, a calm neutral tag for ordinary apps, and the same
  **Calm**, **Restore**, **Refresh** and **End** actions as CPU usage - calming
  shares the CPU page's saved state, and critical Windows processes and Vitals
  itself are never calmed or ended. Per-app VRAM is not invented: only the
  card-wide VRAM read is shown.
- **Scheduled auto clean on the Cleanup page**: a new **Auto clean** strip in
  the Cleanup header on the **Everyday** view only offers **Off** (default),
  **Every 6h**, **Every 12h** and **Every 24h** (it is hidden in Deep clean,
  where automatic cleanup never applies). The chosen interval is saved in
  `state.json`, the strip shows
  the next clean countdown (for example `Every 12 hours · next clean in 5h
  59m`), and turning it on asks for confirmation first. Each run cleans only
  safe Everyday items - the Recycle Bin, every Deep clean category and anything
  marked CAREFUL are never touched automatically - pauses during Gaming mode,
  waits while a manual clean is running, shows a calm toast with what was
  freed, records a Cleanup entry in History, and refreshes the page if it is
  open. If Vitals was closed or the PC was asleep when a clean was due, it
  catches up shortly after the next start and schedules the following run from
  then. The top bar's separate Dashboard button is gone (the side rail still
  opens Dashboard). Existing cleanup layout values and render-harness strings
  are unchanged; the harness adds a `cleanup-auto` line for the Everyday and
  Deep views.
- **Version-specific release folders**: builds now land in
  `release\Vitals-<major>.<minor>\` automatically from `<Version>`.

## 1.9.0 — 2026-12-20

### Changed

- **New clean soft-UI design across the whole app**: a flat soft-black (dark)
  or soft-white (light) backdrop with no grain, glow or bloom layers. Cards,
  buttons, the header, the palette and toasts are raised with soft shadows and
  a light top rim, while fields and rows sit recessed. The neutral palette was
  retuned away from slate, and the six accents (Sky, Cobalt, Lilac, Amber,
  Sage, Steel) stay the only colour on top. Built with WPF only - no shaders,
  no third-party packages.
- **Floating navigation pill**: the side rail is now a compact pill centered on
  the left edge. Hovering expands it with easing to show every page name, with
  labels fading and sliding in one after another; motion switches off with
  Windows' animation setting.
- **Calmer top bar**: the row of tool chips was replaced by one long search bar
  that opens the command palette (Ctrl+K). The page title, subtitle and window
  controls remain; every page is one click away in the side pill.
- **Restructured pages**: Dashboard, Memory, Services, Startup, Cleanup,
  Optimize, Gaming, Pulse, History, Settings and Antivirus share soft-UI cards,
  pill chips, inset rows and the shared motion language.
- **Settings**: the Access card now sits directly under Appearance so
  administrator access, why Vitals asks for it and the "Run as administrator"
  button are visible without scrolling (an "Administrator access is on" chip
  appears when elevated). Updates now include an in-app **What's new** panel
  that shows release notes inside Vitals and never opens a browser.
- **Frameless compact window**: the system title bar is replaced by a floating
  soft header with minimize and close only; Vitals stays windowed so the layout
  stays predictable.

### Added

- **Vitals Shield antivirus page**: live protection status, interactive
  protection shields with plain-language states, quick, full and folder scans,
  read-only deep checks, a unified scan report and detections list, background
  install checks and break-in watch. Everything is read-only and uses the
  system's own protection engine; changes that need administrator rights say so
  clearly.
- **In-app release notes** for the installed version, with update notes from the
  latest release shown in plain text when an update is available.
- **Soft-UI depth resources** (SoftShadow, SoftShadowSmall, SoftShadowAccent)
  shared across cards, buttons, the rail, header and palette, with
  press/disabled states that drop the shadow.

## 1.8.0 — 2026-12-18

### Added

- **Installed-app caches** in Deep clean: finds disposable cache, log, crash and
  webview folders left in AppData by installed apps such as Electron apps,
  Riot Client, Epic Games Launcher, VALORANT, OpenCode, Ollama, uv and Razer.
  Every app gets its own checkbox, measured size and folder tooltip, and apps
  with a dedicated category are skipped so nothing is counted twice.
- **Home folder caches**: `.cache`, NuGet packages, Gradle caches and the local
  Maven repository are now selectable as their own row. Downloaded again when a
  project or tool needs them.
- **Other user profiles** in Deep clean: lists each additional Windows profile
  that has disposable temp, browser, GPU or crash caches, with one checkbox per
  profile. Default, Public and system-managed accounts are protected, and
  unreadable profiles are skipped.
- **Ollama update packages** and **Steam client web cache** are included in the
  existing per-app rows.

### Changed

- **Pulse replaces the Diagnose page**: the old “Why is my PC slow?” page is now
  **System Pulse**, a calm full-system check. A 0–100 score ring and grade sit
  above a two-column **What was checked** checklist covering memory, processor,
  storage space and activity, temperatures, startup, services, stability,
  protection, updates & restart, network, battery and temp files. Findings get a
  **What helps** callout and an expandable **Why this matters** panel for the
  explanation, what to avoid and confidence. Top consumers, healthy items and
  how the check ran live in a compact right rail. The core engine stays
  read-only, and the support report now includes the Pulse score and checklist.
- **Consistent motion across pages**: Dashboard, Memory, Services, Startup,
  Cleanup, Optimize, Gaming, Settings, Pulse and History share a soft staggered
  entrance, count-up hero numbers, animated rings, meters, switches and list
  rows. Motion uses transforms and opacity only, respects Windows' animation
  setting, and finishes quickly.
- **Cleanup page redesign**: an **Everyday / Deep clean** switch with a sliding
  accent tab, a hero card with a counting selected total and animated selection
  meter, softer rounded category rows, and a check-mark pop, rotating expand
  arrow and staggered row entrance. Expanding a category now glides open
  instead of jumping, and a shimmer sweep plus spinning Rescan icon show when
  cleanup is measuring.
- The **App run caches & logs** category now combines the curated app list with
  a fresh scan of installed apps, so new caches appear without a Vitals update.
- Deep clean now shows **9 categories** when collapsed and still fits without
  scrolling at the default window size.

### Safety

- Installed-app cleanup only targets folders named cache, code cache, GPU cache,
  shader cache, crash reports, logs, temp or update. Settings, sign-ins,
  documents and saves stay.
- Other-profile cleanup only targets temp, browser, GPU and crash caches.
  Documents, desktop, downloads and settings are never included.
- `Default`, `Public`, `All Users`, `WsiAccount`, `WDAGUtilityAccount` and
  sandbox accounts are protected by name and SID type.

## 1.7.0 — 2026-12-17

### Added

- **Uninstalled app leftovers** in Deep clean: finds cache and log folders
  left behind by apps Windows no longer lists as installed. The category row
  names the uninstalled apps that still have data, and **Show apps** expands
  them into one checkbox per app with its size and what is removed. Settings,
  saves, documents and sign-ins stay.
- Deep clean now also covers **app run caches & logs** (VS Code, Slack, Teams,
  Discord, Steam, OneDrive, Office and WebView2), **Windows log files** and the
  **Delivery Optimization cache**.
- Deep categories with several apps or sources expand into per-app rows:
  **App run caches & logs** lists each app separately, **GPU shader caches**
  splits into DirectX/NVIDIA/AMD/Intel, **Browser deep cache** into each
  browser, **Developer package caches** per tool, and **Windows log files** per
  log folder. Each row has its own checkbox, size, description and folder
  tooltip. The category checkbox selects or clears all of its rows and shows a
  dash when only some are selected.
- **Select safe** in Deep clean selects every safe app and category that has
  files for review in one click. Windows crash dumps stay unchecked.

### Changed

- **Deep clean** now switches the Cleanup list to the optional deep categories
  instead of scrolling past everyday items, so every deep option is visible at
  once without scrolling while categories are collapsed. **← Everyday clean**
  switches back; expanding a category reveals its per-app rows.
- The confirmation dialog and cleanup history name every selected app and
  category, and row tooltips show the exact folders being targeted.
- Steam detection now reads Steam's actual install path, so Steam shader, log
  and dump caches are found on custom drives and libraries.
- Leftover detection ignores folders under 1 MB, shared runtimes, components of
  installed apps (such as EA's Link2EA cache), and anything belonging to a
  listed, Store-installed, running or Start Menu app.

### Fixed

- Everyday Cleanup rows now scroll correctly with the grouped list; the last
  seven everyday categories were clipped before.

### Safety

- Leftover cleanup targets only cache and log subfolders. Reparse points and
  files in use are skipped.
- All deep categories, including uninstalled app leftovers, stay unchecked by
  default and require confirmation.

## 1.6.0 — 2026-12-13

### Added

- **Deep clean** in Cleanup: optional GPU shader, browser, editor/app and
  developer package caches, plus Windows crash dumps.
- A **Deep clean** button selects the safe deep categories and scrolls to them
  for review. Nothing is removed until **Clean selected** is confirmed.
- Browser cleanup now covers every Edge, Chrome and Brave profile, with a
  deeper pass for service worker, media and GPU caches.

### Changed

- Cleanup is grouped into **Everyday clean** and **Deep clean**, with a note
  when slower first launches are expected.
- Discord cache now checks both local and roaming data folders.
- Selecting a CAREFUL item now changes the hint and confirmation to a clear
  permanent-delete warning.

### Safety

- Deep categories stay unchecked by default. Files in use are skipped.
- Windows crash dumps are the only deep category marked CAREFUL.

## 1.5.0 — 2026-12-12

### Added

- **Settings → Updates** with a manual GitHub release check, release notes link,
  one-click download and install, and automatic relaunch.
- SHA-256 verification of every downloaded setup before it can run.
- The installer now understands `/UPDATING`: it waits for Vitals to close, then
  reopens the new version with a quiet confirmation. Unchanged settings and
  history in `%LOCALAPPDATA%\Vitals` are preserved.
- Active gaming boosts are restored before an update closes Vitals; the app asks
  first if a boost is running.

### Changed

- Update checks run only when requested. No background polling, telemetry or
  machine details are sent.
- Downloaded setups are cleaned up automatically so updates do not accumulate
  in the data folder.

## 1.4.2 — 2026-12-12

### Fixed

- A gaming boost now ends when Vitals exits, signs out, or shuts down.
- If the PC loses power or Vitals crashes mid-session, the next launch restores
  the original power plan and Windows settings and marks the session as
  **ended by a restart**.
- Interrupted sessions no longer show a misleading duration.
- The gaming self-test now backs up and restores `state.json`, so testing cannot
  replace a real session summary.

### Added

- One-click per-user installer with no administrator prompt and no .NET runtime
  prerequisite.
- Start Menu and desktop shortcuts, a standard uninstaller, and a SHA-256
  checksum for each release.
- Branded installer artwork and a release build script.

## 1.4.1 — 2026-12-11

### Fixed

- Restoring from the taskbar or notification area now brings the existing window
  to the foreground.
- Minimized windows restore correctly, including windows that were maximized.
- Working-set trimming no longer blocks the UI thread during minimize/restore.
- The pinned shortcut now targets the current `dist\Vitals.exe` build.

## 1.4.0 — 2026-12-11

### Added

- **Diagnose** page with a read-only scan, plain-language findings, live evidence,
  protection checks, and a local support report.
- **History** page with a 30-day change timeline, reliability findings, boot
  sessions, updates, and a verified Undo Center.
- **Memory X-ray** with process details, executable paths, publishers, and a
  read-only detail panel.
- Command palette (`Ctrl+K`) and direct page shortcuts.
- History recording for startup, service, task, cleanup, power, and gaming
  changes.
