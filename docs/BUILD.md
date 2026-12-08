# Build, test, run, release

## Prerequisites

- Windows 11 x64.
- A .NET SDK able to target `net10.0` / `net10.0-windows`: SDK 10 or 11 (this repository was built with SDK 11.0.100).
- tModLoader installed through Steam, only for the extractor (and for trying the app on real data).

## Commands

Run from the repository root.

| Task | Command |
|---|---|
| Build | `dotnet build ZeroConfigManager.slnx -c Debug` |
| Test | `dotnet test ZeroConfigManager.slnx` (Core tests + App view model tests) |
| Run the app | `dotnet run --project src/Zero.ConfigManager.App` |
| Extract mod metadata | `dotnet run --project tools/Zero.ConfigManager.Extractor -- --out tools/extracted` |
| Rebuild the registry | `dotnet run --project tools/Zero.ConfigManager.Extractor -- build-registry` |
| Release | `dotnet publish src/Zero.ConfigManager.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/release` |

The extractor and `build-registry` are developer tools; see [CONFIGURATION_SUPPORT.md](CONFIGURATION_SUPPORT.md#how-to-add-support-for-another-setting) and `tools/README.md`.

## Outputs

- Debug build: `bin\Debug\net10.0[-windows]\` under each project.
- Release: single-file, self-contained win-x64 output in `artifacts/release/` (the executable is `Zero.ConfigManager.App.exe`; the name may be adjusted). The App project turns on `EnableCompressionInSingleFile` whenever `PublishSingleFile` is true, so the bundled assemblies are compressed (smaller exe, slightly slower first start); the WPF native DLLs stay next to the exe.
- Extractor: `tools/extracted/<Mod>.json` and `tools/extracted/_registry_report.md`.
- Registry and presets: `src/Zero.ConfigManager.Core/Data/registry.json` and `presets.json` (embedded in Core).

## Sandbox options (testing and support)

The app accepts two command-line options so it can run against throw-away folders instead of the real game and app data:

| Option | Effect |
|---|---|
| `--data-root <folder>` | Replaces `%LOCALAPPDATA%\ZeroConfigManager` for everything the app owns: `settings.json`, `Profiles`, `Backups`, `Logs` and `pending.json`. The folder is created when missing. A sandbox with its own data root has its own single-instance lock, so it can run next to the normal app. |
| `--save-dir <folder>` | Forces the tModLoader save folder (the one that contains `ModConfigs` and `Mods\enabled.json`), like the Browse button in Settings but never written to `settings.json`. It wins over a folder saved in Settings. |

Both accept `--option value` and `--option=value`. While either is active a small **Sandbox** chip is shown at the bottom of the navigation rail (its tooltip lists the folders in use). Example:

```
dotnet run --project src/Zero.ConfigManager.App -- --data-root C:\Temp\zcm\data --save-dir C:\Temp\zcm\save
```

Steam is still detected normally (read-only), so mods installed in your real workshop folder count as installed; only the folders above are redirected. Copy a few `ModConfigs\*.json` files and a `Mods\enabled.json` into the sandbox save folder to try the app without touching `Documents\My Games\Terraria`.

## Troubleshooting

- Restore fails on a `net10.0` targeting pack: the pack is downloaded on first restore, so internet access is needed once.
- The extractor finds no mods: tModLoader and the modpack must be installed (Steam workshop and `Documents\My Games\Terraria\tModLoader`). Use `--install-dir`, `--save-dir` or `--workshop-dir`, or `--all` to include disabled mods.
- Tests never touch real game folders: they use temp directories and fixture configs only. `tests/Zero.ConfigManager.App.Tests` runs the real view models and Core services on a temp sandbox (same layout as the options above) with fake dialogs, toasts, game monitor and Documents folder.
- `build-registry` exits with code 1 when a preset override does not match a registry setting; fix `presets.json` and rerun.
