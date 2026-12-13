# Changelog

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
