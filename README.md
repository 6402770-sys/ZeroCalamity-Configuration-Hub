# ZERO Configuration Manager

A standalone Windows 11 (x64) desktop app that manages the **client-side** tModLoader mod configs of the
**ZERO: CALAMITY CO-OP** modpack. It is not a universal mod manager: it only knows the settings listed in its
generated registry (52 mods, 60 configs, 529 settings; see [Configuration support](docs/CONFIGURATION_SUPPORT.md)).

## Features

- Dashboard with detected tModLoader paths, mod compatibility (installed vs tested version), active preset, modified settings, pending changes and last backup.
- Five official performance presets (POTATO, LOW, MEDIUM, HIGH, ULTRA) plus CUSTOM, with a preview of what will change. See [Performance presets](docs/PERFORMANCE_PRESETS.md).
- Settings pages by category: Graphics & Lighting, Audio & Ambience, Interface & HUD, Accessibility, Advanced, with search across all of them.
- Per-setting reset to default and per-mod reset.
- Personal profiles with export and import. See [Profile format](docs/PROFILE_FORMAT.md).
- Automatic backups before every write, manual backups, full snapshots, restore of a whole set or of single files.
- Server page: three server presets (RELAXED / STANDARD / CHALLENGE) for the host-side settings of the pack, with an ACTIVE marker, a per-key preview, reasons and the same backup/verify/rollback as every other write. See [Server config](docs/CONFIGURACION_SERVIDOR.md) (Spanish).
- Running-game detection: edits are staged and can be applied automatically when tModLoader closes.
- Dark ZERO theme.

## Safety guarantees

- A backup set of every affected file is created before every write.
- Writes are atomic (temp file then replace), verified by re-reading, and rolled back from the backup set on any failure.
- Only the properties being changed are edited on the parsed JSON; unknown properties and their order are preserved.
- No writes while tModLoader is running (re-checked just before writing).
- The app never touches gameplay configs, mod files, worlds, `.nbt` configs or Terraria executables. It writes the `ClientSide` configs of the registry and, only from the Server page, the `ServerSide` configs of the chosen preset in `server-config/presets/` (and never for a mod that is not installed).
- Offline, no telemetry, no administrator rights.

## Where app data lives

`%LOCALAPPDATA%\ZeroConfigManager\`

| Path | Content |
|---|---|
| `Backups\` | backup sets and manifests |
| `Profiles\` | personal profiles (`*.zcprofile.json`) |
| `Logs\` | log files |
| `settings.json` | app settings (manual paths, backup retention, apply-when-closed, last active profile) |

## Quick start

1. Install the modpack in tModLoader (Steam) and close the game.
2. Start the app. It finds tModLoader and the save folder automatically (Settings lets you override both).
3. Pick a preset on **Performance**, or change settings on a category page. Changes are staged in the pending bar.
4. Review and **Apply**. A backup is made first; restore it any time on **Backups**.

## Download / executable

The release build is produced by the publish command in [docs/BUILD.md](docs/BUILD.md) into
`artifacts/release/Zero.ConfigManager.App.exe` (the exact file name may change).

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Configuration support](docs/CONFIGURATION_SUPPORT.md)
- [Performance presets](docs/PERFORMANCE_PRESETS.md)
- [Profile format](docs/PROFILE_FORMAT.md)
- [Server config](docs/CONFIGURACION_SERVIDOR.md) (Spanish)
- [Build and run](docs/BUILD.md)
- [Specification](docs/SPEC.md) and [UI design](docs/UI.md)
