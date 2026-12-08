# HANDOFF — ZERO Configuration Manager

Read first: `CLAUDE.md`, `docs/PLAN.md`, `docs/SPEC.md`, `docs/UI.md`, `filemap.md`.
Initial commit 80bd3a2 on main; the follow-up round below is not committed yet. Talk to the user in Spanish; code/docs in English.

## State (2026-12-08): all PLAN tasks done + follow-up round done
- Registry: 52 mods, 60 configs, 529 client-side settings (generated: `Extractor build-registry`). Presets: 5 x 39 overrides.
- Core: discovery, transactional writes with backup/verify/rollback, backups, process monitor, deferred apply, presets, profiles,
  defaults, pending-change persistence (`pending.json`), path casing helper. App: all pages.
- Tests (`dotnet test ZeroConfigManager.slnx`): Core 170 + App view models 85 + Extractor 33, all green. The App tests run the real view models and
  Core services on a temp sandbox (`tests/Zero.ConfigManager.App.Tests/Support`) with fake dialogs/toasts/game monitor.
- Sandbox options: `--data-root <dir>` and `--save-dir <dir>` (see `docs/BUILD.md`); a "Sandbox" chip shows in the nav rail.
- Release: `artifacts/release/Zero.ConfigManager.App.exe` (self-contained single file, compressed: 61.7 MB, was 133.1 MB).
  Smoke-launched with sandbox args for 10 s: no log errors or warnings.
- Visual check screenshots: `%TEMP%\claude\s\145532742178\scratchpad\{final,part2,fixes}`.

## Done in the follow-up round
- Pending changes persist to `<data root>\pending.json` (debounced 300 ms, atomic write) and are restored at startup
  (entries that are stale, invalid or no-ops are dropped; toast "Restored N pending changes").
- Dialog Danger confirm button uses the ErrorSoft hover overlay (page Danger buttons already did).
- Discovered Steam/install/save paths use the on-disk casing (`PathCasing`).
- Settings page explains that ModConfigs always follows the save folder.
- `EnableCompressionInSingleFile` is on for single-file publishes.

## Open follow-ups (not done)
- None known. Ideas: an STA/UI-level test for XAML hover states; a way to hide Steam in sandbox mode (the real workshop folder is
  still scanned for installed mods, only the save folder and app data are redirected).

## Decisions
- CommunityToolkit.Mvvm; Microsoft.Extensions.* pinned 10.0.15; built with SDK 11, targets net10.0.
- tModLoader omits defaults: missing property = default; reset = remove property. Enums written as ints.
- Gameplay/server/debug settings excluded; unsupported types (Color, Vector2, lists, definitions) skipped.
- FancyLighting presets: explicit values + QualityPreset Custom(10) for POTATO/LOW/HIGH, 50 MEDIUM, 60 ULTRA.
- Never apply/restore against the user's real ModConfigs during testing (use `--data-root` / `--save-dir` or the test sandbox).
- `AppComposition.AddZeroServices` is the single DI registration list (app and tests); tests register fakes after it (last wins).
- Profiles speak for every config of every installed mod: applying one resets unlisted settings of those configs to default.

## Server page in the app (2026-12-08, not committed)
- New nav item "Server" (MANAGE, after Profiles) = `ServerViewModel` + `Views/ServerPage.xaml`: status chip, differences per mod/config (current -> desired, Spanish reason,
  "Reload required", "Reset to default"), collapsed "Already as desired", Apply (confirm dialog, disabled while the game runs), Open ModConfigs folder, notes for Begone, Evil! and the group decision.
- Plan logic moved to Core (`src/Zero.ConfigManager.Core/ServerConfig/`); the Extractor tool uses it too (output unchanged; plan on the real folder = 0 changes).
  `ServerConfigService.ApplyAsync` writes via `ConfigTransactionService.WriteRawAsync(..., additionalAllowed: managed server files)` -> game-running block,
  backup set "Server config ZERO", atomic write, verify, rollback; Backups page restores work for these files.
- Embedded data: `server-config/zero-server-config.json` (single source, linked into Core as `Data/server-config.json`, now with `_reasons`) and `Core/Data/server-registry.json`
  (generated: `Extractor server-config export-registry`; regenerate after re-extracting mods). Mods not installed (`ModAvailability.IsNotInstalled`) are skipped and never get a file.
- Tests: Core 170 (+9 ServerConfigService), App 85 (+8 ServerViewModel), Extractor 33. Screenshots in the session scratchpad `server` folder.
- Next: user/group review; commit when approved.

## Server config (2026-12-08, not committed) — APPLIED to the real save dir 13:04 after orchestrator review
- Backup: `%LOCALAPPDATA%\ZeroConfigManager\ServerConfigBackups\20261208-130450` (restore with `server-config restore <dir>`).
- Re-plan after apply: 0 changes. Pending for the user: `/spread` once per world; group to confirm `BossFightLives` (Vanilla).
### Phase 1 notes
- New `server-config validate|plan|apply|restore` subcommand in the Extractor (`tools/Zero.ConfigManager.Extractor/ServerConfig/`),
  desired file `server-config/zero-server-config.json` (40 property changes in 10 files), tests `tests/Zero.ConfigManager.Extractor.Tests` (33).
- Decisions + full table (434 keys) in `docs/CONFIGURACION_SERVIDOR.md` (Spanish). Core got `InternalsVisibleTo` Extractor;
  RegistryBuilder `Num/EnumDefault/TryConvertDefault` are now internal static.
- Verified on a temp copy (apply/re-plan 0/restore byte-identical) and a dedicated server launch to "Choose World". No multiplayer sync test.
- Next: orchestrator/user review (esp. DefinitiveMultiplayer `BossFightLives`), then `server-config apply` on the real save dir with
  the game closed; run `/spread` once per world (Begone, Evil!).
