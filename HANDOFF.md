# HANDOFF — ZERO Configuration Manager

Read first: `CLAUDE.md`, `docs/PLAN.md`, `docs/SPEC.md`, `docs/UI.md`, `filemap.md`.
No commits yet (user has not asked). Talk to the user in Spanish; code/docs in English.

## State (2026-12-08): all PLAN tasks done
- Registry: 52 mods, 60 configs, 529 client-side settings (generated: `Extractor build-registry`).
- Presets: 5 × 39 overrides (`Core/Data/presets.json`), validated against the registry.
- Core: discovery, transactional writes with backup/verify/rollback, backups, process monitor, deferred apply,
  presets, profiles, defaults. `dotnet test ZeroConfigManager.slnx`: 137/137 green.
- App: all pages (Dashboard, Performance, 5 category pages, Search, Profiles, Backups, Settings). Reviewed via
  screenshots (`%TEMP%\claude\s\145532742178\scratchpad\{final,part2}`).
- Release: `artifacts/release/Zero.ConfigManager.App.exe` (self-contained single file, ~127 MB). Smoke-launched OK,
  log without errors.

## Open follow-ups (not done)
- Untested in UI: Rename/Duplicate/Export/Delete profile, backup restore/delete, Settings Browse dialogs, the
  "Not installed" mod section (all 52 mods installed here).
- Danger button in dialogs shows blue hover overlay (cosmetic).
- ModConfigs folder has no separate manual override (follows save dir).
- Pending changes are in memory only (lost if the app closes before applying).
- Install path shown lowercase (comes from Steam's registry value).
- Exe size: could try `-p:EnableCompressionInSingleFile=true`.

## Decisions
- CommunityToolkit.Mvvm; Microsoft.Extensions.* pinned 10.0.15; built with SDK 11, targets net10.0.
- tModLoader omits defaults: missing property = default; reset = remove property. Enums written as ints.
- Gameplay/server/debug settings excluded; unsupported types (Color, Vector2, lists, definitions) skipped.
- FancyLighting presets: explicit values + QualityPreset Custom(10) for POTATO/LOW/HIGH, 50 MEDIUM, 60 ULTRA.
- Never apply/restore against the user's real ModConfigs during testing.
