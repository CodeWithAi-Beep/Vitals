# Microsoft Store Listing & Submission Guide — Vitals - Smart PC Care

## 1. Before You Upload (One-time free tool)

Your Store build is already compiled and staged at `msix\stage\` (169.7 MB unpacked, will compress smaller inside the `.msix`).

To pack it into a `.msix` file, install the free Windows SDK (`makeappx.exe`):

```powershell
winget install Microsoft.WindowsSDK.10.0.22621
```

Then run:

```powershell
powershell -ExecutionPolicy Bypass -File "c:\My Data\Projects\Vitals\msix\Build-Msix.ps1"
```

This creates:
`c:\My Data\Projects\Vitals\release\Vitals-1.9\Vitals-1.9.0.msix`

> No code-signing certificate is needed. Microsoft signs the MSIX automatically after upload.

## 2. Publish Your Privacy Policy Page

Copy `c:\My Data\Projects\VitalsWebsite\public\privacy.html` into your website repo's `VitalsWebsite/public/` folder on `main` and push so GitHub Pages deploys it.

Expected live URL:
`https://codewithai-beep.github.io/Vitals/privacy.html`

## 3. Partner Center Submission Checklist

Go to: https://partner.microsoft.com/dashboard/apps-and-games/overview → **Vitals - Smart PC Care** → **Start your submission**.

### Pricing and availability
- **Pricing:** Free
- **Markets:** All markets (or choose specific ones)
- **Visibility:** Public

### Properties
- **Category:** Utilities & tools
- **Privacy policy URL:** `https://codewithai-beep.github.io/Vitals/privacy.html`
- **Support contact / website:** `https://github.com/CodeWithAi-Beep/Vitals`

### Age ratings (IARC)
- Answer **No** to all violence, gambling, user-generated content, location sharing, and personal data collection questions → rated **Everyone / 3+**.

### Packages
- Upload `c:\My Data\Projects\Vitals\release\Vitals-1.9\Vitals-1.9.0.msix`.
- Wait for Partner Center validation to finish.
- If prompted about the restricted capability `runFullTrust`: explain clearly that Vitals is a standard WPF desktop utility that displays live Windows system metrics and performs user-confirmed local maintenance actions.

### Store listing (English)

**Product name:** `Vitals-Smart PC Care`

**Short description (max 200 chars):**
> Lightweight Windows PC care with live resource monitoring, read-only System Pulse diagnostics, reversible cleanup, change history, and a gaming boost mode.

**Description:**
> Vitals brings everyday Windows PC maintenance into one calm, transparent dashboard. Review what is using your resources, inspect read-only diagnostics, and choose every change yourself — no silent tweaks, no ads, and no telemetry.
>
> Key features:
> • Monitor — Watch live CPU, GPU, memory, and disk activity alongside the apps using the most RAM.
> • System Pulse — A read-only health overview across memory, processor, storage, temperatures, startup, services, stability, protection, updates, network, and battery.
> • Manage memory — Review running apps and close selected apps only after confirmation.
> • Review services & startup — View safety guidance before disabling startup items or stopping services. Critical and unknown services are protected.
> • Clean up — Inspect measured temporary files and caches before removing selected items. Files in use are skipped, and Recycle Bin or crash-dump cleanup is opt-in.
> • Optimize — Focused controls for power, memory, Explorer, DNS flush, and sign-in launch.
> • Game mode — Live gaming HUD, automatic game detection, GPU routing check, and reversible app parking that restores settings when the session ends.
> • Change timeline & Undo Center — Every system change Vitals makes is recorded locally and can be reviewed or restored.
> • Support report — Generate a local plain-text report you can read before sharing. Nothing is uploaded.
> • Themes — Choose from six accent themes.
>
> Privacy & safety:
> • Starts in standard (non-administrator) mode and asks before taking action.
> • No accounts, no ads, no tracking, and no data uploaded.
> • Updates are delivered automatically through the Microsoft Store.

**What's new in this version (1.9.0):**
> Initial Microsoft Store release of Vitals - Smart PC Care. Includes the soft-UI redesign, System Pulse read-only diagnostics, reversible cleanup, Game Mode, Undo Center, and Store-managed updates.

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
> Vitals - Smart PC Care is a transparent Windows desktop utility built with WPF and .NET 8. It starts in standard (non-administrator) mode and never performs silent system changes or exaggerates performance claims. Read-only diagnostics (System Pulse, Monitor, History) work without elevation. System-level actions (stopping non-critical services, flushing DNS, cleanup of system temp files) explicitly ask the user for confirmation and may request elevation. This Store build disables the standalone GitHub self-updater and uses the Microsoft Store for updates, and uses the Windows StartupTask API for optional sign-in launch. No personal data is collected or transmitted.

## 4. Important Reminders for Store Policy Review

- PC utility/cleaner apps receive closer manual review under Microsoft Store policy 10.1. Avoid phrases like "speed up your PC 10x", "fix all errors", or "boost FPS guaranteed".
- Because `runFullTrust` is declared, approval may take 1–3 business days.
- Your standalone GitHub `Setup.exe` build is unchanged (build it normally without `-p:StoreBuild=true`).
