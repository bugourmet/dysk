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

## Code

- .NET 10, C#, WPF (WPF-UI). `Dysk.Core` must stay UI-free.
- Test first: add a failing test in `tests/`, then the code.
- Tests that need admin use `[ElevatedFact]` and are skipped otherwise. Set `DYSK_FORCE_ELEVATED_TESTS=1` to run them against your own child processes without admin.
- Dev runs: build with `-p:NoElevate=true` to skip the admin manifest, and set `DYSK_DATA_DIR` to keep test data out of `%LocalAppData%\Dysk` (a dev copy with its own `DYSK_DATA_DIR` can run next to your normal Dysk). Disk tracing still needs admin.
