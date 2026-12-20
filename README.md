# SysWarner

A small, portable Windows tray app that warns you on screen when **CPU temperature**, **GPU temperature**,
**RAM usage**, **RAM temperature** or **drive (SSD/NVMe/HDD) temperature** goes over a limit you choose.

- One file: `SysWarner.exe`. No installer, nothing copied anywhere. Settings live next to the exe.
- Everything that changes the system is opt-in from the tray menu and can be undone from it.
- Works for admin and standard Windows users. Admin (UAC) is asked for only when it's actually needed.

## How it works

```
SysWarner.exe --service  (Windows service, LocalSystem)          SysWarner.exe  (tray, per user)
  reads CPU/GPU/RAM/drive temps via LibreHardwareMonitor ──pipe──▶  reads RAM usage itself
  no UI (services can't show windows)                              compares to limits, shows warnings
```

Reading CPU and drive temperatures needs admin rights (CPU also needs a kernel driver), and standard
users can't elevate.
So a small service does the sensor reading, and the unprivileged tray app shows the warnings.
RAM usage needs no rights, so the tray app works (RAM only) even without the service.

## Build

Requires the .NET 10 SDK.

```
dotnet publish src/SysWarner -c Release -o publish
```

`publish\` then contains two files: `SysWarner.exe` (self-contained, so the target PC doesn't need .NET)
and `PawnIO_setup.exe`. Keep them together.

## Use

1. Put `SysWarner.exe` in a folder. To install the service, choose a folder only admins can change,
   such as `C:\Program Files\SysWarner` (see Security).
2. Run it. A badge appears in the tray. Right-click it for everything:

| Menu item | What it changes | Admin? |
|---|---|---|
| Settings… | `SysWarner.settings.json` next to the exe (created only when you click OK) | only if your account can't write to the folder |
| SysWarner service → Install / Reinstall from this folder | Creates the `SysWarner` service pointing at this exe, then starts it | yes |
| SysWarner service → Start / Uninstall | Service state | yes |
| Start at login → Current user only | `HKCU\...\CurrentVersion\Run\SysWarner` | no |
| Start at login → All users | `HKLM\...\CurrentVersion\Run\SysWarner` | yes |
| Start at login → Off | Removes both entries above | only if the All users entry exists |
| Sensor report… | Nothing; shows every sensor LibreHardwareMonitor sees | yes |
| Remove SysWarner from this PC… | Undoes all of the above | if the service or All users entry exists |
| Exit | Closes the tray app (the service keeps running) | no |

Settings can hide the **Exit** item, so users can't simply close SysWarner from the tray. It's not a lock:
anyone can still end it in Task Manager. Combined with a protected folder (below), only an administrator
can turn Exit back on. To make it stick, use *Keep SysWarner running* (below).

### Settings are portable and shared

Settings are stored in `SysWarner.settings.json` in the same folder as `SysWarner.exe`, so they travel
with the folder. Every user who runs that copy shares them; a running tray app picks up changes
saved by another user within a second.

If your account can't write to the folder (for example a standard user with SysWarner under
`C:\Program Files`), SysWarner asks to save through UAC instead. Settings are applied only after they
have been saved: if UAC is declined or fails, the changes are discarded and the running settings stay
as they were. So in a protected folder only an administrator can change the settings, even temporarily.
Saving keeps the settings file's existing permissions, so a file an admin has made read-only for users
stays read-only.

### Keep SysWarner running (off by default)

Settings → **Keep SysWarner running for every user**. Meant for PCs where users shouldn't be able to
get rid of the warnings. Needs the SysWarner service.

- The service starts the tray app in every logged-on user's session **as that user** (their normal,
  non-elevated rights), right at login, and again within about 5 seconds if it's closed or killed.
  Nothing is started before someone logs in.
- Standard users can't end it in Task Manager or with `taskkill` ("Access is denied"); administrators
  (elevated) still can. Anything that does close it, e.g. a tool sending it a quit message, is undone by
  the service.
- The **Exit** menu item is hidden, and **Start at login** is greyed out (*handled by the SysWarner
  service*) while the service is running. Existing Start at login entries are left alone; they're
  harmless and take over again if the option is turned off or the service is removed.
- If the service isn't installed or running, its menu item says it's *needed to keep SysWarner running*.
- It's only enforced if non-admins can't edit the settings file. Turning this (or *Hide Exit*) on warns
  if they can, i.e. if SysWarner isn't in a protected folder such as `C:\Program Files\SysWarner`.
  Turning this on also warns if the service isn't installed, is installed from another folder, or isn't
  running, and says which menu item fixes it.
- Each program folder has its own tray instance, so a copy of SysWarner.exe run from another folder can't
  block the kept-running one.

### GPU and drive temperatures

- **GPU:** NVIDIA, AMD and Intel GPUs. SysWarner uses the "GPU Core" sensor, or the hottest GPU sensor if
  that one is missing. With several GPUs (e.g. integrated + dedicated), the hottest one counts.
- **SSD/NVMe drives:** the hottest one, read every 10 seconds. For NVMe drives SysWarner uses the
  **composite temperature**: the drive's own overall figure, the one it throttles on and the one
  CrystalDiskInfo shows. The individual sensors (*Temperature #1*, *#2*, …, often the controller) can read
  10–15 °C higher and are ignored, as are the drive's "Warning/Critical Temperature" values (limits, not
  readings). Default limit 65 °C; NVMe drives usually start throttling around 70–80 °C.
- **Hard disks (HDD):** a separate option with its own limit (default 50 °C), **off by default**. The
  hottest one counts, read every 10 seconds. Reading a disk's temperature spins it up, and
  LibreHardwareMonitor 0.9.6 doesn't check for that, so SysWarner checks first, without waking the disk:
  1. It asks Windows. A disk Windows has turned off (power plan: *Turn off hard disk after*) is skipped.
  2. Otherwise it asks the disk with the ATA command *CHECK POWER MODE*, the same one
     `smartctl -n standby` and CrystalDiskInfo use. A disk in standby (e.g. from its own spin-down timer)
     is skipped.
  3. Only a disk that answers *active* or *idle* is read. If the disk can't be asked (some USB enclosures
     and RAID controllers), Windows' answer decides.

  A sleeping disk shows as *asleep* in the menu and counts as within limits, since it's cooling down.
  The sensor report lists each disk's state. This depends on the disk, controller and driver, so the
  option stays off by default. To check it on your PC, put the disk to sleep, confirm with
  `smartctl -n standby`, run SysWarner for a few minutes, and check again (the disk's *Start_Stop_Count*
  shouldn't go up). When the service starts, LibreHardwareMonitor's first scan of the disks may wake them
  once.
- Unticking the GPU, SSD/NVMe or HDD warning also stops the service from reading those sensors at all.
  That's useful on laptops, where checking a sleeping dedicated GPU can keep it awake and use battery.

### Moving the folder

If you move the folder, the menu shows that the service or autostart entry *points to another folder*.
Choose Reinstall, or pick the autostart option again, to re-point it.

### Warnings

Every value has two limits, **warning** and **critical** (critical must be higher):

| Value | Warning | Critical |
|---|---|---|
| CPU temperature | 85 °C | 95 °C |
| GPU temperature | 85 °C | 95 °C |
| RAM usage | 90 % | 97 % |
| RAM temperature | 75 °C | 85 °C |
| SSD/NVMe temperature | 65 °C | 75 °C |
| HDD temperature (off by default) | 50 °C | 55 °C |

Each level has an **action**, chosen in Settings:

| Action | Popup |
|---|---|
| Show alert (default for warning) | Dismiss button works at once |
| Alert with delayed dismiss button | Dismiss button counts down and works after 10 seconds |
| Alert with no dismiss button (default for critical) | No Dismiss button; it closes by itself when the values are back to normal |

A value counts as high once it has stayed at or above a limit for *N* seconds (default 10). There is
**one warning for everything**: it lists every value that is high, each with its level
(`CRITICAL: CPU temperature is 96 °C (critical limit 95 °C)`).

- The popup uses the most insistent action that applies: the warning action, plus the critical action
  while anything is critical. A critical popup is darker red, titled *SysWarner CRITICAL*, and plays the
  Windows critical sound.
- **Reaching a critical limit warns at once**, even if you dismissed a warning seconds ago.
- Otherwise the warning appears when the first value goes high, then again every *M* minutes
  (default 10) while anything is still high.
- In between, an open popup is updated silently: no sound. That covers a second
  value going high a few seconds after the first, and changing numbers.
- If a value goes high while no popup is showing it (you dismissed it), a new warning appears straight
  away, but never sooner than one minute after the previous one.
- A level ends only when the value drops 3 °C or 3 % below that limit. A value cooling from critical
  to between the limits returns to the warning style and action, without a new sound. Sounds only play
  while something is actually over a limit.

The popup is always on top and doesn't steal focus. It can sit in the **bottom-right corner** (default),
at the **bottom center**, or in the **center of the screen**. It closes by itself within a second once
every value is 3 °C or 3 % below its warning limit. Missing sensor data (e.g. while the service
restarts) doesn't close it.

**Windows notification instead (off by default).** Settings can replace the popup with a Windows
notification (toast) that follows the same timing rules: the first value going high, a critical value,
a dismissed value after one minute, and the repeat interval. The actions and popup position then don't
apply. Windows handles notifications, so they can always be closed, aren't closed when the values
recover, aren't updated as the numbers change, and Do Not Disturb / Focus can hide them. The text is
cut at 255 characters.

## CPU and RAM temperatures need the PawnIO driver (bundled)

| Reading | Needs |
|---|---|
| RAM usage | nothing (the tray app reads it itself) |
| GPU, SSD/NVMe and HDD temperatures | the service |
| CPU and RAM temperatures | the service **and** the PawnIO driver |

LibreHardwareMonitor (0.9.5 and later) reads CPU temperatures, and the temperature sensors on memory
modules, through **PawnIO**, a signed kernel driver. The official, unmodified `PawnIO_setup.exe` (see `third_party/PawnIO/`) is copied next to
`SysWarner.exe`, and the tray's **PawnIO driver** menu runs it for you:

| Menu item | What happens (one UAC prompt) |
|---|---|
| Install PawnIO driver | `PawnIO_setup.exe -install -silent` |
| Update PawnIO driver to X | Shown when the bundled setup is newer than the installed driver: uninstall, then install |
| Uninstall PawnIO driver… | PawnIO's own registered quiet uninstaller (falls back to the bundled setup) |

- The SysWarner service is stopped while the driver changes and restarted afterwards, so it picks up
  the new driver straight away.
- Before running the setup with admin rights, SysWarner copies it to the admin's own temp folder,
  checks the copy's Authenticode signature (valid, and signed by `O=namazso`), and runs that copy.
  A tampered or swapped file is refused.
- If the setup reports that a restart is needed (exit code 3010), SysWarner tells you.
- PawnIO installs to `%ProgramFiles%\PawnIO`, not into the SysWarner folder. That's PawnIO's design;
  a kernel driver has to be registered system-wide.
- To update later, replace `PawnIO_setup.exe` with a newer official release; the menu then offers Update.
- If `PawnIO_setup.exe` is missing, the menu links to <https://pawnio.eu/>. RAM usage, GPU and drive temperatures work without it.

## Security

- **Service location:** the service runs as LocalSystem from wherever the exe sits. If non-admins can
  write to that folder, any of them could swap the exe and take over the PC. Before installing, SysWarner
  checks the exe, its folder and parent folders, and warns (default: No) if a non-admin account can
  modify them.
- **Pipe:** outbound-only. Authenticated users can read it but not create instances. The tray app accepts
  data only from the process that is actually the `SysWarner` service.
- The UAC helper (`--elevated <action> [arg]`) can run under a different account, for example when a
  standard user types an admin password. So it never touches HKCU; the tray app does that itself.
- An elevated settings save re-parses the JSON before writing it, so only valid settings ever land in
  the program folder.
- The service reads the settings file in its own folder, but only the GPU/drive on/off choices (which
  sensors to open) and *Keep SysWarner running*. Anyone who could write that file could also replace the
  exe in the same folder, so this adds no new risk.
- *Keep SysWarner running* starts SysWarner.exe with the logged-on user's own token, never as SYSTEM, so the
  tray app never gets more rights than the user has.

## Removing

Use **Remove SysWarner from this PC…**, then delete the folder. That removes the service and both Run
entries (and Task Manager's matching startup flags). It also asks whether to uninstall the PawnIO driver.
The default is No, because other tools such as FanControl or LibreHardwareMonitor may use it. Settings live inside the folder, so deleting the
folder removes them too. Nothing is left in `%APPDATA%` or anywhere else.

One per-user leftover: if another user enabled *Current user only* autostart, that entry is in their own
HKCU. It does nothing harmful once the exe is gone, but they can remove it by choosing
Start at login → Off before the folder is deleted.

## Project layout

```
src/SysWarner/
  Program.cs            entry point: tray / --service / --elevated <action>
  SysWarner.ico         program icon (exe and windows); generated by tools/make_icon.py
  Common/               shared constants, snapshot record, PawnIO detection
  Service/              Windows service: LibreHardwareMonitor reader + named-pipe server
  Setup/                service install (Win32 SCM), PawnIO install, Run keys, UAC helper,
                        folder ACL check, Authenticode check
  Tray/                 tray icon, pipe client, alert logic, popup, settings window
third_party/PawnIO/     official PawnIO_setup.exe (unmodified) + provenance notes
tools/make_icon.py      draws SysWarner.ico (Python + Pillow); run it again after changing the design
```
