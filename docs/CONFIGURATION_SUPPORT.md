# Configuration support

The app manages only settings listed in `src/Zero.ConfigManager.Core/Data/registry.json`. The registry is generated from the
metadata of the installed mods (see below), never edited by hand and never invented. Current totals: 52 mods, 60 configs,
529 settings (modpack id `zero-calamity-coop`). Only `ClientSide` configs are included.

## How discovery works

- **tModLoader install**: the Steam root comes from `HKCU\Software\Valve\Steam\SteamPath`; extra libraries come from `steamapps\libraryfolders.vdf`. The install is `<library>\steamapps\common\tModLoader` (contains `tModLoader.dll`). The tModLoader appid is **1281930**. A valid manual override in Settings wins.
- **Save folder**: candidates in priority order are the manual override, then `My Games\Terraria\{tModLoader, tModLoader-preview, tModLoader-dev}` under the Windows Documents folder, `%USERPROFILE%\Documents` and the OneDrive `Documents` folder. The first candidate holding `ModConfigs` or `Mods\enabled.json` wins, else the first one that exists.
- **Mods**: `Mods\enabled.json` (enabled mod names), `LastLaunchedMods.txt` (`<InternalName> <version>` lines), Steam workshop `.tmod` files (`steamapps\workshop\content\1281930\<id>\<tmlVersion>\<Mod>.tmod`, highest version folder used) and local `Mods\*.tmod`. The installed version comes from `LastLaunchedMods.txt` first, then the `.tmod` header.
- **Configs**: `<save dir>\ModConfigs\<Mod>_<ConfigClass>.json`. A missing file means all defaults; a corrupt file is reported and not written. `.nbt` configs are never touched.
- Each registry mod is reported as enabled, installed but disabled, or missing; version differences from the tested version are shown as warnings.

## How supported mods are registered

1. The extractor reads the `.tmod` files and dumps every `ModConfig` class (members, attributes, enum values, localized labels, constructor-initialized defaults) to `tools/extracted/<Mod>.json`.
2. `tools/registry-curation.json` selects, per mod and config, which members are included, their category (Graphics, Audio, Interface, Accessibility, Advanced) and optional overrides (`label`, `description`, `min`, `max`, `alsoIn`).
3. `build-registry` writes `registry.json` and `tools/extracted/_registry_report.md`. Unsupported CLR types are skipped automatically.
4. The `testedVersion` of each mod is the version it was extracted from.

## Supported mods

