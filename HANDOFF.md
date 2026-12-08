# HANDOFF — ZERO Configuration Manager

Read first: `CLAUDE.md`, `docs/PLAN.md`, `docs/SPEC.md`, `docs/UI.md`, `filemap.md`.
Commits on main: 80bd3a2 (app), c7e7fb7 (sandbox/tests/fixes), 9f85b82 (server-config tool + applied ZERO server
settings), 0205654 (Server page in the app). Talk to the user in Spanish; code/docs in English (server-config docs and
`_reasons` in Spanish).

## IN PROGRESS (2026-12-08): server-side PRESETS — worker was running, NOT committed
User asked for server presets: RELAXED (more comfort) / STANDARD (= current desired state, unchanged) / CHALLENGE (fewer
conveniences). Hard rules for all: no boss/enemy stats, AI, loot probabilities, difficulty/Revengeance, world gen,
progression; UsefulNPCs martian/oldChampion off, ImproveGame WorldFeaturePanel off and NoBiomeSpread false everywhere;
CHALLENGE only removes conveniences (never buffs enemies). Planned layout: `server-config/presets/{relaxed,standard,challenge}.json`
embedded in Core; `server-config ... --preset <id>`; `ServerConfigService.Plan/ApplyAsync(presetId)` + `DetectActive()`;
Server page with 3 preset cards (Performance-card style, ACTIVE chip, "Custom" when none matches); Spanish comparison
table in `docs/CONFIGURACION_SERVIDOR.md`; screenshots to `%TEMP%\claude\s\145532742178\scratchpad\serverpresets\`.
If the session was cut: check `git status` / those files; finish or re-delegate; then review RELAXED/CHALLENGE values
against the hard rules, run `dotnet test ZeroConfigManager.slnx`, `server-config plan --preset standard` on the REAL save
dir must report 0 changes (read-only), republish exe, ask the user before committing.
The real ModConfigs currently hold STANDARD (applied 13:04, backup `%LOCALAPPDATA%\ZeroConfigManager\ServerConfigBackups\20261208-130450`).

## State (2026-12-08): all PLAN tasks done + follow-up round done
- Registry: 52 mods, 60 configs, 529 client-side settings (generated: `Extractor build-registry`). Presets: 5 x 39 overrides.
- Core: discovery, transactional writes with backup/verify/rollback, backups, process monitor, deferred apply, presets, profiles,
  defaults, pending-change persistence (`pending.json`), path casing helper. App: all pages.
- Tests (`dotnet test ZeroConfigManager.slnx`): Core 186 + App view models 89 + Extractor 35, all green. The App tests run the real view models and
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
- Embedded data: `server-config/presets/*.json` (one source per preset, linked into Core as `Data/server-presets.<id>.json`, with `_reasons`; was `zero-server-config.json`) and `Core/Data/server-registry.json`
  (generated: `Extractor server-config export-registry`; regenerate after re-extracting mods). Mods not installed (`ModAvailability.IsNotInstalled`) are skipped and never get a file.
- Tests: Core 170 (+9 ServerConfigService), App 85 (+8 ServerViewModel), Extractor 33. Screenshots in the session scratchpad `server` folder.
- Next: user/group review; commit when approved.

## Server config (2026-12-08, not committed) — APPLIED to the real save dir 13:04 after orchestrator review
- Backup: `%LOCALAPPDATA%\ZeroConfigManager\ServerConfigBackups\20261208-130450` (restore with `server-config restore <dir>`).
- Re-plan after apply: 0 changes. Pending for the user: `/spread` once per world; group to confirm `BossFightLives` (Vanilla).
### Phase 1 notes
- New `server-config validate|plan|apply|restore` subcommand in the Extractor (`tools/Zero.ConfigManager.Extractor/ServerConfig/`),
  desired file `server-config/presets/standard.json` (40 property changes in 10 files), tests `tests/Zero.ConfigManager.Extractor.Tests` (33).
- Decisions + full table (434 keys) in `docs/CONFIGURACION_SERVIDOR.md` (Spanish). Core got `InternalsVisibleTo` Extractor;
  RegistryBuilder `Num/EnumDefault/TryConvertDefault` are now internal static.
- Verified on a temp copy (apply/re-plan 0/restore byte-identical) and a dedicated server launch to "Choose World". No multiplayer sync test.
- Next: orchestrator/user review (esp. DefinitiveMultiplayer `BossFightLives`), then `server-config apply` on the real save dir with
  the game closed; run `/spread` once per world (Begone, Evil!).

## Server presets (2026-12-08, not committed)
- Three presets, one JSON each in `server-config/presets/`: **RELAXED** (comfort 3), **STANDARD** (= the previously applied desired state, values and reasons unchanged; moved from
  `server-config/zero-server-config.json` + `_meta` id/name/description/intent/comfort/order), **CHALLENGE** (comfort 1). Same declarative semantics; every preset manages the same
  set of configs (all ServerSide). 22 keys differ between presets: table + reasoning + rejected keys in `docs/CONFIGURACION_SERVIDOR.md` ("Presets de servidor").
- Core: `ServerPreset` (new), `ServerConfigDefinition.Presets/DefaultPreset/FindPreset/Errors` (no more `Desired`/`Validation`), `ServerConfigService.Presets/Plan(id)/PlanAll()/ApplyAsync(id)/DetectActive()`;
  backup reason "Server preset <NAME>" (was "Server config ZERO"; old sets still restore). `ServerConfigPlanner` now writes a changed file in a deterministic order (unmanaged props first,
  in their order, then the preset's props in preset order) so RELAXED -> CHALLENGE -> STANDARD is byte-identical to STANDARD directly (existing Extractor planner test updated for this).
  Presets must list shared keys in the same relative order (test `KeysShareOneRelativeOrder_AcrossPresets`).
- Extractor CLI: `server-config validate|plan|apply [--preset <id>]` (default standard; `validate` alone checks all three; `--file` still wins).
- App Server page: three preset cards (3-segment "Comfort" meter, ACTIVE chip on the card whose full plan has 0 differences, "Custom" note when none), selected-preset detail card with
  `Apply <NAME>`, differences list of the selected preset, lives note depends on the preset. The page follows the active preset until the user picks a card.
- Real save dir (read-only): `plan --preset standard` = 0 changes (nothing was applied or restored there). Screenshots: scratchpad `serverpresets\`.
- Hard-rule guard: `ServerPresetTests` (deny-list of world-gen/loot/difficulty keys compiled against the registry; martian/oldChampion/WorldFeaturePanel/NoBiomeSpread/harvesters fixed in all presets).
- Next: user/group review of RELAXED and CHALLENGE values (see the doc table); commit when approved. Dedicated-server copy of the files is still manual.