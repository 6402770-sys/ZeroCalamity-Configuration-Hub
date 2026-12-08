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
| Test | `dotnet test ZeroConfigManager.slnx` |
| Run the app | `dotnet run --project src/Zero.ConfigManager.App` |
| Extract mod metadata | `dotnet run --project tools/Zero.ConfigManager.Extractor -- --out tools/extracted` |
| Rebuild the registry | `dotnet run --project tools/Zero.ConfigManager.Extractor -- build-registry` |
| Release | `dotnet publish src/Zero.ConfigManager.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/release` |

The extractor and `build-registry` are developer tools; see [CONFIGURATION_SUPPORT.md](CONFIGURATION_SUPPORT.md#how-to-add-support-for-another-setting) and `tools/README.md`.

## Outputs

- Debug build: `bin\Debug\net10.0[-windows]\` under each project.
- Release: single-file, self-contained win-x64 output in `artifacts/release/` (the executable is `Zero.ConfigManager.App.exe`; the name may be adjusted).
- Extractor: `tools/extracted/<Mod>.json` and `tools/extracted/_registry_report.md`.
- Registry and presets: `src/Zero.ConfigManager.Core/Data/registry.json` and `presets.json` (embedded in Core).

## Troubleshooting

- Restore fails on a `net10.0` targeting pack: the pack is downloaded on first restore, so internet access is needed once.
- The extractor finds no mods: tModLoader and the modpack must be installed (Steam workshop and `Documents\My Games\Terraria\tModLoader`). Use `--install-dir`, `--save-dir` or `--workshop-dir`, or `--all` to include disabled mods.
- Tests never touch real game folders: they use temp directories and fixture configs only.
- `build-registry` exits with code 1 when a preset override does not match a registry setting; fix `presets.json` and rerun.
