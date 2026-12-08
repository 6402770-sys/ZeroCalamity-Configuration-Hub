# Plan

Status legend: [ ] todo, [x] accepted. Spec: `docs/SPEC.md`.

1. [x] **Scaffold + Extractor** (Medium). Solution `ZeroConfigManager.slnx` with the four projects from SPEC §4,
   shared `Directory.Build.props` (nullable, implicit usings, warnings as errors off, LangVersion latest),
   central package versions. Extractor: parse `.tmod` (header, file table, deflate), load mod DLL with
   MetadataLoadContext (resolve tModLoader.dll + Libraries), find `ModConfig` subclasses, read scope from the
   `Mode` getter IL, dump fields/properties with attributes, enum members, `StringEnumConverter`, and
   `en-US` localization labels/tooltips. Verify: `dotnet build` passes; extractor run on installed mods writes
   `tools/extracted/*.json`.
2. [x] **Registry curation** (orchestrator). From extractor output, write `Core/Data/registry.json` (client-side,
   non-gameplay settings, categorized) and `Core/Data/presets.json`.
3. [x] **Core engine** (Careful). Discovery, ModConfigDocument, validation, ConfigStore, ConfigTransaction,
   BackupService, GameProcessMonitor, ConfigWatcher, AppPaths/AppSettings, PendingChangeSet + tests.
4. [x] **Presets + profiles** (Medium). PresetEngine, ProfileService, import/export/preview + tests.
5. [x] **WPF app** (Careful). Theme tokens, controls, all pages, DI, logging, toasts, dialogs, deferred apply.
6. [x] **Docs + release** (Light). README, ARCHITECTURE, CONFIGURATION_SUPPORT, PERFORMANCE_PRESETS,
   PROFILE_FORMAT, BUILD; `dotnet publish` self-contained single-file win-x64 to `artifacts/release`.
