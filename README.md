<img src="docs/images/icon.png" alt="Dysk icon" width="96" align="right">

# Dysk: Windows disk write monitor for SSD wear

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform: Windows 10/11](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![No telemetry](https://img.shields.io/badge/telemetry-none-brightgreen)

**Dysk is a free, open-source Windows tray app that shows which apps are writing to your SSD, warns you when one writes too much, and can throttle or stop it.**

Some background apps write to disk nonstop: log spam, cache rewrites, crash dumps. In late 2026 that included Razer's audio utility (`RzAppEngine.exe`, gigabytes per hour at idle), AMD Adrenalin (`atieclxx.exe`, `MmdDumps` driver dumps) and NVIDIA container services. Windows doesn't warn you. Your SSD's rated endurance (TBW) just drains. Dysk makes that visible and lets you act on it.

![Dysk dashboard: live disk writes, drive wear and apps sorted by data written in the last 24 hours](docs/images/dashboard.png)

## Features

- **Per-app disk activity:** live read/write speed and 24 h totals for every process, including **which files** each app writes.
- **Drive wear (TBW):** total bytes written for NVMe and SATA SSDs, as a share of the drive's rated endurance.
- **Alerts:** Windows notifications when an app crosses a limit, with one-click *Ignore*, *Always allow*, *Throttle*, *Kill* or *Make rule*.
- **Actions:** lower an app's disk I/O priority, cap its disk speed, suspend it or end it. Rules can lower priority or cap speed on their own; ending or suspending always asks you first.
- **Rule presets:** Relaxed, Balanced, Strict or Custom, chosen at first run, editable any time.
- **Known offenders:** ships with rules for apps and driver folders documented to write excessively.
- **Lightweight and private:** a single portable exe, no installer, no service, no network access, no account, no telemetry. Only one copy can run at a time.

## Screenshots

| App detail | Rules |
|---|---|
| ![Per-app history chart and the files an app writes most](docs/images/app-detail.png) | ![Rule list with the Balanced preset](docs/images/rules.png) |
| **Alerts** | **Rule editor** |
| ![Alert history with what each app wrote](docs/images/alerts.png) | ![Editing a rule: rate, 24 h total, action, cooldown](docs/images/rule-editor.png) |
| **First run** | **Settings** |
| ![Onboarding: choosing how watchful Dysk should be](docs/images/onboarding.png) | ![Settings: refresh rate, chart span, activity log, rated TBW](docs/images/settings.png) |

Screenshots use Dysk's built-in demo data, not a real machine.

## Install

1. Download `Dysk-x.y.z-win-x64.zip` from [Releases](../../releases) and unzip it anywhere.
2. Run `Dysk.exe`. Windows asks for administrator rights: per-app disk activity comes from Windows kernel tracing (ETW), which needs them.
3. **SmartScreen:** the exe isn't code-signed. Click *More info → Run anyway*, or [build it yourself](#build-from-source).
4. Pick a preset. Optionally let Dysk start with Windows (a scheduled task, so no admin prompt at each login).

Requires Windows 10 1809+ or Windows 11, x64. Launching Dysk again while it runs just brings up the open window.

## Presets

| Preset | Alerts for any app when | Known offenders |
|---|---|---|
| Relaxed | > 50 GB written in 24 h, or > 20 MB/s for 10 min | — |
| Balanced (default) | > 10 GB in 24 h, or > 5 MB/s for 5 min while you're away | alert at > 2 GB/24 h or > 2 MB/s for 3 min |
| Strict | > 3 GB in 24 h, or > 2 MB/s for 3 min while you're away | disk priority lowered automatically at > 1 GB/24 h or > 1 MB/s for 1 min |
| Custom | whatever you set | |

Some drivers write as `System`, which can't be targeted by app. For those, Balanced and Strict also watch **known folders** (e.g. AMD's `System32\AMD\MmdDumps`) and alert when one fills fast.

Safety rules:

- Dysk never acts on core Windows processes, service hosts (`svchost`), the desktop and shell (`dwm`, `explorer`), audio, Windows Update servicing, Microsoft Defender, or itself. For those it only reports.
- A rule can't end or suspend apps on its own. When one fires, Dysk asks you in the notification (*End it* / *Suspend it* / *Not now*).
- Ending or suspending only works on rules naming one specific app (by name or path), never "any app" or a wildcard.
- Apps Dysk suspended are resumed when Dysk exits.

## How it works

- **Per app:** Windows kernel file I/O events (ETW). These are writes *requested* by each app, with file names.
- **Per drive:** kernel disk I/O events, i.e. what *actually reached* the disk. Windows often credits cached writes to `System` here, so rules use the per-app numbers.
- **Drive wear:** NVMe health log "Data Units Written"; on SATA, SMART attribute 241/246 or the drive's Device Statistics log. Vendors differ, so treat SATA values as approximate. Hard drives have no TBW limit and are shown as such.
- **History:** 90 days of per-minute data in `%LocalAppData%\Dysk\dysk.db`, written once a minute, so Dysk's own wear is negligible.
- **Activity log** (optional, off by default): a per-minute CSV of what each app read and wrote, one file per day in `%LocalAppData%\Dysk\activity`.

## Rules file

Rules live in `%ProgramData%\Dysk\rules.json`. Only administrators can change that folder, because Dysk runs as admin and acts on what the rules say. Edit them in the app, import and export them, or edit the file from an elevated editor.

```json
{
  "preset": "Custom",
  "rules": [
    {
      "id": "razer-audio",
      "name": "Razer audio engine: cap when it goes wild",
      "enabled": true,
      "match": { "kind": "Name", "pattern": "RzAppEngine.exe" },
      "condition": { "direction": "Write", "rateMBps": 1, "sustainedFor": "00:02:00", "windowGB": null, "onlyWhenIdle": false },
      "action": { "kind": "CapRate", "capMBps": 0.5 },
      "cooldown": "01:00:00"
    }
  ]
}
```

- `match.kind`: `ExactPath`, `Name` (exe file name), `Glob` (`*` and `?`; full path if the pattern contains `\`), `Any`, or `Folder` (glob on the path of files written, e.g. `*\AMD\MmdDumps\*`; alert or ignore only). The most specific match wins; an `Ignore` rule silences everything else for that app.
- `condition`: a rate (`rateMBps` sustained for `sustainedFor`, at most 1 h) and/or a rolling 24 h total (`windowGB`). Everything you set must hold.
- `action.kind`: `Alert`, `LowerIoPriority`, `CapRate` (needs `capMBps`), `Suspend`, `Kill`, `Ignore`. `Suspend` and `Kill` need a `Name` or `ExactPath` match and always ask before acting.

If the file is broken, Dysk keeps the last good rules, renames the bad file to `rules.invalid-<time>.json` and tells you.

## Troubleshooting

### Microsoft Defender blocks Dysk ("reading memory" / access prevented)

Dysk reads other processes' details and drive health data, which Defender can flag on an unsigned app. When that happens, drive wear may show as unavailable, app actions may fail, or Dysk may stop working.

1. Open **Windows Security → Virus & threat protection → Protection history**.
2. Find the blocked action for `Dysk.exe`, expand it and choose **Actions → Allow on device**.
3. If it keeps happening, add `Dysk.exe` under **Virus & threat protection settings → Exclusions**. If *Controlled folder access* is on, also add it under **Ransomware protection → Allow an app through Controlled folder access**.
4. Restart Dysk.

### Per-app activity is empty

Dysk needs administrator rights to trace disk activity. Start it with *Run as administrator*. Check `%LocalAppData%\Dysk\logs` for errors.

## FAQ

### How do I see which app is writing to my SSD on Windows?

Run Dysk and sort the dashboard by *Writing now* or *Written, 24 h*. Double-click (or press Enter on) an app to see its history and the exact files it writes. Task Manager and Resource Monitor show current rates only; Dysk keeps history and per-file totals.

### Is the Razer, AMD or NVIDIA software wearing out my SSD?

It can. Dysk's Balanced preset alerts on documented offenders (Razer `RzAppEngine.exe`, AMD `atieclxx.exe` and `MmdDumps` driver dumps, NVIDIA `NVDisplay.Container.exe`) as soon as they pass 2 GB a day. The app detail page shows what they write and where.

### How much SSD life (TBW) have I used?

Dysk reads total bytes written from each SSD. Enter the drive's rated TBW from its spec sheet in Settings and the dashboard shows the percentage used.

### Why does Dysk need administrator rights?

Per-process disk activity comes from Windows kernel event tracing, which only administrators can start. Dysk makes no network connections.

### Does Dysk slow down my PC or wear the disk itself?

No. It aggregates events in memory and writes a small SQLite file once a minute.

### Can I stop an app from writing so much?

Yes: lower its disk priority or cap its disk speed (MB/s), from the app page, an alert, or automatically with a rule. You can also suspend or end it; Dysk never does that without asking. The real fix is usually the vendor's update or turning off the feature; Dysk shows the hint when it knows one.

## Build from source

```powershell
dotnet build Dysk.sln
dotnet test Dysk.sln                     # tests needing admin are skipped unless elevated
./build/publish.ps1 -Version 0.1.0       # artifacts/Dysk-0.1.0-win-x64.zip
```

Needs the .NET 10 SDK (or Visual Studio 2026). `tools/DiskHog` writes at a set rate to trigger rules; `tools/CollectorProbe` (admin) prints top writers and, with `--smart`, drive wear.

## Contributing

Know an app or driver that hammers disks? Add it to [`known-offenders.json`](src/Dysk.Core/Rules/Presets/known-offenders.json) or [`known-folders.json`](src/Dysk.Core/Rules/Presets/known-folders.json) with a source link. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE)
