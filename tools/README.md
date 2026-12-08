# Tools

`Zero.ConfigManager.Extractor` is a dev-time console app. It turns the installed tModLoader mods into the
registry the app ships (`src/Zero.ConfigManager.Core/Data/registry.json`). The registry is generated: never edit it by hand.

## 1. Extract mod metadata

```
dotnet run --project tools/Zero.ConfigManager.Extractor -- --out tools/extracted
```

Reads the enabled mods' `.tmod` files (Steam workshop + `Documents\My Games\Terraria\tModLoader\Mods`) and writes one
`tools/extracted/<Mod>.json` per mod: every `ModConfig` class with members, attributes, enum values, localized
label/tooltip/header, and an `initializer` per member (`constant` / `none` / `complex`) read from the constructor IL.
Options: `--all` (every mod, not only enabled), `--install-dir`, `--save-dir`, `--workshop-dir`.
Re-run it whenever mods are updated.

## 2. Curate

`tools/registry-curation.json` decides what goes in: per mod `displayName`, per config `category`
(Graphics, Audio, Interface, Accessibility, Advanced), `include` (`"*"` or explicit member paths, nested like
`distortConfigs.Available`), `exclude`, and `set` overrides per member path (`category`, `alsoIn`, `label`,
`description`, `min`, `max`). Only `ClientSide` configs are accepted; unsupported CLR types (Color, lists, objects...)
are skipped automatically.

## 3. Build the registry

```
dotnet run --project tools/Zero.ConfigManager.Extractor -- build-registry
```

Optional: `--extracted`, `--curation`, `--out`, `--presets`. It:
- writes `registry.json` (deterministic: curation order for mods, declaration order for settings);
- writes `tools/extracted/_registry_report.md` (included counts, skipped members and why, settings with `defaultKnown: false`);
- validates every override in `presets.json` against the generated settings (type, range, enum/string options),
  prints all violations and exits 1 if any; otherwise rewrites `presets.json` pretty-printed.

## Adding a setting

1. Make sure the mod is installed/enabled and re-run the extraction if it changed.
2. Add the member to the config's `include` (or remove it from `exclude`) in `tools/registry-curation.json`;
   set `category`/`label`/`description`/`min`/`max` under `set` if the defaults are wrong.
3. Run `build-registry`, check `_registry_report.md` (a `defaultKnown: false` entry means the default could not be
   determined: add a `set` override or accept it).
4. To use it in a preset, add an override to `src/Zero.ConfigManager.Core/Data/presets.json` and re-run `build-registry` to validate.
