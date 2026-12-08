# Profile format

Personal profiles are JSON files named `<slug>-<8 hex>.zcprofile.json` in `%LOCALAPPDATA%\ZeroConfigManager\Profiles\`.
The slug is the lowercase profile name reduced to `a-z`, `0-9` and `-` (max 40 characters, `profile` if empty); the
8 hex digits are random. Ids must match `^[a-z0-9-]+-[0-9a-f]{8}$`. Writes are atomic. The same format is used for export and import.
Official profiles (POTATO..ULTRA) are the presets and are not stored as profile files.

## Fields

| Field | Type | Meaning |
|---|---|---|
| `format` | string | Must be `zero-config-profile` |
| `formatVersion` | int | Currently `1` |
| `configSchemaVersion` | int | Registry `schemaVersion` the profile was made with |
| `modpackId` | string | Must equal the registry modpack id (`zero-calamity-coop`) |
| `name`, `description` | string | Free text |
| `type` | string | `personal` (imports are always saved as personal) |
| `createdUtc` | ISO 8601 date | Creation time |
| `appVersion` | string | App version that wrote it |
| `modVersions` | object | Mod internal name to the installed version when captured |
| `coverage` | string[] | `Mod/ConfigClass` entries the profile speaks for |
| `settings` | object | `Mod/ConfigClass` to `{ settingKey: value }` |

Property names are camelCase and matched case-insensitively; trailing commas and comments are tolerated on read.

## Semantics

- Listed setting in `settings`: set to that value.
- Config in `coverage` but setting not listed: reset to the default (the property is removed from the file).
- Config not in `coverage` and setting not listed: untouched. A config that appears only in `settings` is treated as not covered.
- Capture ("Save current as profile") covers every config of every installed mod whose file is not corrupt, and lists only values that come from the file and differ from the default (or settings whose default is unknown).
- Values are written like any other change (enums as integers unless the registry says `enumAsString`) through the transaction, so a backup is made first.

## Import validation

1. File must exist and be at most 1 MiB (1,048,576 bytes), and be valid JSON.
2. `format` must be `zero-config-profile`.
3. `formatVersion` must be between 1 and the supported version (1); a newer one asks the user to update the app.
4. `modpackId` must match. Any of these failures is an error and blocks the import.

Then, as warnings (the rest still imports):

- Configs or settings not in the registry are dropped.
- Values failing validation (type, range, enum/string options) are ignored; a setting ignored this way is not reset by coverage.
- Mods that are not installed are skipped.
- A mod whose installed version differs from `modVersions` produces a version warning.

The preview lists the planned changes; import saves the profile (name made unique) and optionally applies it.

## Example

```json
{
  "format": "zero-config-profile",
  "formatVersion": 1,
  "configSchemaVersion": 1,
  "modpackId": "zero-calamity-coop",
  "name": "My setup",
  "description": "Smooth lighting, quiet UI",
  "type": "personal",
  "createdUtc": "2026-12-08T12:00:00+00:00",
  "appVersion": "1.0.0",
  "modVersions": { "FancyLighting": "1.2.11", "Lights": "1.5" },
  "coverage": ["FancyLighting/LightingConfig", "Lights/LightsConfig"],
  "settings": {
    "FancyLighting/LightingConfig": { "QualityPreset": 60, "UseSmoothLighting": true },
    "Lights/LightsConfig": { "UseBloom": false }
  }
}
```
Here every other `LightingConfig` and `LightsConfig` setting is reset to its default; other mods are untouched.
