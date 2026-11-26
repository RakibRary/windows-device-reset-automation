# BreakFix Toolkit

<img width="1610" height="1148" alt="image" src="https://github.com/user-attachments/assets/0977698b-3c85-4c53-856b-0a72ea1092fb" />

A portable, **drop-and-run** pre-wipe checker for Windows technicians. You remote
onto a machine, run one EXE, and get back:

1. A **`Migration_Report.html`** — a checklist of what's backed up, signed in, and safe,
   with anything that needs attention flagged **before** you wipe.
2. A **backup folder on the Desktop** with the artifacts that are safe to move
   automatically (browser bookmarks, exported to an importable `bookmarks.html`).

No installer. No runtime prerequisite (when published self-contained). One file.

---

## What it checks (this build)

| Check | Notes |
|---|---|
| Disk health (SMART) · Battery · Pending reboot · Disk space | Go / no-go group that drives the READY TO WIPE banner |
| Windows account / join type | Local / MS account / on-prem domain / Entra |
| **BitLocker + recovery-key backup** | Per volume: encrypted? recovery key exists? **backed up to Entra ID / AD / Microsoft account?** (from the BitLocker event log). Unconfirmed backup = hard warning |
| OneDrive | Installed · signed in · running · Known Folder Move |
| Chrome / Edge / Firefox | Profiles, signed-in account, bookmark counts, password stores present |
| Outlook data · Network drives · Printers | PST/OST, mapped drives, printers |
| Installed apps | Full list saved as `InstalledApps_<PC>_<date>.csv` — feeds the restore checklist |

## Backup (old PC)

Tiles on the **[ BACKUP ]** screen, or **AUTO RUN ALL BACKUPS**: bookmarks, Outlook signatures +
PST, Sticky Notes, Wi-Fi profiles, mapped drives, scan JSON, zip & copy, Autopilot JSON, and
**BACK UP BITLOCKER KEY** (pushes the recovery key to Entra ID / AD and keeps a copy in the vault).

### Secrets vault (Wi-Fi + BitLocker keys)
Wi-Fi keys and BitLocker recovery passwords are **never written in plaintext**. They go into
`Secrets.bfvault` inside the backup folder — AES-256-GCM, key derived from a password you choose
(PBKDF2-SHA256, 600k iterations). The rest of the backup stays a normal folder/zip that Explorer
opens. There is no way to recover a forgotten vault password — note it on the ticket.

## Restore (new PC)

**[ RESTORE ]** → load the backup folder or `.zip` (or drop it on the screen), then:

| Tile | What it does |
|---|---|
| IMPORT WI-FI PROFILES | Unlocks the vault and adds each network (`netsh wlan add profile`) — all users when run as admin |
| RECONNECT MAPPED DRIVES | Re-maps each drive; shares that need a sign-in are listed so you can run the `.bat` |
| RESTORE OUTLOOK | Signatures → `%APPDATA%\Microsoft\Signatures` (existing kept); `.pst` → `Documents\Outlook Files` |
| RESTORE STICKY NOTES | Replaces the notes DB (this PC's copy is kept as `.before-restore-*`) — close Sticky Notes first |
| IMPORT BOOKMARKS | Shows each `bookmarks.html` and how to import it per browser |
| REINSTALL CHECKLIST | Old PC's apps vs this PC: MISSING / installed, tick-off list, web search, save as CSV |
| CLEAN UP SECRETS | Deletes the vault once Wi-Fi is restored and the BitLocker key is safe |

Run restore **as the user who will use the PC** (drives, signatures and notes are per-user).

### On saved passwords
The tool **detects** password stores but never decrypts or exports them. Browsers
protect saved credentials with app-bound encryption, and a portable EXE that dumped
them would look and behave exactly like an infostealer (and get quarantined by EDR).
The tool instead **warns** you to confirm browser sync or use the browser's own export
before wiping — which is the migration path that actually survives a wipe.

---

## Project layout

```
BreakFixToolkit/
├── BreakFixToolkit.sln
├── src/
│   ├── BreakFix.Core/              # all logic (shared by the GUI and CLI)
│   │   ├── Checks/                 # ICheck + one file per check (+ BitLockerKeys)
│   │   ├── Backup/                 # BackupCollector, MigrationTasks
│   │   ├── Restore/                # BackupContents, RestoreTasks, AppChecklist
│   │   ├── Security/               # SecretVault (encrypted Wi-Fi / BitLocker secrets)
│   │   ├── Reporting/              # HtmlReportGenerator
│   │   ├── Infrastructure/         # paths, formatting, Chromium helpers
│   │   ├── ScanEngine.cs           # runs checks, isolates failures
│   │   └── ScanReport.cs
│   ├── BreakFix.Cli/               # console host (for silent / automated runs)
│   │   └── Program.cs
│   └── BreakFix.Ui/                # retro WPF desktop app (for remote sessions)
│       ├── MainWindow.xaml
│       └── ...
```

The logic lives in `BreakFix.Core` so both hosts reuse the exact same engine:

- **BreakFix.Ui** — the retro terminal GUI a technician runs interactively after
  remoting in. Run scan → backup → generate report with buttons.
- **BreakFix.Cli** — headless console for unattended/RMM runs (`--report-only`).

### Which one to use with Atera
- **Remote in and drag the GUI EXE into the session, double-click it.** It runs as the
  logged-in user, so it sees their OneDrive/browser data. This is the normal workflow.
- **Unattended push via Atera script runner:** use the **CLI** EXE and set Atera's
  *Run as: Current user* (a user must be logged in). Running as **System** would scan
  the empty SYSTEM profile and find nothing.

---

## Build & run (on Windows, .NET 10 SDK)

Run the **GUI**:

```powershell
dotnet run --project src/BreakFix.Ui
```

Run the **console** version:

```powershell
dotnet run --project src/BreakFix.Cli
```

Console options:
- `--report-only` — run the checks, skip the backup collection
- `--out "D:\Backups"` — write the backup + report somewhere other than the Desktop
- `--no-open` — don't auto-open the report
- `--no-pause` — don't wait for a keypress at the end

## Publish the single portable EXE

GUI (the one you hand to techs):

```powershell
dotnet publish src/BreakFix.Ui -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Console (for Atera automation):

```powershell
dotnet publish src/BreakFix.Cli -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The result is one file in each project's
`bin/Release/net10.0-windows/win-x64/publish/BreakFixToolkit.exe`

Copy that into the remote session and run it. For ARM machines, swap `win-x64` for
`win-arm64`.

> **Heads-up:** because the tool reads browser profiles, Defender / SmartScreen / EDR
> may flag an unsigned portable EXE. **Code-sign it** before wide deployment to avoid
> quarantine.

---

## Adding a check

1. Create a class in `src/BreakFix.Core/Checks/` implementing `ICheck`.
2. Return a `CheckResult` — set `Status`, a one-line `Headline`, add `Details`, and a
   `Recommendation` for warnings. Never throw; the engine isolates failures anyway.
3. Register it in `ScanEngine.CreateDefault()`.

That's it — the console summary and HTML report pick it up automatically.
