# ZERO Configuration Manager

Stack: C# / .NET 10 (`net10.0`, WPF on `net10.0-windows`), built with the installed .NET SDK 11. MVVM via CommunityToolkit.Mvvm, System.Text.Json, MS DI + Logging, xUnit.

## Commands
- Build: `dotnet build ZeroConfigManager.slnx -c Debug`
- Test: `dotnet test ZeroConfigManager.slnx`
- Run app: `dotnet run --project src/Zero.ConfigManager.App`
- Extract mod config metadata: `dotnet run --project tools/Zero.ConfigManager.Extractor -- --out tools/extracted`
- Release: `dotnet publish src/Zero.ConfigManager.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/release`

## Rules
- Never invent mod settings. Every setting in `src/Zero.ConfigManager.Core/Data/registry.json` comes from extractor output of an installed mod and a `ClientSide` config.
- Never write to the real `Documents\My Games\Terraria` tree from tests; tests use temp dirs and fixtures only.
- All config writes go through `ConfigTransaction` (validate → backup → temp → replace → verify → rollback). Edit properties on the parsed `JsonNode`; never rebuild a config file, preserve unknown properties.
- tModLoader omits default values in config files: missing property = registry default; missing file = all defaults.
- Enums are written as integers unless the registry setting has `enumAsString: true`.
- Core has no WPF references; UI logic lives in ViewModels; colors/spacing only from `Themes/Tokens.xaml`.
- Code and docs in English.

## Pointers
- Spec: `docs/SPEC.md` · Plan/status: `docs/PLAN.md` · File index: `filemap.md` (update it when adding/moving files).