Counts are settings per category (Gfx = Graphics, Aud = Audio, UI = Interface, Acc = Accessibility, Adv = Advanced; a setting's `alsoIn` is not counted twice).

| Mod | Internal name | Tested version | Configs (settings) | Gfx | Aud | UI | Acc | Adv | Total |
|---|---|---|---|---|---|---|---|---|---|
| Fancy Lighting | FancyLighting | 1.2.11 | LightingConfig (19), PreferencesConfig (27), CompatibilityConfig (8) | 45 | - | - | - | 9 | 54 |
| Lights and Shadows | Lights | 1.5 | LightsConfig (8) | 8 | - | - | - | - | 8 |
| Better Blending | BetterBlending | 1.2.6 | BetterBlendingConfig (3) | 3 | - | - | - | - | 3 |
| Loot Beams | LootBeams | 1.9.4.5 | LootBeamConfig (11) | 11 | - | - | - | - | 11 |
| Improved Torches | ImprovedTorches | 1.4.7 | ImprovedTorchesConfigClient (2) | 2 | - | - | - | - | 2 |
| Weapon Display | WeaponDisplay | 1.20.1 | Configuration (12) | 12 | - | - | - | - | 12 |
| Cooler Item Visual Effect | CoolerItemVisualEffect | 0.1.20.4 | MeleeConfig (14), MiscConfig (8) | 20 | - | 1 | 1 | - | 22 |
| High FPS Support | HighFPSSupport | 0.6.6.5 | Config (10) | 7 | 1 | 2 | - | - | 10 |
| Better Zoom | BetterZoom | 5.3.0 | Config (6) | 3 | - | 3 | - | - | 6 |
| Calamity Mod | CalamityMod | 2.2.4 | CalamityClientConfig (46) | 8 | 3 | 27 | 5 | 3 | 46 |
| Calamity Hunt of the Old God | CalamityHunt | 1.2.3 | Config (6) | - | 1 | 3 | 2 | - | 6 |
| Catalyst | CatalystMod | 1.1.8 | CatalystClientConfig (3) | 1 | - | 2 | - | - | 3 |
| Luminance | Luminance | 1.0.14 | Config (2) | 1 | - | - | 1 | - | 2 |
| Particle Library | ParticleLibrary | 3.2.1.0 | ParticleLibraryConfig (4) | 4 | - | - | - | - | 4 |
| LogSpiral Library | LogSpiralLibrary | 0.2.0.2 | LogSpiralLibraryMiscConfig (2) | - | - | - | 2 | - | 2 |
| Look Mod | LookMod | 1.3.4.1 | IMVConfigClient (11) | 11 | - | - | - | - | 11 |
| Mount and Journey | MountAndJourney | 0.96.4 | MountAndJourneyConfig (3) | 2 | - | - | - | 1 | 3 |
| Pylon Shield | PylonShield | 2.1.1 | PylonShieldClientConfig (7) | 7 | - | - | - | - | 7 |
| Quality of Terraria | ImproveGame | 1.8.3 | UIConfigs (35) | 11 | 1 | 22 | - | 1 | 35 |
| Silky UI Framework | SilkyUIFramework | 0.3.0 | SilkyUIClientConfig (8) | 6 | - | 2 | - | - | 8 |
| Fargo's Mutant Mod | Fargowiltas | 3.3.6.7 | FargoClientConfig (10) | 1 | - | 6 | - | 3 | 10 |
| Boss Checklist | BossChecklist | 2.2.4 | BossLogConfiguration (17), FeatureConfiguration (14) | - | 1 | 30 | - | - | 31 |
| Recipe Browser | RecipeBrowser | 0.12.0.3 | RecipeBrowserClientConfig (5) | - | - | 5 | - | - | 5 |
| Better Boss Bar Plus | BetterBossBarPlus | 0.9.2.4 | Config (43) | - | - | 43 | - | - | 43 |
| Biome Titles | BTitles | 2.8.6.1 | GeneralConfig (16) | - | - | 15 | - | 1 | 16 |
| Buff Display | BuffDisplay | 1.0.5 | DisplayConfig (1) | - | - | 1 | - | - | 1 |
| Boss Cursor | BossCursor | 3.0.1 | Config (4) | - | - | 4 | - | - | 4 |
| Compare Item Stats | CompareItemStats | 0.2.1.1 | CISClientConfig (2) | - | - | 2 | - | - | 2 |
| Census | Census | 0.5.2.8 | CensusConfigClient (2) | - | - | 2 | - | - | 2 |
| Concise Mod List | ConciseModList | 1.4.3.3 | ConciseModConfig (8) | - | - | 8 | - | - | 8 |
| Dialogue Tweak | DialogueTweak | 1.6.3 | Configuration (8) | - | - | 8 | - | - | 8 |
| Expanded Inventory | ExpandedInventory | 0.4.1 | EIClientConfig (4) | - | - | 4 | - | - | 4 |
| Faster UI | FasterUI | 1.0.1 | FasterUIConfig (1) | - | - | 1 | - | - | 1 |
| Luck Reader | LuckReader | 1.0.2 | Client (2) | - | - | 1 | - | 1 | 2 |
| Lure Bait Display | LureBaitDisplay | 1.1.3 | ClientConfig (12) | - | - | 12 | - | - | 12 |
| NPC Name Display | NPCNameDisplay | 1.4.4.9 | NPCNameDisplayConfig (1) | - | - | 1 | - | - | 1 |
| Pings | Pings | 0.3.0.4 | ClientConfig (3) | - | - | 3 | - | - | 3 |
| Definitive Multiplayer | DefinitiveMultiplayer | 0.1.9 | ClientConfig (2) | - | - | 2 | - | - | 2 |
| HP Aware | HPAware | 1.0.6.1 | Modconfig (38) | - | 7 | 15 | 16 | - | 38 |
| Magic Storage | MagicStorage | 0.7.0.11 | MagicStorageConfig (14) | - | - | 12 | - | 2 | 14 |
| Team Spectate | TeamSpectate | 4.0 | Config (6) | - | - | 4 | - | 2 | 6 |
| tMusic Player | tMusicPlayer | 1.1 | TMPConfig (4) | - | - | 4 | - | - | 4 |
| Wikithis | Wikithis | 2.5.1.6 | WikithisConfig (3) | - | - | 3 | - | - | 3 |
| Wing Slot Extra | WingSlotExtra | 1.4.9 | WingSlotConfig (2) | - | - | 2 | - | - | 2 |
| Shared Map | SharedMap | 0.1.5.2 | ClientConfig (1) | - | - | 1 | - | - | 1 |
| Auto Trash | AutoTrash | 0.8.1.1 | AutoTrashClientConfig (2) | - | - | 2 | - | - | 2 |
| Ore Excavator | OreExcavator | 0.8.9 | OreExcavatorConfig_Client (3) | 1 | - | 2 | - | - | 3 |
| Helpful Hotkeys | HelpfulHotkeys | 1.9.3 | HelpfulHotkeysClientConfig (4) | - | - | 1 | - | 3 | 4 |
| Better Autosave | BetterAutosave | 1.3.0.5 | BClientConfig (3) | - | - | - | - | 3 | 3 |
| World Gen Previewer | WorldGenPreviewer | 0.8 | Config (1) | - | - | - | - | 1 | 1 |
| Terraria Ambience | TerrariaAmbience | 0.3.7.1 | UIConfig (2), FootstepsConfig (4), AmbientConfig (13), AudioConfig (15), InventorySoundsConfig (3) | - | 33 | 3 | - | 1 | 37 |
| Terraria Ambience API | TerrariaAmbienceAPI | 1.3.6.8 | PlayerConfig (1) | - | 1 | - | - | - | 1 |
| **Total** | | | 60 configs | 164 | 48 | 259 | 27 | 31 | 529 |

## Not mapped / pending

### Unsupported types (29 members skipped)

The registry supports bool, int, float, enum and string settings. These members are skipped because their type cannot be edited safely and are pending discovery:

| Mod | Skipped members |
|---|---|
| Loot Beams | item-definition lists and dictionary (`ColorOverrides`, `CustomWhitelist`, `CustomBlacklist`, `UseMiniBeam`) |
| Better Zoom | `zoomRange`, `UIScaleRange` (custom range type) |
| Quality of Terraria (ImproveGame) | `OpenConfig`, `ResetUIPositionsButton`, `SuicideButton` (object buttons), `SpelunkerColor` (Color) |
| Boss Checklist | `BossLogColor` (Color), `BossLogPos` (Vector2), `DisplayRecordTracking` (NPC definition), `RadarBlacklist` (list) |
| Recipe Browser | `RecipeBrowserSize`, `RecipeBrowserPosition`, `FavoritedRecipePanelPosition` (Vector2) |
| BTitles | `CustomBiomeNames` (list of objects) |
| Census | `ArrowColor` (Color) |
| HPAware | `HurtColor`, `LowHpColor` (Color), `DebuffBL` (string list) |
| Magic Storage | `globalRecipeBlacklist`, `globalShimmerItemBlacklist` (item sets) |
| Helpful Hotkeys | `SwapArmorInventorySlots` (int list), `QuickUseConfigItem` (item definition) |
| Terraria Ambience | `forestVolumes`, `jungleVolumes`, `evilVolumes` (float arrays) |

### Excluded by curation (19 members)

These members exist and have supported types, but curation leaves them out. Judging by their names they are debug or developer switches, one-shot reset/clear actions, or behavior outside visual/UX tuning; the curation file does not record a per-member reason.

| Mod | Excluded members |
|---|---|
| Cooler Item Visual Effect | `UsePreview` |
| High FPS Support | `allowTickRateModification`, `tickRate` |
| Particle Library | `DebugUI` |
| Pylon Shield | `PylonAuraID2` |
| Quality of Terraria | `ResetNativeUI`, `ShowMoreData`, `QoLAutoTrash`, `MagicMirrorInstantTp`, `AutoSummon` |
| Boss Checklist | `Debug` |
| Census | `DisableAutoLocalization` |
| HPAware | `EnableEasyAddToBL` |
| Magic Storage | `clearHistory`, `itemDataDebug` |
| tMusic Player | `ResetPanels`, `EnableDebugMode` |
| Helpful Hotkeys | `ShowDeveloperInfoQueryModOrigin` |
| Terraria Ambience | `debugInterface` |

No settings have an unknown default (`defaultKnown: false`: 0), and no curation entry is unmatched.

### Mods from the original request that are not installed in the pack

Not in the registry because the pack does not contain them (the installed collection is the source of truth):
Atmospheric Torches, Atmospheric Lava, Rain Plus Plus, Realistic Sky, Improved Movement Visuals, Fancy Hooks and Flails,
Beefier Weapon Sounds, Nuka's Inventory Tweaks, Better Tooltips.

"Stormdark" is not a separate mod here: it is exposed as the UI color scheme of Quality of Terraria (ImproveGame,
setting `ThemeType`, labelled "UI color scheme (Stormdark)").

## How to add support for another setting

1. Install or enable the mod and re-run the extraction if it changed: `dotnet run --project tools/Zero.ConfigManager.Extractor -- --out tools/extracted`.
2. In `tools/registry-curation.json`, add the member to the config's `include` (or remove it from `exclude`). Nested members use dotted paths such as `distortConfigs.Available`. Adjust `category`, `label`, `description`, `min`, `max` or `alsoIn` under `set` if needed. For a new mod add a mod entry with `displayName` and its configs; only `ClientSide` configs are accepted.
3. Run `dotnet run --project tools/Zero.ConfigManager.Extractor -- build-registry` and read `tools/extracted/_registry_report.md`. A `defaultKnown: false` entry means the default could not be determined: add a `set` override or accept it.
4. Run `dotnet test ZeroConfigManager.slnx`. To use the setting in a preset, see [PERFORMANCE_PRESETS.md](PERFORMANCE_PRESETS.md#editing-presets).
5. Update this document's tables if counts changed.

Never edit `registry.json` by hand. Gameplay-affecting settings must stay excluded.
