# Performance presets

## Philosophy

- Presets only change real client-side visual and performance settings of installed mods: lighting, bloom, particles, tile rendering, blur, weapon effects. No gameplay settings.
- No FPS numbers or promises: the effect depends on hardware, scene and mod versions.
- Every override must be a setting in the registry; the app rejects anything else. Settings a preset does not list keep their current value.
- Presets are stored in `src/Zero.ConfigManager.Core/Data/presets.json`, 39 overrides each, the same 39 settings in every preset.
- The active preset is detected: it is the preset whose overrides all match the current effective values (file value, else registry default). If none matches, the state is **CUSTOM**. Overrides of mods that are not installed are ignored when matching.
- Applying shows a preview of only the settings that would change, then writes through the backup/verify/rollback transaction.

## Presets

| Preset | Description | Hardware | Visual summary | Trade-offs |
|---|---|---|---|---|
| POTATO | Maximum performance. Turns off the optional lighting engines, bloom, background effects and most extra particles. | Very limited hardware: old laptops, integrated graphics, low-end CPUs. | Close to vanilla visuals: no smooth/fancy lighting, no bloom, minimal particles and weapon effects. | Lowest visual fidelity. Several tile-rendering optimizations from High FPS Support are enabled; they may cause minor visual artifacts. |
| LOW | Stable performance with basic smooth lighting, reduced particles and limited extra effects. | Modest hardware: entry-level dedicated or recent integrated graphics. | Smooth bilinear lighting, base Lights and Shadows lighting without bloom, reduced particle budgets. | No ambient occlusion, fancy lighting engine, fancy sky or background distortion. |
| MEDIUM | Balanced preset. Mostly the mods' own default values. | Mid-range gaming PCs. Recommended default. | Bicubic smooth lighting, ambient occlusion, fancy lighting engine (low), bloom and standard particle budgets. | Balanced. Advanced normal maps and high-quality lighting stay off. |
| HIGH | Enhanced lighting, normal maps, better tile blending and larger particle budgets. | Gaming PCs with a capable dedicated GPU and a modern CPU. | Overbright bicubic lighting, normal maps, medium fancy lighting engine, glowmasks and UI blur. | Higher CPU and GPU cost than MEDIUM, especially in busy boss fights. |
| ULTRA | Maximum supported visual fidelity across all installed visual mods. | Powerful gaming PCs. | Fancy Lighting Ultra (enhanced HDR, all normal maps, high-quality engine), maximum bloom and particle budgets. | Most demanding preset. Unlimited Particle Library particles can be expensive in heavy fights. |

## Notes

- **Fancy Lighting `QualityPreset`**: POTATO, LOW and HIGH set it to `10` (Custom Preset) because their individual Fancy Lighting values are written explicitly. MEDIUM sets `50` (Medium Preset), which equals the mod defaults. ULTRA sets `60` (Ultra Preset), the mod's own Ultra values.
- **High FPS Support**: POTATO (all four) and LOW (background and black tile optimizations) enable tile-rendering optimizations that may cause visual artifacts. MEDIUM, HIGH and ULTRA leave them off. Its tick-rate settings are not managed.
- The "Default" column below is the registry default of each setting.

## All overrides

