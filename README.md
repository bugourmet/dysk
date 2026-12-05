# Dysk

**See what is silently wearing out your disk.**

Some apps write to your SSD nonstop for no good reason: log spam, cache rewrites, telemetry. In late 2026 that included Razer's audio utility (gigabytes per hour at idle), AMD Adrenalin (`atieclxx.exe`) and NVIDIA's container services. Nothing tells you; your drive's endurance (TBW) just drains.

Dysk is a small, free, open-source Windows tray app that:

- tracks how much **every app** reads and writes, live and over time, including **which files**;
- **alerts** you when an app crosses limits you choose;
- can **lower an app's disk priority, cap its disk speed, suspend it or end it**, only when you ask or a rule you enabled says so;
- shows your drives' **total bytes written** (NVMe and most SATA SSDs).

No telemetry, no network access, no account.

## Install

1. Download `Dysk-x.y.z-win-x64.zip` from [Releases](../../releases) and unzip it anywhere.
2. Run `Dysk.exe`. Windows asks for administrator rights: Dysk needs them to read per-app disk activity (Windows kernel tracing).
3. **SmartScreen warning:** the exe isn't code-signed (it's a hobby project). Click *More info → Run anyway*, or build it yourself (below).
4. Pick a preset in the first-run wizard. Optionally let Dysk start with Windows: it uses a scheduled task, so there's no admin prompt at each login.

Requires Windows 10 1809+ or Windows 11, x64.

## Presets

| Preset | Alerts any app when | Known offenders |
|---|---|---|
| Relaxed | > 50 GB written in 24 h, or > 20 MB/s for 10 min | — |
| Balanced (default) | > 10 GB in 24 h, or > 5 MB/s for 5 min while you're away | alert at > 2 GB/24 h or > 2 MB/s for 3 min |
| Strict | > 3 GB in 24 h, or > 2 MB/s for 3 min while you're away | disk priority lowered automatically at > 1 GB/24 h or > 1 MB/s for 1 min |
| Custom | whatever you set | |

When an alert fires you get a notification with **Ignore / Always allow / Throttle / Kill / Make rule…**. "Always allow" and "Throttle" are saved as rules.

Some drivers write as `System`, which can't be targeted by app. For those, Balanced and Strict also watch **known folders** (e.g. AMD's `System32\AMD\MmdDumps` driver dumps) and alert when one fills fast. You can add your own with a rule that matches *files written in folder*.

Dysk never suspends, ends, throttles or caps core Windows processes (`System`, `csrss`, `lsass`, …) or itself; for those it only reports.

## Rules file

Rules live in `%LocalAppData%\Dysk\rules.json` and can be edited by hand, shared, imported and exported. Example:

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

- `match.kind`: `ExactPath`, `Name` (exe file name), `Glob` (`*` and `?`; matched against the file name, or the full path if the pattern contains `\`), `Any`, or `Folder` (a glob on the path of files written, e.g. `*\AMD\MmdDumps\*`; alert or ignore only). The most specific matching kind wins; an `Ignore` rule silences everything else for that app.
- `condition`: a rate (`rateMBps` sustained for `sustainedFor`, at most 1 h) and/or a rolling 24 h total (`windowGB`). Everything you set must hold.
- `action.kind`: `Alert`, `LowerIoPriority`, `CapRate` (needs `capMBps`), `Suspend`, `Kill`, `Ignore`.

If the file is broken, Dysk keeps the last good rules, renames the bad file to `rules.invalid-<time>.json` and tells you.

## How it measures

- **Per app:** Windows kernel file I/O events (ETW). These are writes *requested* by each app, with file names.
- **Per drive:** kernel disk I/O events. These are what *actually reached* the disk. Windows often credits cached writes to "System" here, which is why rules use the per-app numbers.
- **Drive wear:** NVMe health log "Data Units Written", or SATA SMART attribute 241/246. Vendors differ, so treat SATA values as approximate.
- Dysk keeps 90 days of per-minute history in `%LocalAppData%\Dysk\dysk.db` and writes to disk once a minute, so its own wear is negligible.
- Optional (off by default, Settings → *Log app disk activity*): a per-minute CSV of what each app read and wrote, one file per day in `%LocalAppData%\Dyskctivity`.
- SATA drives: Dysk reads SMART attribute 241/246, or the drive's *Device Statistics* log when 241 is missing (common on HDDs).

## Build

```powershell
dotnet build Dysk.sln
dotnet test Dysk.sln                     # tests needing admin are skipped unless elevated
./build/publish.ps1 -Version 0.1.0       # artifacts/Dysk-0.1.0-win-x64.zip
```

Tools for testing: `tools/DiskHog` writes at a set rate (`--rate 5 --duration 60`) so you can trigger rules; `tools/CollectorProbe` (run as admin) prints the top writers every 5 s, and `--smart` prints drive wear.

## Contributing

Know an app that hammers disks? Add it to [`src/Dysk.Core/Rules/Presets/known-offenders.json`](src/Dysk.Core/Rules/Presets/known-offenders.json) with a source link. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

MIT
