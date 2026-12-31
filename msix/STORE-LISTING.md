# Microsoft Store Listing & Submission Guide — Vitals - Smart PC Care

## 1. Before You Upload (One-time free tool)

The build script publishes the Store build to `msix\stage\` and packs it into an `.msix` file. The repository includes the lightweight SDK BuildTools needed for `makeappx.exe`; if they are missing, install the free Windows SDK (`winget install Microsoft.WindowsSDK.10.0.22621`).

Run from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File ".\msix\Build-Msix.ps1"
```

This creates:
`c:\My Data\Projects\Vitals\release\Vitals-2.1\Vitals-2.1.0.msix`

> No code-signing certificate is needed. Microsoft signs the MSIX automatically after upload.

## 2. Privacy Policy Page

The privacy policy is already published from the `CodeWithAi-Beep/VitalsWebsite` repository (`public/privacy.html`):

Live URL:
`https://codewithai-beep.github.io/VitalsWebsite/privacy.html`

## 3. Partner Center Submission Checklist

Go to: https://partner.microsoft.com/dashboard/apps-and-games/overview → **Vitals - Smart PC Care** → **Start your submission**.

### Pricing and availability
- **Pricing:** Free
- **Markets:** All markets (or choose specific ones)
- **Visibility:** Public

### Properties
- **Category:** Utilities & tools
- **Privacy policy URL:** `https://codewithai-beep.github.io/VitalsWebsite/privacy.html`
- **Support contact / website:** `https://github.com/CodeWithAi-Beep/Vitals`

### Age ratings (IARC)
- Answer **No** to all violence, gambling, user-generated content, location sharing, and personal data collection questions → rated **Everyone / 3+**.

### Packages
- Upload `c:\My Data\Projects\Vitals\release\Vitals-2.1\Vitals-2.1.0.msix`.
- Wait for Partner Center validation to finish.
- If prompted about the restricted capability `runFullTrust`: explain clearly that Vitals is a standard WPF desktop utility that displays live Windows system metrics and performs user-confirmed local maintenance actions.

### Store listing (English)

**Product name:** `Vitals-Smart PC Care`

**Short description (max 200 chars):**
> Lightweight Windows PC care with live CPU/GPU usage, read-only System Pulse diagnostics, safe Everyday cleanup with optional Auto clean, reversible changes, and gaming help.

**Description:**
> Vitals brings everyday Windows PC maintenance into one calm, transparent dashboard. Review what is using your resources, inspect read-only diagnostics, and choose every change yourself — no silent tweaks, no ads, and no telemetry.
>
> Key features:
> • Monitor — Watch live CPU, GPU, memory, and disk activity alongside the apps using the most RAM.
> • CPU & GPU usage — See which apps are using the processor or graphics card, then Calm, Restore, or End them with confirmation.
> • System Pulse — A read-only health overview across memory, processor, storage, temperatures, startup, services, stability, protection, updates, network, and battery.
> • Manage memory — Review running apps and close selected apps only after confirmation.
> • Startup — Choose which apps launch when you sign in; nothing is uninstalled.
> • Clean up — Inspect measured temporary files and caches before removing selected items. Optional Auto clean runs every 6, 12, or 24 hours on the Everyday view and only touches safe Everyday items; Recycle Bin, Deep clean, and CAREFUL items are never touched automatically.
> • Optimize — Focused controls for power, memory, Explorer, DNS flush, and sign-in launch, plus laptop battery charge on the This PC card.
> • Storage - See fixed-drive used and free space, then scan Downloads, Desktop, Documents, Pictures, Videos, Music and app data to find the largest folders. Read-only, local, and never deletes files.
> • Gaming — Live HUD with VRAM, automatic game detection, per-game profiles, optional auto-boost and auto-end, Keep game first, GPU routing check, reversible app parking, automatic idle-memory clean, and session restore.
> • Vitals Shield — Protection status, quick/full/folder scans, read-only deep checks, install checks, and break-in watch in one calm place.
> • Change timeline & Undo Center — Every system change Vitals makes is recorded locally and can be reviewed or restored.
> • Support report — Generate a local plain-text report you can read before sharing. Nothing is uploaded.
> • Themes — Choose from six accent themes.
>
> Privacy & safety:
> • Starts in standard (non-administrator) mode and asks before taking action.
> • No accounts, no ads, no tracking, and no data uploaded.
> • Updates are delivered automatically through the Microsoft Store.

**What's new in this version (2.1.0):**
> Vitals 2.1 adds a read-only Storage page with fixed-drive meters and an on-demand folder scan that shows what is taking space in your profile, low-space guidance on the Dashboard, and laptop battery status on the Optimize page. It keeps the slim hover-zoom rail, CPU and GPU usage pages, optional Auto clean, automatic gaming help with per-game profiles, and Vitals Shield from 2.0. All changes remain confirmed and reversible, and updates continue through the Microsoft Store.

**Search terms (up to 7):**
1. `system monitor`
2. `pc care`
3. `task manager`
4. `disk cleanup`
5. `startup manager`
6. `game mode`
7. `diagnostics`

**Images to upload:**
- **Store logo (300×300):** `c:\My Data\Projects\Vitals\msix\listing\StoreListing300.png`
- **Desktop screenshots (at least 1, recommended 4–6):** Take clean screenshots (`Win + Shift + S` or full window at 1280×720 or 1920×1080 PNG) of:
  1. Dashboard (Monitor)
  2. System Pulse
  3. Cleanup
  4. Game Mode
  5. Undo Center / History
  6. Settings

### Notes for certification (recommended)
Paste this into **Submission options → Notes for certification**:
> Vitals - Smart PC Care is a transparent Windows desktop utility built with WPF and .NET 8. It starts in standard (non-administrator) mode and never performs silent system changes or exaggerates performance claims. Read-only diagnostics (System Pulse, Storage, Monitor, History) work without elevation; Storage folder scans only measure sizes locally and never delete or change files. System-level actions (calming or ending apps, flushing DNS, cleanup of system temp files, startup changes) explicitly ask the user for confirmation and may request elevation. Optional Auto clean is Off by default, runs only when the user turns it on, only cleans safe Everyday items, and never touches the Recycle Bin, Deep clean categories, or CAREFUL items. This Store build disables the standalone GitHub self-updater and uses the Microsoft Store for updates, and uses the Windows StartupTask API for optional sign-in launch. No personal data is collected or transmitted.

## 4. Important Reminders for Store Policy Review

- PC utility/cleaner apps receive closer manual review under Microsoft Store policy 10.1. Avoid phrases like "speed up your PC 10x", "fix all errors", or "boost FPS guaranteed".
- Because `runFullTrust` is declared, approval may take 1–3 business days.
- Your standalone GitHub `Setup.exe` build is unchanged (build it normally without `-p:StoreBuild=true`).