| # | Mod | Setting | Default | POTATO | LOW | MEDIUM | HIGH | ULTRA |
|---|---|---|---|---|---|---|---|---|
| 1 | Fancy Lighting | LightingConfig.QualityPreset | 50 (Medium Preset) | 10 (Custom Preset) | 10 (Custom Preset) | 50 (Medium Preset) | 10 (Custom Preset) | 60 (Ultra Preset) |
| 2 | Fancy Lighting | LightingConfig.UseSmoothLighting | true | false | true | true | true | true |
| 3 | Fancy Lighting | LightingConfig.LightMapRenderMode | 1 (Bicubic) | 0 (Bilinear) | 0 (Bilinear) | 1 (Bicubic) | 2 (Bicubic Overbright) | 3 (Enhanced Hdr) |
| 4 | Fancy Lighting | LightingConfig.UseLightMapBlurring | true | false | true | true | true | true |
| 5 | Fancy Lighting | LightingConfig.UseEnhancedBlurring | true | false | false | true | true | true |
| 6 | Fancy Lighting | LightingConfig.SimulateNormalMaps | false | false | false | false | true | true |
| 7 | Fancy Lighting | LightingConfig.SimulateNonSolidNormals | false | false | false | false | false | true |
| 8 | Fancy Lighting | LightingConfig.SimulateTileEntityNormals | false | false | false | false | false | true |
| 9 | Fancy Lighting | LightingConfig.UseTileEntitySmoothLighting | false | false | false | false | true | true |
| 10 | Fancy Lighting | LightingConfig.UseAmbientOcclusion | true | false | false | true | true | true |
| 11 | Fancy Lighting | LightingConfig.DoNonSolidAmbientOcclusion | true | false | false | true | true | true |
| 12 | Fancy Lighting | LightingConfig.DoTileEntityAmbientOcclusion | false | false | false | false | false | true |
| 13 | Fancy Lighting | LightingConfig.UseFancyLightingEngine | true | false | false | true | true | true |
| 14 | Fancy Lighting | LightingConfig.FancyLightingEngineMode | 1 (Low) | 1 (Low) | 1 (Low) | 1 (Low) | 2 (Medium) | 4 (High) |
| 15 | Fancy Lighting | LightingConfig.SimulateGlobalIllumination | true | false | false | true | true | true |
| 16 | Fancy Lighting | LightingConfig.UseFancySkyRendering | true | false | false | true | true | true |
| 17 | Fancy Lighting | PreferencesConfig.HdrBloom | true | false | false | true | true | true |
| 18 | Lights and Shadows | LightsConfig.UseLight | true | false | true | true | true | true |
| 19 | Lights and Shadows | LightsConfig.UseBloom | true | false | false | true | true | true |
| 20 | Lights and Shadows | LightsConfig.BloomCounts | 2 | 1 | 1 | 2 | 2 | 3 |
| 21 | Calamity Mod | CalamityClientConfig.ParticleLimit | 5000 | 500 | 2000 | 5000 | 7500 | 10000 |
| 22 | Calamity Mod | CalamityClientConfig.Afterimages | true | false | true | true | true | true |
| 23 | Calamity Mod | CalamityClientConfig.FancyBackgroundVisuals | true | false | false | true | true | true |
| 24 | Calamity Mod | CalamityClientConfig.SunkenSeaBackgroundDistortion | true | false | false | true | true | true |
| 25 | Calamity Mod | CalamityClientConfig.TileTextureBlendingQuality | 1 (Normal) | 0 (Disable) | 1 (Normal) | 1 (Normal) | 2 (High) | 2 (High) |
| 26 | Luminance | Config.MaxParticles | 2500 | 500 | 1250 | 2500 | 3750 | 5000 |
| 27 | Particle Library | ParticleLibraryConfig.ParticleLimit | 3 (High) | 1 (Low) | 2 (Medium) | 3 (High) | 3 (High) | 4 (Unlimited) |
| 28 | High FPS Support | Config.backgroundTileOptimization | false | true | true | false | false | false |
| 29 | High FPS Support | Config.blackTileOptimization | false | true | true | false | false | false |
| 30 | High FPS Support | Config.lightingPhase3Optimization | false | true | false | false | false | false |
| 31 | High FPS Support | Config.solidTileOptimization | false | true | false | false | false | false |
| 32 | Better Zoom | Config.renderMoreTiles | true | false | false | true | true | true |
| 33 | Cooler Item Visual Effect | MeleeConfig.dustQuantity | 0.35 | 0 | 0.2 | 0.35 | 0.6 | 1 |
| 34 | Weapon Display | Configuration.ShowGlow | false | false | false | false | true | true |
| 35 | Weapon Display | Configuration.CoolerSwooshActive | true | false | true | true | true | true |
| 36 | Weapon Display | Configuration.LightItem | true | false | true | true | true | true |
| 37 | Quality of Terraria | UIConfigs.EnableBlur | false | false | false | false | true | true |
| 38 | Silky UI Framework | SilkyUIClientConfig.EnableBlur | true | false | false | true | true | true |
| 39 | Ore Excavator | OreExcavatorConfig_Client.reducedEffects | false | true | true | false | false | false |

## Editing presets

1. Edit `src/Zero.ConfigManager.Core/Data/presets.json` (`id`, `name`, `description`, `hardware`, `visualSummary`, `tradeoffs`, `overrides` of `{ mod, config, key, value }`).
2. Run `dotnet run --project tools/Zero.ConfigManager.Extractor -- build-registry`. It validates every override against the registry (type, range, enum and string options), prints all violations and exits with code 1 if any; otherwise it rewrites the file pretty-printed.
3. Run the tests (`dotnet test ZeroConfigManager.slnx`).

To use a setting that is not in the registry yet, first add it as described in [CONFIGURATION_SUPPORT.md](CONFIGURATION_SUPPORT.md#how-to-add-support-for-another-setting).
