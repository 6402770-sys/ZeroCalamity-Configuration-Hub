# Architecture

## Projects

| Project | Target | Role |
|---|---|---|
| `src/Zero.ConfigManager.Core` | `net10.0` | Class library, no UI types. All logic and the embedded `Data/registry.json` and `Data/presets.json`. |
| `src/Zero.ConfigManager.App` | `net10.0-windows` | WPF executable: MVVM (CommunityToolkit.Mvvm), DI composition root, ZERO theme (`Themes/Tokens.xaml` is the only place for colors and sizes). |
| `tools/Zero.ConfigManager.Extractor` | console | Dev-time: reads `.tmod` files with System.Reflection.MetadataLoadContext, writes metadata, builds the registry, validates presets. |
| `tests/Zero.ConfigManager.Tests` | xUnit | Temp directories and fixture configs only. |

Package versions are central in `Directory.Packages.props`; shared properties (nullable, version 1.0.0) in `Directory.Build.props`.

## Core modules

| Folder | Responsibility |
|---|---|
| `AppData` | `AppPaths` (`%LOCALAPPDATA%\ZeroConfigManager\{Backups,Profiles,Logs,settings.json}`), `AppSettings` (manual paths, backup retention default 50, apply-when-closed default on, last active profile), `AppSettingsStore`, internal `AtomicFile`. |
| `Discovery` | `SteamLocator`, `TmlInstallLocator`, `TmlSaveDirResolver`, `InstalledModScanner`, `TmodHeaderReader`, `VdfParser`, `DiscoveryService` (combines them into a `DiscoveryResult` with mod status, config file state and problems), `TmlEnvironment` (resolved paths used by the rest). |
| `Registry` | `CompatibilityRegistry`, `RegistryLoader` (validates and loads the embedded registry), models (`RegistryMod`, `RegistryConfig`, `RegistrySetting`, `SettingRef`). |
| `Configs` | `ModConfigDocument` (parsed `JsonNode`, preserves unknown properties), `ConfigStore` (documents and effective values: file value, else registry default), `SettingValidator`, `SettingValueConverter`, `ConfigWatcher` (external changes). |
| `Changes` | `ConfigChange` (Set or Remove), `PendingChangeSet` (staged edits), `ChangePlanner`/`ChangePlan` (preview: change, unchanged, skipped mod missing, file corrupt, invalid value), `ChangePlanExecutor`, `DeferredApplyCoordinator`. |
| `Transactions` | `ConfigTransactionService`, the only component that writes config files. |
| `Backups` | `BackupStore` (sets with manifest and SHA-256, retention pruning, never deletes the last valid set), `BackupService` (create, list, validate, delete, restore through the transaction). Kinds: Auto, Manual, Full. |
| `Presets` | `PresetLoader`, `PresetEngine` (plan, apply, active-preset detection). |
| `Profiles` | `ProfileService` (CRUD, export, import preview, apply), `DefaultsService` (reset to default), `ProfileDocument`. See [PROFILE_FORMAT.md](PROFILE_FORMAT.md). |
| `ServerConfig` | `ServerConfigDefinition` (embedded `Data/server-registry.json` + the presets `server-config/presets/{relaxed,standard,challenge}.json`), `ServerPreset` (one preset: `_meta`, validated desired state), `DesiredServerConfig` (validation, `_reasons`), `ServerConfigPlanner` (declarative per-file plan, deterministic property order), `ServerConfigService` (`Presets`, `Plan(presetId)`, `ApplyAsync(presetId)`, `DetectActive()` through `WriteRawAsync`, backup reason "Server preset <NAME>"). Shared by the app and `Extractor server-config`. |
| `Process` | `GameProcessMonitor` (polls every 2 s), `GameProcessDetector`, `IProcessProbe`/`SystemProcessProbe`. |

## Data flow

```
Discovery (Steam, save dir, enabled.json, .tmod)  ->  ModAvailability / TmlEnvironment
Registry (registry.json)  ->  ConfigStore (reads ModConfigs\*.json, effective values)
UI edits / preset / profile / reset  ->  PendingChangeSet or ChangePlan
Apply  ->  ConfigTransaction  ->  BackupStore (backup set)  ->  files  ->  ConfigStore reload
```

Presets, profiles and "reset to default" are all expressed as changes planned against the current store state, so
they share the same preview and the same write path as manual edits.

## Write pipeline

`ConfigTransactionService` runs: refuse if the game is running; group changes by file; reload from disk; validate every
change against the registry (unknown settings, types, ranges, options); create one backup set of all affected files
(files that did not exist are recorded); re-check the game is not running; write a temp file next to each target and
atomically replace it; re-read each file and verify content (and that it parses); on any failure restore every touched
file from the backup set. Results: `Success`, `BlockedGameRunning`, `ValidationFailed`, `Failed`, `RolledBack`.
Only plain `.json` files from the registry's allowed set inside `ModConfigs` can be targeted.

## tModLoader semantics

- tModLoader writes only non-default values: a missing property means the registry default, a missing file means all defaults.
- Setting a value equal to the default is allowed. Resetting a setting is a `Remove`: the property is deleted.
- Enums are integers unless the registry setting has `enumAsString`.
- Config files are edited at property level on the parsed `JsonNode`; files are never rebuilt.

## Running-game detection and deferred apply

`GameProcessDetector` treats a process as the game when it is named `tModLoader`, is a `dotnet` process whose main
window title starts with `tModLoader` or `Terraria`, or has its main module under the tModLoader install dir. While the
game runs, the UI is read-only for writes and edits stay in `PendingChangeSet`. When the state changes from running
to stopped and `ApplyPendingWhenGameCloses` is on, `DeferredApplyCoordinator` applies the pending set through the
transaction; applied changes leave the set, other outcomes keep them staged.

## DI composition (App)

`App.xaml.cs` registers everything as singletons (paths, registry, presets, settings store, discovery services,
`ConfigStore`, `ConfigWatcher`, backups, `GameProcessMonitor`, `ConfigTransactionService` as `IConfigTransaction`,
`DeferredApplyCoordinator`, `PresetEngine`, `ProfileService`, `DefaultsService`), plus UI services (dispatcher, toast,
dialog, shell, navigation, page factory, `AppState`, `AppController`) and view models (page view models are transient).
Process access and Windows registry access sit behind `IProcessProbe` and `IRegistryReader` so tests can fake them.

## Testing

xUnit tests in `tests/Zero.ConfigManager.Tests` cover backups, config store, discovery, document editing, presets and
profiles, process monitoring and deferred apply, registry loading, transactions (including fault injection after each
written file to test rollback) and validation. They use temp directories and fixtures and never touch the real
`Documents\My Games\Terraria` tree.
