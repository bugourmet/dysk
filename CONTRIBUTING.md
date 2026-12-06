# Contributing

## Known offenders

Add an entry to `src/Dysk.Core/Rules/Presets/known-offenders.json`:

```json
{
  "exeName": "Example.Service.exe",
  "vendor": "Example Corp",
  "notes": "What it does, how much it writes, and a source link (forum thread, article, vendor ack).",
  "fixHint": "Optional: a fix users can apply (update version, setting to turn off)."
}
```

- `exeName` is the exact file name shown in Task Manager → Details.
- Include a source. Entries without evidence won't be merged.
- Run `dotnet test`: preset tests check every entry.

## Known folders

Some writers show up only as `System` (a kernel driver), so Dysk can't match them by app. Add the folder they fill to `src/Dysk.Core/Rules/Presets/known-folders.json`:

```json
{
  "pattern": "*\\Vendor\\Logs\\*",
  "name": "Vendor driver logs",
  "vendor": "Vendor",
  "notes": "What writes there and how much, with a source link.",
  "fixHint": "Optional: how to stop it."
}
```

- `pattern` is a glob on the full path of written files (`*` and `?`). Keep it specific.
- Balanced and Strict alert on these folders; Dysk never acts on `System`.

## Code

- .NET 10, C#, WPF (WPF-UI). `Dysk.Core` must stay UI-free.
- Test first: add a failing test in `tests/`, then the code.
- Tests that need admin use `[ElevatedFact]` and are skipped otherwise. Set `DYSK_FORCE_ELEVATED_TESTS=1` to run them against your own child processes without admin.
- Dev runs: build with `-p:NoElevate=true` to skip the admin manifest, and set `DYSK_DATA_DIR` to keep test data out of `%LocalAppData%\Dysk`. Disk tracing still needs admin. Only one Dysk runs per machine, so close your normal copy first. Rules go to the admin-only `%ProgramData%\Dysk` only when running as admin without `DYSK_DATA_DIR`; otherwise they stay in the data folder.
- Demo mode: `DYSK_DEMO=1` runs on synthetic data (no tracing, no admin, actions do nothing) in a throwaway folder. Use it for README screenshots in `docs/images/` so no real paths leak.
- App icon: `python build/make-icon.py` (needs Pillow) regenerates `src/Dysk.App/Assets/dysk.ico` and `docs/images/icon.png`.
