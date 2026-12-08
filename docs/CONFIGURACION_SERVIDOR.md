# Configuración de servidor — ZERO: CALAMITY CO-OP

Estado: el preset **STANDARD** (el estado decidido que describen §2–§8) está **aplicado** a la carpeta real desde el 2026-12-08 (copia previa en `%LOCALAPPDATA%\ZeroConfigManager\ServerConfigBackups\20261208-130450`). Desde entonces hay **tres presets** (RELAXED, STANDARD, CHALLENGE; ver "Presets de servidor") y todos se pueden aplicar desde la app (ver "Aplicar desde la app") o con la herramienta.
Decidido contra los metadatos de `tools/extracted` (2026-12-08) y las versiones de `_meta.modVersions` en
`server-config/presets/standard.json` (antes `server-config/zero-server-config.json`).

Filosofía: **quitar trabajo repetitivo, conservar la progresión con sentido.** Vanilla+ con mucha comodidad,
Calamity (Revengeance) como columna vertebral, pensado para un grupo de amigos en cooperativo. Nunca se tocan vida/daño
de jefes o enemigos, IA, requisitos de progresión, probabilidades de botín, dificultad del mundo, mecánicas de
Revengeance ni la generación de mundo.

## 1. Dónde viven las configs de servidor

tModLoader guarda cada `ModConfig` en `ModConfigs\<Mod>_<ClaseConfig>.json` dentro de la carpeta de guardado y **solo
escribe los valores distintos del valor por defecto**: propiedad ausente = valor por defecto; archivo ausente = todo
por defecto. Las configs `ServerSide` las lee **quien ejecuta el mundo** y se envían a los clientes al conectarse; los
clientes no pueden imponer las suyas (las reciben en memoria).

| Modo | Carpeta que manda |
|---|---|
| Un jugador | `%USERPROFILE%\Documents\My Games\Terraria\tModLoader\ModConfigs\` del propio jugador |
| Host & Play | La misma carpeta, **del anfitrión** (las de los invitados se ignoran) |
| Servidor dedicado | `ModConfigs\` dentro de la carpeta de guardado **del servidor**: la de la cuenta que lo ejecuta, o la indicada con `-tmlsavedirectory <dir>` |

Servidor dedicado: o bien se ejecuta la herramienta con `--save-dir <carpeta del servidor>`, o bien se copian a
`<carpeta del servidor>\ModConfigs\` los archivos que el plan marca como `[CREAR]`/`[MODIFICAR]` (tras aplicarlos en una
carpeta de prueba). Con el servidor **detenido**. Si un cambio es `ReloadRequired`, tModLoader pide a cada cliente
recargar los mods al entrar (es automático).

Carpeta real verificada (solo lectura) el 2026-12-08: **sí existía una config de servidor**
`ImproveGame_ImproveConfigs.json` con 32 valores no por defecto: coincide exactamente con el preset de Quality of
Terraria **"tIMBALoader"** (FukMeCalamity). `ImproveGame_AvailableModItemConfigs.json` existe pero vacío (`{}`).
El resto de configs de servidor no existen (todo por defecto).

## 2. Decisiones que cambian algo (40 propiedades en 10 archivos)

| Mod / config / clave | Defecto → nuevo | Motivo |
|---|---|---|
| CoolerItemVisualEffect / ServerConfig / `meleeModifyLevel` | Overhaul (5) → **VisualOnly (1)** | Overhaul cambia hitbox y ritmo del cuerpo a cuerpo; VisualOnly deja solo los efectos visuales. |
| DefinitiveMultiplayer / ServerConfig / `BossFightLives` | 3 → **6 (= "Vanilla", sin límite)** | El defecto impone 3 vidas por jugador y combate de jefe: una capa de dificultad ajena a Calamity/vanilla. **Confirmar con el grupo.** |
| FancyWhips / FancyWhipsConfig / `DefaultHitboxes` | false → **true** | Hitboxes vanilla de los látigos. |
| Fargowiltas / FargoServerConfig / `UnlimitedPotionBuffsOn120` | true → **false** | Pociones y cebo infinitos con solo 30 unidades. |
| ImproveGame / ImproveConfigs / `NoConsume_Ammo` | true → **false** | Munición infinita sin requisito de Hardmode (Fargo ya la da en HM con 3996). |
| ImproveGame / ImproveConfigs / `NoConsume_Projectile` | true → **false** | Igual para armas arrojadizas. |
| ImproveGame / ImproveConfigs / `NoConsume_PotionRequirement` | 30 → **100** | Único sistema de pociones infinitas, con un coste de elaboración significativo. |
| ImproveGame / ImproveConfigs / `NoCD_FishermanQuest` | NotResetFish (1) → **ResetFish (2)** | El defecto repite el mismo pez; con peces de misión apilables se entregaban decenas de misiones de golpe. |
| ImproveGame / ImproveConfigs / `NoBiomeSpread` | true → **false** | Detenía la expansión del mal/Sagrado en todo el mundo (ver §4). |
| ImproveGame / ImproveConfigs / `WorldFeaturePanel` | true → **false** | El panel activa semillas secretas (FTW, Constant, Zenith…) dentro del mundo = cambiar dificultad. |
| ImproveGame / ImproveConfigs / 14 valores del preset (`NoConsume_SummonItem`, `TownNPCGetTFIntoHouse`, `TownNPCSpawnSpeed` 12, `NPCCoinDropRate` 8, `ModifyNPCHappiness`, `SlimeExDrop`, `TravellingMerchantStay`, `LifeFruitGrowsFaster`, `LifeFruitLimit` 30, `ShakeTreeFruit`, `GemTreeAlwaysDropGem`, alturas de árbol ×6, `BedOnlyOne`) | actual → **defecto** | Invocadores infinitos, dinero ×8, probabilidades de botín, Fruta de vida acelerada, árboles 22–36, salto de tiempo sin consenso; `TownNPCSpawnSpeed`=12 además está fuera de rango (1..10). Detalle en §6. |
| miningcracks_take_on_luiafk / LuiAFKConfig / `harvesterAvailability` | Expert+ → **Disabled** | Enemy Harvester da botín raro de enemigos AFK (Rod of Discord incluido); Fish Harvester cajas AFK. |
| miningcracks_take_on_luiafk / LuiAFKConfig / `potionsEnable` | true → **false** | "Unlimited X" por 30 pociones; duplica el sistema de pociones infinitas. |
| miningcracks_take_on_luiafk / LuiAFKConfig / `vanillaPotionsEnable` | "1 Unlimited Potion Present" → **"Disabled"** | Hacía infinitas 90+ pociones de curación y 225+ de maná. |
| miningcracks_take_on_luiafk / LuiAFKConfig / `manaEnable` | true → **false** | Maná ilimitado elimina la gestión de recursos del mago. |
| miningcracks_take_on_luiafk / LuiAFKConfig / `rangerAmmo` | 3996 → **0** | Infinita desde pre-Hardmode; queda solo la regla de Fargo (HM). |
| miningcracks_take_on_luiafk / LuiAFKConfig / `thrownAmmo` | 999 → **0** | Arrojadizas infinitas con 999. |
| NoFishingQuests / Config / `useCustomCurrency` | false → **true** | Tienda del Pescador con Monedas de Pescador (1–4 por misión) en vez de oro barato. |
| OreExcavator / OreExcavatorConfig_Server / `recursionLimit` | 10000 → **600** | Tope por excavación = defecto del cliente; evita excavar zonas enteras. |
| UsefulNPCs / UsefulConfig / `martian` | true → **false** | Monturas raras, llaves de bioma a 20 de oro y accesorios expertos a la venta. |
| UsefulNPCs / UsefulConfig / `oldChampion` | true → **false** | Duplica a Mutant/Deviantt de Fargo con invocadores de enemigos raros sin el requisito de haberlos matado. |
| WeaponDisplay / ConfigurationServer / `UseHitbox` | true → **false** | Hitbox vanilla en lugar de la del barrido ampliado. |
| WeaponDisplay / ConfigurationServer / `ItemAttackCD` | 4 → **3** | 3 ≈ vanilla (0,33 de la animación); 4 daba más golpes por barrido. |

Valores no por defecto **mantenidos** del preset actual (14): `SuperVault`, `SuperVoidVault`, `SmartVoidVault`,
`GrabDistance` 5, `ExtraToolSpeed` 0,5, `ModifyPlayerPlaceSpeed`, `BedTimeRate` 80, `LavalessLavaSlime`,
`AlchemyGrassGrowsFaster`, `AlchemyGrassAlwaysBlooms`, `PumpkinGrowsFaster`, `StaffOfRegenerationAutomaticPlanting`,
`BombsNotDamage` Item, `DisableNonPlayerBombsExplosions` FTW: almacenamiento, construcción y cultivo sin efecto en la
progresión.

## 3. Equilibrio: activado / limitado / desactivado

- **Pociones infinitas**: una sola fuente, Quality of Terraria, solo pociones de buff, con 100 unidades. Desactivadas
  las de Fargo (30) y LuiAFK (30, y curación/maná infinitos). No se comparten entre jugadores (`ShareInfBuffs` false).
- **Munición/arrojadizas infinitas**: una sola regla, Fargo: Hardmode y 3996 (igual que Endless Quiver/Musket Pouch).
- **Invocadores de jefes**: se compran a Mutant (Fargo) con precio y orden de progreso; no son infinitos.
- **Dinero**: botín de monedas ×1, felicidad de NPC normal, Better Taxes por defecto (escalonado por progreso).
- **Pesca**: Angler Shop con moneda propia (recompensas ligadas a misiones, sin RNG), misión nueva al instante
  (`ResetFish` + reinicio de Fargo), Better Fishing (minijuego) sin config. Fargo sigue vendiendo recompensas al
  Pescador tras N misiones (5–30) — progresión por misiones, coherente con la moneda propia.
- **Excavación**: Ore Excavator con tope 600 por acción; vena simple de QoT inactiva (Ore Excavator cargado).
- **Tiendas**: Useful NPCs mantiene Alchemist, Builder, Hephaestus, Dealer y Shooting Star; desactiva Martian y Old Champion.
- **Hitboxes**: vanilla en CoolerItemVisualEffect, WeaponDisplay y FancyWhips.
- **Mundo**: sin panel de semillas secretas; temporadas de Fargo en "Normal"; AdvancedWorldGen y HighTrees por defecto.

## 4. Begone, Evil! + Pylons Prevent Evils

- **Begone, Evil!** (`DisableCorruptionSpread` 1.3.1) **no tiene ModConfig**. Es un indicador **por mundo** guardado
  en el archivo del mundo (`CorruptionSpreadDisabled`), que vale `true` en todo mundo nuevo o sin guardar: anula
  `WorldGen.AllowedToSpreadInfections` (Corrupción, Carmesí y Sagrado) en **todo** el mundo.
- Se alterna con el comando de chat **`/spread`** (cualquier jugador; o `spread` en la consola del servidor dedicado).
  Es un interruptor: hay que ejecutarlo **una vez por mundo** y confirmar el mensaje *"Corruption Spread is now
  enabled"*; a partir de ahí, al entrar aparece el aviso naranja *"Warning: Corruption Spread is enabled"* (es lo
  esperado). Ejecutarlo dos veces lo vuelve a desactivar. Alternativa: deshabilitar el mod.
- **Quality of Terraria** tenía `NoBiomeSpread` = true por defecto, que también detiene la expansión en todo el mundo:
  pasa a `false`.
- **Pylons Prevent Evils** queda por defecto: protege solo en el radio de cada pilón activo (mal y biomas modded como
  el Astral), con limpieza activa y desgaste de rango; el Sagrado sigue extendiéndose cerca de pilones.
- Resultado: el mal existe y se extiende en el resto del mundo; los pilones protegen localmente.

## 5. Mods sin opciones de servidor o no configurables

- Sin ninguna `ModConfig`: AbilityToRead, BetterExpertRarity, BossBagInventoryGlow, CalamityModMusic, CampingMod,
  **CraftableCalamityItems**, Daybreak, DecorativePotions, **DisableCorruptionSpread**, **FishingMinigame**,
  **imkSushisMod**, **LostGirlNPCMod**, **MBAnnouncer**, PropertyPanelLibrary, SerousCommonLib, **ShowBody**, SmarterCursor.
  - imkSushisMod y Craftable Calamity Items: **sus grupos de recetas no se pueden desactivar** por config; si alguna
    receta trivializa un drop raro, la única opción es quitar el mod o aceptar la receta.
- Solo configs de cliente (no se tocan aquí): AutoReroll, BetterAutosave, CalamityHunt, CatalystMod, MountAndJourney,
  ShopExpander, TeamSpectate y el resto de mods visuales/UI.
- Configs de servidor que se quedan **todas por defecto**: AdvancedWorldGen, AutoTrash, BetterExtractinator, BetterTaxes,
  BlueMoon, BuyableStrangeDyes, CalamityMod, CalamityRarities, CalValEX, ExpandedInventory, HighTrees,
  ImproveGame/AvailableModItemConfigs, ImproveGame/FavoritedConfigs, MagicStorage, MBStats, MoreCritters, NoMoreTombs,
  PeacefulAether, Pings, PylonShield, SharedMap, ShimmerQoL, SubworldLibrary, WingSlotExtra.
- Tipos no editables por la herramienta (se dejan por defecto): diccionarios/listas (`BetterTaxes.TaxRates`,
  `OreExcavator.*Blacklist`, `PylonShield.PylonCustomConversion`, `ShimmerQoL.prefix*list`, `WeaponDisplay.ParryItems`,
  `ImproveGame.TileSpeed_Blacklist`), `BetterTaxes.SpecialInt`, `Fargowiltas.ExtraBuffSlots` (UInt32, soportado pero
  sin cambios) y objetos de UI de ImproveGame (presets).

## 6. Riesgos e interacciones a vigilar

- `BossFightLives` (DefinitiveMultiplayer): es la única decisión que **reduce** una restricción por defecto de un mod;
  confirmar que el grupo no quiere vidas limitadas.
- Reaparición: DefinitiveMultiplayer (base 5 s, ×1,5 con jefe + 3 s por jugador/muerte) y Calamity
  (`PlayerRespawnTime_BossAlive` 15 s) se solapan; se dejan ambos por defecto y no se ha comprobado cuál prevalece.
- Useful NPCs **Alchemist** vende pociones a 50 de plata: 100 pociones (umbral infinito) ≈ 50 de oro, barato a mitad de
  partida. **Hephaestus** vende tesoros de cofres pre-HM tras EoW/BoC y Fruta de vida tras Plantera. Se mantienen por
  el grind de "registrar cientos de cofres" para 4 jugadores; desactivarlos si se nota demasiado generoso.
- QoT `TravellingMerchantRefresh` (re-tirar gratis la tienda del mercader mientras está de visita) y el Dealer de
  Useful NPCs (su stock siempre, ×2,5–5) siguen activos.
- QoT `MinimapMark` (localizadores de estructuras), `Autofisher` (pesca automática, más lenta y gasta cebo) y la Varita
  de Explosiones (área, con el poder de tu mejor pico) siguen disponibles: comodidad, pero restan algo de exploración.
- Fargo `BannerRecipes`: estandartes → botín del enemigo (p. ej. 4 estandartes de Chaos Elemental → Rod of Discord).
  Es protección contra mala suerte con coste real; por eso QoT `BannerRequirement` queda en 1.
- Quality of Terraria trae presets ("I LOVE Balance", "tIMBALoader", "Turn Them OFF"): **aplicar uno desde el juego
  sobrescribe estas decisiones**. Volver a ejecutar `plan`/`apply` lo corrige.
- `SharedMap` 0.1.5.2 en los metadatos, pero el último lanzamiento usó 0.1.5.1 (el servidor de prueba también cargó
  0.1.5.1): sin cambios de config, solo se avisa.

## 7. Herramienta: validar, planificar, aplicar, restaurar

Desde la raíz del repo (el juego **cerrado** para `apply`/`restore`):

```
dotnet run --project tools/Zero.ConfigManager.Extractor -- server-config validate [--preset <id>]    # sin --preset valida los tres
dotnet run --project tools/Zero.ConfigManager.Extractor -- server-config plan  [--preset <id>] [--save-dir <dir>]
dotnet run --project tools/Zero.ConfigManager.Extractor -- server-config apply [--preset <id>] [--save-dir <dir>] [--backup-root <dir>]
dotnet run --project tools/Zero.ConfigManager.Extractor -- server-config restore "<carpeta de copia>"
dotnet run --project tools/Zero.ConfigManager.Extractor -- server-config export-registry   # regenera Core/Data/server-registry.json
```

Opciones comunes: `--preset <id>` (`relaxed`, `standard`, `challenge` = `server-config/presets/<id>.json`; **por defecto
`standard`** en `plan`/`apply`, de modo que las órdenes de siempre siguen haciendo lo mismo), `--file <json>` (un JSON propio;
tiene prioridad sobre `--preset`), `--extracted` (por defecto `tools/extracted`). Sin `--save-dir` se detecta la carpeta de
guardado (Documents / OneDrive).

- **validate**: cada grupo existe y es `ServerSide` en los metadatos, el mod no está excluido
  (CalamityDecorativePotions, NoxusBoss), la clave existe, el tipo coincide, el valor está en `[Range]` / es una opción
  válida / es un valor del enum, y no es el valor por defecto. Avisa si `_meta.modVersions` no coincide con los metadatos.
  Sin `--preset` ni `--file` valida los tres presets y comprueba que `_meta.id` coincide con el nombre del archivo.
- **plan**: solo lectura. Muestra por archivo `actual -> nuevo`, `[CREAR]`/`[MODIFICAR]`, restablecimientos y
  `[recarga]` (ReloadRequired). Avisa si la carpeta tiene el mod deshabilitado o una versión distinta.
- **apply**: se niega si tModLoader está en ejecución; copia cada archivo afectado (y registra los que no existían) en
  `%LOCALAPPDATA%\ZeroConfigManager\ServerConfigBackups\<yyyyMMdd-HHmmss>\` con `manifest.json`; edita propiedades
  sobre el JSON (conserva propiedades desconocidas y su orden, crea el archivo si falta, enums como enteros salvo
  `enumAsString`); escribe en temporal y reemplaza de forma atómica; relee y verifica; ante cualquier fallo revierte todo.
- **restore**: devuelve los archivos exactamente al estado de la copia (borra los que no existían), haciendo antes su
  propia copia `pre-restore`.

Semántica del archivo deseado: es **declarativo** para todas las configs de servidor gestionadas. Las claves listadas
toman su valor; cualquier otro miembro conocido vuelve al valor por defecto (se elimina del archivo); las propiedades
desconocidas no se tocan. Por eso el archivo lista también los valores no por defecto que se quieren conservar.

Pruebas realizadas (2026-12-08): 33 pruebas unitarias (`tests/Zero.ConfigManager.Extractor.Tests`); en una copia
temporal de `ModConfigs` + `Mods\enabled.json` + `LastLaunchedMods.txt`: validate/plan/apply/plan (0 cambios)/restore
con resultado **idéntico byte a byte**; `plan` de solo lectura sobre la carpeta real (sin cambios en disco); y un
servidor dedicado de tModLoader con `-tmlsavedirectory` apuntando a la copia cargó los 90 mods con estas configs hasta
"Choose World" sin errores de configuración. **No se ha probado la sincronización multijugador con clientes.**

## Presets de servidor

Hay **tres presets**, uno por archivo en `server-config/presets/` (`relaxed.json`, `standard.json`, `challenge.json`); cada uno
lleva `_meta` (`id`, `name`, `description`, `intent`, `comfort`, `order`), `_reasons` (motivo en español de cada clave) y los grupos
`Mod/Clase` con las claves **no por defecto**. Se incrustan en el ensamblado Core (`Data/server-presets.<id>.json`) y son la
fuente única: la herramienta (`--preset <id>`) y la página **Server** de la app usan los mismos archivos.

- **RELAXED** — "respetar aún más nuestro tiempo": menos reposición y menos paseos, sin regalar progresión.
- **STANDARD** — el estado decidido del modpack (§2–§8), **sin cambios** (mismos valores y mismos motivos que antes).
- **CHALLENGE** — "Terraria con comodidades, pero te lo ganas": solo **quita comodidades**; nunca añade dificultad.

Todos los presets son **declarativos sobre el mismo conjunto de configs** (todas las `ServerSide` del registro): las claves
listadas toman su valor y cualquier otro miembro conocido vuelve al defecto. Así cambiar de preset es determinista:
RELAXED → CHALLENGE → STANDARD deja los archivos **idénticos byte a byte** a aplicar STANDARD directamente (el planificador escribe
primero las propiedades no gestionadas, en su orden, y después las del preset, en el orden del archivo del preset).
El preset **activo** es el que tiene 0 diferencias en su plan completo; si ninguno cuadra, la app lo muestra como "Custom".

### Reglas que ningún preset rompe

Nunca se cambia: vida/daño de jefes y enemigos, IA de jefes, probabilidades de botín, dificultad del mundo, mecánicas de
Revengeance/Expert, requisitos de progresión, generación de mundo (AdvancedWorldGen, HighTrees, alturas de árbol), multiplicadores
de dinero, tiendas que se saltan jefes (Useful NPCs `martian` y `oldChampion` siguen **desactivados**), semillas secretas (panel de
Quality of Terraria `WorldFeaturePanel` desactivado) ni el bloqueo global de la expansión del mal (`NoBiomeSpread` desactivado).
Tampoco se tocan configs de cliente ni se inventan claves (todo se valida contra el registro). Lo comprueba una prueba
(`ServerPresetTests`) con una lista de claves prohibidas compilada desde el registro.

### Tabla comparativa (solo las claves que difieren entre presets)

"Defecto" = valor del mod (propiedad ausente). Una celda "(defecto)" significa que ese preset no escribe la clave.

| Mod / clave | Defecto | RELAXED | STANDARD | CHALLENGE | Por qué |
|---|---|---|---|---|---|
| DefinitiveMultiplayer `BossFightLives` | 3 | 6 (Vanilla) | 6 (Vanilla) | (defecto) 3 | Vidas por jugador y combate de jefe: Vanilla = sin límite. CHALLENGE usa el valor del mod; no se toca la vida ni el daño de los jefes. |
| Fargowiltas `UnlimitedPotionBuffsOn120` | true | (defecto) true | false | false | Pociones y cebo infinitos de Fargo solo en RELAXED; en los otros, QoT es el único sistema de pociones infinitas. |
| Quality of Terraria `NoConsume_PotionRequirement` | 30 | (defecto) 30 | 100 | 200 | Unidades que hay que tener para que una poción de buff sea infinita: RELAXED = mod; STANDARD = 100; CHALLENGE = el doble de coste de elaboración. |
| Quality of Terraria `GrabDistance` | 0 | 10 | 5 | 2 | Alcance de recogida (casillas): menos paseos a cambio de nada. |
| Quality of Terraria `ExtraToolSpeed` | 0 | 0,75 | 0,5 | 0,25 | Velocidad de herramientas (no de ataque); el poder de pico sigue limitando qué se mina. |
| Quality of Terraria `ModifyPlayerTileRange` | 0 | 4 | (defecto) 0 | (defecto) 0 | Algo más de alcance al colocar bloques; solo RELAXED. |
| Quality of Terraria `BedTimeRate` | 5 | 100 | 80 | 40 | Velocidad del salto de noche al dormir. |
| Quality of Terraria `BedOnlyOne` | false | true | (defecto) false | (defecto) false | RELAXED: un jugador durmiendo salta la noche; en los demás el salto exige consenso (regla vanilla). |
| Quality of Terraria `AlchemyGrassGrowsFaster` | false | true | true | (defecto) false | Menos grind de hierbas; CHALLENGE las deja a ritmo normal. |
| Quality of Terraria `AlchemyGrassAlwaysBlooms` | false | true | true | (defecto) false | Idem (florecen sin condiciones). |
| Quality of Terraria `PumpkinGrowsFaster` | false | true | true | (defecto) false | Idem para las calabazas. |
| Quality of Terraria `ExStorageSearchDistance` | 11 | 20 | (defecto) 11 | (defecto) 11 | Rango de detección de cofres del gestor de almacenamiento (solo comodidad). |
| Quality of Terraria `ICanSeeForeverAllBag` | false | true | (defecto) false | (defecto) false | Muestra las reglas de botín ocultas de las bolsas: solo informativo, no cambia probabilidades. |
| Quality of Terraria `TravellingMerchantRefresh` | true | (defecto) true | (defecto) true | false | CHALLENGE: sin re-tirar gratis la tienda del mercader. |
| Quality of Terraria `MinimapMark` | true | (defecto) true | (defecto) true | false | CHALLENGE: sin localizadores de estructuras; hay que explorar. |
| LuiAFK `rangerAmmo` | 3996 | (defecto) 3996 | 0 | 0 | Pila a partir de la cual la munición es infinita: RELAXED la da antes de Hardmode; los demás solo con la regla de Fargo (Hardmode + 3996). |
| LuiAFK `thrownAmmo` | 999 | (defecto) 999 | 0 | 0 | Idem para armas arrojadizas. |
| NoFishingQuests `useCustomCurrency` | false | (defecto) false | true | true | RELAXED: Angler Shop con oro; los demás con Monedas de Pescador (1–4 por misión). |
| Ore Excavator `recursionLimit` | 10000 | 1500 | 600 | 250 | Bloques máximos por excavación (el defecto 10000 vaciaría zonas enteras). |
| Useful NPCs `dealer` | true | (defecto) true | (defecto) true | false | CHALLENGE: el stock del mercader viajero solo se consigue cuando visita. |
| Useful NPCs `hephaestus` | true | (defecto) true | (defecto) true | false | CHALLENGE: menas y tesoros de cofre se consiguen explorando. |
| Useful NPCs `alchemist` | true | (defecto) true | (defecto) true | false | CHALLENGE: las pociones se elaboran, no se compran a 50 de plata. |

Iguales en los tres presets (no por defecto): CoolerItemVisualEffect `meleeModifyLevel` VisualOnly, FancyWhips `DefaultHitboxes`,
QoT `SuperVault`/`SuperVoidVault`/`SmartVoidVault` (almacenamiento), `ModifyPlayerPlaceSpeed`, `NoConsume_Ammo` y
`NoConsume_Projectile` false, `NoCD_FishermanQuest` ResetFish, `LavalessLavaSlime`, `StaffOfRegenerationAutomaticPlanting`,
`NoBiomeSpread` false, `BombsNotDamage` Item, `DisableNonPlayerBombsExplosions` FTW, `WorldFeaturePanel` false, LuiAFK
`harvesterAvailability` Disabled / `potionsEnable` false / `vanillaPotionsEnable` Disabled / `manaEnable` false, Useful NPCs
`martian`/`oldChampion` false, WeaponDisplay `UseHitbox` false / `ItemAttackCD` 3. Se conservan el almacenamiento (Magic Storage y
QoT) y las funciones cooperativas (mapa compartido, pings, espectador, teletransporte a compañeros).

### Decisiones y claves rechazadas

- **Recolectores AFK (LuiAFK `harvesterAvailability`)**: desactivados **también en RELAXED**. No cambian ninguna probabilidad,
  pero el Enemy Harvester entrega botín raro de enemigos (Rod of Discord incluido) y el Fish Harvester cajas de pesca sin que nadie
  combata ni pesque: es saltarse el encuentro, no ahorrar tiempo repetitivo. Madera y bloques ya los cubren Fargo (Lumberjack) y Useful NPCs (Builder).
- **Munición infinita**: Fargo `UnlimitedAmmo`/`UnlimitedConsumableWeapons` se quedan por defecto en los tres (solo Hardmode con
  3996, equivalente a Endless Quiver/Musket Pouch). RELAXED añade la regla de LuiAFK (3996, también antes de Hardmode); QoT
  `NoConsume_Ammo`/`NoConsume_Projectile` siguen en false en los tres (con ellos la munición sería gratis desde el primer minuto).
- **Rechazado en RELAXED por las reglas duras**: `NoConsume_SummonItem` (reintentar jefes gratis y farmear su botín),
  `LifeFruitGrowsFaster`/`LifeFruitLimit` (progresión de vida máxima), `NPCCoinDropRate`, `ModifyNPCHappiness`/`NPCHappiness`
  (dinero y precios), `SlimeExDrop`, `ShakeTreeFruit`, `GemTreeAlwaysDropGem`, alturas de árbol (botín y mundo),
  `TravellingMerchantStay` (re-tiradas ilimitadas), `BannerRequirement` (alimenta las recetas de estandarte → botín de Fargo),
  curación y maná infinitos de LuiAFK (`vanillaPotionsEnable`, `manaEnable`: cambian el combate), pilones sin restricciones,
  `ForceTownSafety` y tasas de aparición, hitboxes ampliadas (más golpes por barrido = más daño).
- **Sin efecto comprobado, se dejan por defecto**: `TownNPCGetTFIntoHouse`, `TownNPCSpawnSpeed` (STANDARD ya lo restablece por estar fuera de
  rango) y los temporizadores de reaparición (se solaparían con Calamity y DefinitiveMultiplayer sin saber cuál manda).
- **Rechazado en CHALLENGE**: subir `BannerRequirement`, tasas de aparición, vida/daño o recompensas de jefe, apagar Fargo
  `UnlimitedAmmo` (la regla Hardmode + 3996 ya es de tipo vanilla) y tocar Magic Storage, mapa compartido, pings o espectador.

### Usarlos

- **App**: página **Server** → tres tarjetas (nombre, descripción, medidor de comodidad de 3 segmentos, chip ACTIVE en la detectada).
  Elegir una tarjeta muestra sus diferencias con tus archivos; **Apply <NOMBRE>** (confirmación con el nombre del preset) la aplica.
  Copia de seguridad con motivo `Server preset <NOMBRE>`, restaurable desde Backups. Si ningún preset cuadra, aparece la nota "Custom".
  La nota del grupo sobre `BossFightLives` cambia con el preset (Vanilla en RELAXED/STANDARD; 3 en CHALLENGE).
- **Herramienta**: `server-config plan --preset challenge` (solo lectura) / `apply --preset relaxed`. Sin `--preset`: `standard`.
- **Servidor dedicado**: igual que antes (§1): aplicar en una carpeta de prueba o con `--save-dir` y copiar los archivos con el servidor detenido.

## Aplicar desde la app

La app **ZERO Configuration Manager** tiene una página **Server** (grupo MANAGE, tras Profiles) que hace lo mismo que `server-config apply`, con la misma semántica declarativa (claves listadas = valor; el resto de miembros conocidos de las configs gestionadas vuelven al defecto quitando la propiedad; las propiedades desconocidas se conservan) y **el mismo código**: el planificador vive en `src/Zero.ConfigManager.Core/ServerConfig/` y la herramienta lo usa también.

- Muestra los presets (ver arriba), el estado ("Server config applied" / "N differences" / "Game running") del preset elegido, las diferencias agrupadas por mod y config (valor actual → deseado, motivo, "Reload required", "Reset to default") y, plegadas, las claves que ya están como se desea.
- **Apply <NOMBRE>** pide confirmación (nombre del preset, resumen y aviso de recarga), se desactiva con el juego en marcha y escribe todo en **una transacción** de la app: bloqueo si tModLoader corre, copia de seguridad (motivo "Server preset <NOMBRE>", visible y restaurable desde la página Backups), escritura atómica, verificación y reversión ante fallos. Los mods que no están instalados se omiten (nunca se crean archivos para ellos); un archivo corrupto bloquea la aplicación y no se toca.
- Datos embebidos: `server-config/presets/*.json` (fuente única por preset; se incrustan en el ensamblado Core como `Data/server-presets.<id>.json`) y `src/Zero.ConfigManager.Core/Data/server-registry.json` (metadatos compactos de todos los miembros de las configs ServerSide gestionadas; **generado**, no se edita a mano). Para regenerarlo tras volver a extraer los mods: `dotnet run --project tools/Zero.ConfigManager.Extractor -- server-config export-registry`.
- Cada archivo de preset lleva además `_reasons` (`"Mod/Clase": { "clave": "motivo breve" }`), el texto que muestra la página para cada clave cambiada (también las que vuelven al defecto). `validate` lo ignora.
- La app solo escribe en la carpeta de guardado detectada (o la de `--save-dir`); para un servidor dedicado, copia los archivos resultantes a su `ModConfigs` con el servidor detenido.
## 8. Tabla completa de decisiones (todas las claves ServerSide, preset STANDARD)

Generada desde `tools/extracted`, el archivo deseado y la carpeta real (columna "Actual"; "(defecto)" = propiedad
ausente). 434 claves editables o informativas; los miembros `[JsonIgnore]` (botones/presets de UI) no se listan.

#### AdvancedWorldGen 3.1.7.10 — `WorldgenSettings` (`AdvancedWorldGen_WorldgenSettings.json`, no existe = todo por defecto)

Criterio general: Generación de mundo: no se toca (regla del modpack).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `FasterWorldgen` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `SaveOnFail` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `VanillaWeight` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `ZenithEnabler` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### AutoTrash 0.8.1.1 — `AutoTrashServerConfig` (`AutoTrash_AutoTrashServerConfig.json`, no existe = todo por defecto)

Criterio general: Valor de autoventa moderado (15 %); no afecta progresión.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `SellValue` | Int32 | `15` | (defecto) | 1..100 | Mantener defecto |  |

#### BetterExtractinator 1.2 — `ModConfigsai` (`BetterExtractinator_ModConfigsai.json`, no existe = todo por defecto)

Criterio general: Velocidad x1; Fargo y QoT ya aceleran el extractinador.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `ExSpeeed` | Single | `1` | (defecto) | 1..15 | Mantener defecto |  |

#### BetterTaxes 3.1.2 — `BetterTaxesConfig` (`BetterTaxes_BetterTaxesConfig.json`, no existe = todo por defecto)

Criterio general: Tasas por defecto escalonadas por progreso (Base 50 → SCal 5000 cobre/NPC); ingreso moderado, sin multiplicadores extremos.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `TaxRates` | Dictionary`2 | `0` | (defecto) |  | Mantener defecto | Diccionario por progreso del propio mod (tipo no editable por la herramienta); se mantiene. |
| `EnableAutoCollect` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `TimeBetweenPaychecks` | objeto | — | (defecto) | | ver sub-claves | |
| `MoneyCap` | objeto | — | (defecto) | | ver sub-claves | |
| `HappinessBoost` | Single | `0` | (defecto) |  | Mantener defecto |  |
| `ExpertModeBoost` | Single | `1.5` | (defecto) |  | Mantener defecto |  |
| `MasterModeBoost` | Single | `2` | (defecto) |  | Mantener defecto |  |

#### BlueMoon 2.0.2.2 — `BlueMoonConfig` (`BlueMoon_BlueMoonConfig.json`, no existe = todo por defecto)

Criterio general: Eventos lunares del mod con sus frecuencias por defecto (no se altera dificultad ni eventos).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `EnableBlueMoonSpawn` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `DecreaseBlueMoonSpawnRate` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `EnableCherryMoonSpawn` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `DecreaseCherryMoonSpawnRate` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `EnableHarvestMoonSpawn` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `DecreaseHarvestMoonSpawnRate` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `EnableMintMoonSpawn` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `IncreaseMintMoonSpawnRate` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### BuyableStrangeDyes 1.2.1 — `ModConfiguration` (`BuyableStrangeDyes_ModConfiguration.json`, no existe = todo por defecto)

Criterio general: Tintes cosméticos a 1 platino y solo en Hardmode: sin impacto de progresión.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `useGlobalPrice` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `globalDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `enablePreHardmode` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `AcidDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `BlueAcidDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `RedAcidDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ChlorophyteDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `GelDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `MushroomDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `GrimDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `HadesDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `BurningHadesDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ShadowflameHadesDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `LivingOceanDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `LivingFlameDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `LivingRainbowDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `MartianArmorDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `MidnightRainbowDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `MirageDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `NegativeDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `PixieDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `PhaseDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `PurpleOozeDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ReflectiveDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ReflectiveCopperDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ReflectiveGoldDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ReflectiveObsidianDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ReflectiveMetalDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ReflectiveSilverDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ShadowDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `ShiftingSandsDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `DevDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `TwilightDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `WispDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `InfernalWispDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |
| `UnicornWispDyePrice` | Int32 | `1000000` | (defecto) | 1..100000000 | Mantener defecto |  |

#### CalamityMod 2.2.4 — `CalamityServerConfig` (`CalamityMod_CalamityServerConfig.json`, no existe = todo por defecto)

Criterio general: Calamity es la columna vertebral: sus opciones de servidor quedan como Calamity las equilibra (Revengeance intacto).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `RemoveReforgeRNG` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `EarlyHardmodeProgressionRework` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BossZen` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `TownNPCsSpawnAtNight` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `TownNPCSpawnRateMultiplier` | Int32 | `1` | (defecto) | 1..10 | Mantener defecto |  |
| `PlayerRespawnTime_BossAlive` | Int32 | `15` | (defecto) | 15..60 | Mantener defecto |  |
| `BossHealthBoost` | Single | `0` | (defecto) | 0..900 | Mantener defecto | Vida de jefes: nunca se modifica. |
| `BossesStopWeather` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `DefaultDashEnabled` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `FasterBaseSpeed` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `FasterRopeClimbSpeed` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `FasterJumpSpeed` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `FasterTilePlacement` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `NerfExpertDebuffs` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ChilledWaterRework` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `RemoveLavaDropsFromLavaSlimes` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ForceTownSafety` | Boolean | `false` | (defecto) |  | Mantener defecto | Altera tasas de aparición: no se toca. |

#### CalamityRarities 1.2.2 — `CalamityRaritiesConfig` (`CalamityRarities_CalamityRaritiesConfig.json`, no existe = todo por defecto)

Criterio general: Solo colores de rareza.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `UseUniqueRarities` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### CalValEX 11.4.2 — `CalValEXConfig` (`CalValEX_CalValEXConfig.json`, no existe = todo por defecto)

Criterio general: Cosméticos/mascotas; mantener drops y NPCs del mod tal cual (no se tocan probabilidades).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `DisableVanityDrops` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `ConfigBossBlocks` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `FatDog` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `SupCombo` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `DragonballName` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `Polterskin` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `Pitbul` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `TownNPC` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `IsopodBait` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `CritterSpawns` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `GroundMountLol` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `UseFables` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AprilFoolsContent` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `DiscordRichPresence` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `OwnerOnly` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `HerosPerm` | Boolean | `false` | (defecto) |  | Mantener defecto |  |

#### CoolerItemVisualEffect 0.1.20.4 — `ServerConfig` (`CoolerItemVisualEffect_ServerConfig.json`, no existe = todo por defecto)

Criterio general: Ver decisión de meleeModifyLevel.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `meleeModifyLevel` | MeleeModifyLevel | `"Overhaul (5)"` | (defecto) | Vanilla=0, VisualOnly=1, PresetOnly=2, ServerProvide=3, StandardOnly=4, Overhaul=5 | **Cambiar → `"VisualOnly"`** | Por defecto Overhaul cambia hitbox/tiempos de las armas cuerpo a cuerpo; VisualOnly conserva los efectos visuales con mecánica vanilla (hitboxes justas). |
| `AutoBalanceData` | Boolean | `true` | (defecto) |  | Mantener defecto | Solo aplica con Overhaul; irrelevante con VisualOnly. |
| `UseItemManager` | Boolean | `false` | (defecto) |  | Mantener defecto | Herramienta de gestión de ítems; sin efecto de juego. |

#### DefinitiveMultiplayer 0.1.9 — `ServerConfig` (`DefinitiveMultiplayer_ServerConfig.json`, no existe = todo por defecto)

Criterio general: Opciones cooperativas del mod con su valor por defecto (modos de juego extra desactivados, multiplicadores 1).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `TeamToJoin` | TeamToJoinOption | `"Red (1)"` | (defecto) | None=0, Red=1, Green=2, Blue=3, Yellow=4, Pink=5 | Mantener defecto | Equipo Rojo automático: habilita funciones de equipo (QoT, teletransporte). |
| `UnlimitedTeamTeleport` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BlockUnlimitedTeleportDuringBoss` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `BossFightStatsEnabled` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `SharedHealthEnabled` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `SharedHealthBossesOnly` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `SharedHealthMultiplier` | Single | `0.75` | (defecto) | 0.5..2 | Mantener defecto |  |
| `PlayerSwapEnabled` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `PlayerSwapIntervalMinutes` | Int32 | `5` | (defecto) | 1..30 | Mantener defecto |  |
| `MarkedEnabled` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `MarkedIntervalSeconds` | Int32 | `60` | (defecto) | 15..120 | Mantener defecto |  |
| `MarkedDamageTakenMult` | Single | `1.5` | (defecto) | 1..3 | Mantener defecto |  |
| `MarkedDamageDealtMult` | Single | `1.15` | (defecto) | 1..3 | Mantener defecto |  |
| `HotPotatoEnabled` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `HotPotatoBossesOnly` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `HotPotatoIntervalSeconds` | Int32 | `90` | (defecto) | 30..300 | Mantener defecto |  |
| `HotPotatoSpeedBonusPercent` | Int32 | `25` | (defecto) | 0..100 | Mantener defecto |  |
| `HotPotatoTeamOnly` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BossFightLives` | Int32 | `3` | (defecto) | 1..6 | **Cambiar → `6`** | El defecto (3) impone un límite de 3 vidas por jugador y combate de jefe; 6 = 'Vanilla' (sin límite). Restablece la dificultad de Calamity/vanilla. REQUIERE CONFIRMACIÓN del grupo. |
| `BossFightTeamLives` | Int32 | `21` | (defecto) | 0..21 | Mantener defecto | 21 = 'Vanilla' (sin límite de vidas de equipo). |
| `BossFightDamageMultiplier` | Single | `1` | (defecto) | 0.5..3 | Mantener defecto | Daño de jefes: nunca se modifica. |
| `BossFightDamageDealtMultiplier` | Single | `1` | (defecto) | 0.5..3 | Mantener defecto | No se altera el equilibrio de combate. |
| `BossFightBossHealthMultiplier` | Single | `1` | (defecto) | 0.5..3 | Mantener defecto | Vida de jefes: nunca se modifica. |
| `RespawnBaseSeconds` | Int32 | `5` | (defecto) | 0..120 | Mantener defecto | Temporizador de reaparición propio del mod; se mantiene (posible solapamiento con Calamity PlayerRespawnTime_BossAlive). |
| `RespawnTimer` | objeto | — | (defecto) | | ver sub-claves | |
| `RespawnTimer.ExtraSecondsPerPlayer` | Int32 | `3` | (defecto) | 0..30 | Mantener defecto |  |
| `RespawnTimer.BossMultiplier` | Single | `1.5` | (defecto) | 0.5..3 | Mantener defecto |  |
| `RespawnTimer.EventMultiplier` | Single | `1` | (defecto) | 0.5..3 | Mantener defecto |  |
| `RespawnTimer.ExtraSecondsPerBossDeath` | Int32 | `3` | (defecto) | 0..60 | Mantener defecto |  |
| `RespawnHealthPercent` | Int32 | `100` | (defecto) | 1..100 | Mantener defecto |  |
| `RespawnManaPercent` | Int32 | `100` | (defecto) | 0..100 | Mantener defecto |  |
| `RespawnAtTeammateDuringBoss` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### ExpandedInventory 0.4.1 — `EIConfig` (`ExpandedInventory_EIConfig.json`, no existe = todo por defecto)

Criterio general: Páginas extra de inventario: comodidad de almacenamiento.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `NumberOfPages` | Int32 | `2` | (defecto) |  | Mantener defecto |  |

#### FancyWhips 1.1 — `FancyWhipsConfig` (`FancyWhips_FancyWhipsConfig.json`, no existe = todo por defecto)

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `DefaultHitboxes` | Boolean | `false` | (defecto) |  | **Cambiar → `true`** | true = hitboxes vanilla de los látigos (justas); false (defecto) usa hitboxes modificadas. |

#### Fargowiltas 3.3.6.7 — `FargoServerConfig` (`Fargowiltas_FargoServerConfig.json`, no existe = todo por defecto)

Criterio general: Utilidades de Fargo que reducen repetición; ventas de invocadores con precio y orden de progreso; multiplicadores de enemigos/jefes a 1.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `Mutant` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `Abom` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `Devi` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `Lumber` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `Squirrel` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `CatchNPCs` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `NPCSales` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `SaferBoundNPCs` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `Halloween` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto | Temporadas/semillas: Normal (no se fuerza dificultad de mundo). |
| `Christmas` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto |  |
| `DrunkWorld` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto | Normal. |
| `BeeWorld` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto |  |
| `WorthyWorld` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto | Normal (FTW cambia dificultad). |
| `CelebrationWorld` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto |  |
| `ConstantWorld` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto |  |
| `NoTrapsWorld` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto |  |
| `RemixWorld` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto |  |
| `ZenithWorld` | SeasonSelections | `0` | (defecto) | Normal=0, AlwaysOn=1, AlwaysOff=2 | Mantener defecto | Normal. |
| `UnlimitedAmmo` | Boolean | `true` | (defecto) |  | Mantener defecto | Infinita solo en Hardmode y con 3996 (igual que Endless Quiver/Musket Pouch vanilla): se mantiene como la única regla de munición infinita. |
| `UnlimitedConsumableWeapons` | Boolean | `true` | (defecto) |  | Mantener defecto | Igual: Hardmode + 3996. |
| `UnlimitedPotionBuffsOn120` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | Pociones/cebo infinitos con solo 30 unidades: consumible infinito casi sin coste. Las pociones infinitas quedan en QoT con umbral 100. |
| `EnemyHealth` | Single | `1` | (defecto) | 1..10 | Mantener defecto | Vida/daño de enemigos: nunca se modifica. |
| `BossHealth` | Single | `1` | (defecto) | 1..10 | Mantener defecto | Nunca se modifica. |
| `EnemyDamage` | Single | `1` | (defecto) | 1..10 | Mantener defecto | Nunca se modifica. |
| `BossDamage` | Single | `1` | (defecto) | 1..10 | Mantener defecto | Nunca se modifica. |
| `BossApplyToAllWhenAlive` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ExtraBuffSlots` | UInt32 | `22` | (defecto) | 0..99 | Mantener defecto |  |
| `AnglerQuestInstantReset` | Boolean | `true` | (defecto) |  | Mantener defecto | Reinicio de misión al terminar: menos espera; cada misión sigue exigiendo pescar. |
| `ExtraLures` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `StalkerMoneyTrough` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `RottenEggs` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BannerRecipes` | Boolean | `true` | (defecto) |  | Mantener defecto | Estandarte → botín del enemigo (Fargo, coste real en muertes). Se mantiene; por eso BannerRequirement de QoT queda en 1. |
| `IncreaseMaxStack` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ExtractSpeed` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `Fountains` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `PermanentStationsNearby` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BossZen` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `PiggyBankAcc` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ModdedPiggyBankAcc` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `FasterLavaFishing` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `TorchGodEX` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `PylonsIgnoreEvents` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `SafeTerraformers` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `DisableTombstones` | Boolean | `false` | (defecto) |  | Mantener defecto |  |

#### HighTrees 1.1.1 — `HigherTreesConfig` (`HighTrees_HigherTreesConfig.json`, no existe = todo por defecto)

Criterio general: Altura de árboles = generación/crecimiento vanilla; se deja por defecto (regla del modpack).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `MostMin` | Int32 | `5` | (defecto) | 1..1000 | Mantener defecto |  |
| `MostMax` | Int32 | `16` | (defecto) | 1..1000 | Mantener defecto |  |
| `PalmMin` | Int32 | `10` | (defecto) | 1..100 | Mantener defecto |  |
| `PalmMax` | Int32 | `20` | (defecto) | 1..100 | Mantener defecto |  |
| `GemHeightMin` | Int32 | `7` | (defecto) | 1..1000 | Mantener defecto |  |
| `GemHeightMax` | Int32 | `12` | (defecto) | 1..1000 | Mantener defecto |  |
| `SakuraHeightMin` | Int32 | `7` | (defecto) | 1..1000 | Mantener defecto |  |
| `SakuraHeightMax` | Int32 | `12` | (defecto) | 1..1000 | Mantener defecto |  |
| `WillowHeightMin` | Int32 | `7` | (defecto) | 1..1000 | Mantener defecto |  |
| `WillowHeightMax` | Int32 | `12` | (defecto) | 1..1000 | Mantener defecto |  |

#### ImproveGame 1.8.3 — `AvailableModItemConfigs` (`ImproveGame_AvailableModItemConfigs.json`, existe)

Criterio general: Valor por defecto del mod: comodidad sin romper progresión.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `AvailableMagickWand` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableSpaceWand` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableStarburstWand` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableWallPlace` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableCreateWand` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableLiquidWand` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableLiquidWandAdvanced` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailablePotionBag` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableBannerChest` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableAutofisher` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailablePaintWand` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableConstructWand` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableMoveChest` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableCoinOne` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableExtremeStorage` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableDetectorDrone` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableBaitSupplier` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableActuationRodMkII` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `AvailableShimmerBucket` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### ImproveGame 1.8.3 — `ImproveConfigs` (`ImproveGame_ImproveConfigs.json`, existe)

Criterio general: Valor por defecto del mod: comodidad sin romper progresión.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `OtherFunctions` | Object | `"—"` | (defecto) |  | Mantener defecto |  |
| `OpenConfig` | Object | `"—"` | (defecto) |  | Mantener defecto |  |
| `OpenFaq` | Object | `"—"` | (defecto) |  | Mantener defecto |  |
| `ILoveBalance` | Object | `"—"` | (defecto) |  | Mantener defecto |  |
| `FukMeCalamity` | Object | `"—"` | (defecto) |  | Mantener defecto |  |
| `AllOff` | Object | `"—"` | (defecto) |  | Mantener defecto |  |
| `ItemMaxStack` | Int32 | `9999` | (defecto) | 1..2147483647 | Mantener defecto | 9999: comodidad. |
| `QuestFishStack` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `SuperVault` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Valor actual mantenido: mochila extra = almacenamiento. |
| `SuperVoidVault` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Mantenido: recogida automática a almacenes personales. |
| `SmartVoidVault` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Mantenido: recogida inteligente. |
| `GrabDistance` | Int32 | `0` | `5` | 0..75 | Mantener valor actual `5` (no defecto) | Mantenido (+5 casillas): comodidad. |
| `ExtraToolSpeed` | Single | `0` | `0.5` | 0..1 | Mantener valor actual `0.5` (no defecto) | Mantenido (0,5): solo velocidad de herramientas, no de ataque; el poder de pico sigue limitando. |
| `ModifyPlayerPlaceSpeed` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Mantenido: construcción más rápida. |
| `ModifyPlayerTileRange` | Int32 | `0` | (defecto) | 0..20 | Mantener defecto |  |
| `TileSpeed_Blacklist` | List`1 | `"(complejo)"` | (defecto) |  | Mantener defecto |  |
| `NoConsume_SummonItem` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido a false: invocadores infinitos (incl. Truffle Worm) eliminan el coste de reintentos; Fargo vende invocadores con precio y orden. |
| `NoConsume_Ammo` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: munición infinita sin requisito de Hardmode; la regla de Fargo (HM + 3996) la sustituye. |
| `NoConsume_Projectile` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: igual que la munición (Fargo HM + 3996). |
| `NoConsume_Wire` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ImprovePrefix` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `MiddleEnableBank` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `FasterExtractinator` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BedEverywhere` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `NoSleepRestrictions` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BedTimeRate` | Int32 | `5` | `80` | 5..100 | Mantener valor actual `80` (no defecto) | Mantenido (80): salto de noche rápido; con BedOnlyOne=false requiere que todos duerman. |
| `PylonPlaceNoRestriction` | Boolean | `false` | (defecto) |  | Mantener defecto | false: pilones sin restricciones romperían la exploración. |
| `PylonTeleNoNear` | Boolean | `false` | (defecto) |  | Mantener defecto | false. |
| `PylonTeleNoNPC` | Boolean | `false` | (defecto) |  | Mantener defecto | false. |
| `PylonTeleNoDanger` | Boolean | `false` | (defecto) |  | Mantener defecto | false: no teletransporte con jefe vivo. |
| `PylonTeleNoBiome` | Boolean | `false` | (defecto) |  | Mantener defecto | false. |
| `PortableCraftingStation` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `NoPlace_BUFFTile` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `NoPlace_BUFFTile_Banner` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `NoConsume_Potion` | Boolean | `true` | (defecto) |  | Mantener defecto | Se mantiene como ÚNICO sistema de pociones infinitas (solo pociones de buff, no curación). |
| `NoConsume_PotionRequirement` | Int32 | `30` | (defecto) | 10..300 | **Cambiar → `100`** | 100 (defecto 30): requisito significativo, ≈ lo que se gastaría en muchas sesiones; quita el re-elaborar repetitivo sin regalarlo. |
| `InfiniteRedPotion` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `RedPotionEverywhere` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `RedPotionRequirement` | Int32 | `30` | (defecto) | 10..300 | Mantener defecto |  |
| `TownNPCHome` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `TownNPCGetTFIntoHouse` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido: rescatar NPC atados es exploración puntual, no grind. |
| `NPCLiveInEvil` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `TownNPCSpawnSpeed` | Int32 | `1` | `12` | 1..10 | **Restablecer a defecto** | Restablecido a 1: valor actual 12 está fuera de rango (1..10); Calamity ya ofrece su propio multiplicador. |
| `NoCD_FishermanQuest` | FishQuestResetType | `"NotResetFish (1)"` | (defecto) | Disabled=0, NotResetFish=1, ResetFish=2 | **Cambiar → `"ResetFish"`** | ResetFish: el defecto NotResetFish repite el MISMO pez y, con peces apilables, permite entregar decenas de misiones de golpe. ResetFish da misión nueva al instante. |
| `NPCCoinDropRate` | Int32 | `1` | `8` | 1..25 | **Restablecer a defecto** | Restablecido a 1: x8 de dinero de enemigos = dinero casi ilimitado. |
| `ModifyNPCHappiness` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido: felicidad fija al máximo abarata todas las tiendas (incl. invocadores) y sube ventas. |
| `NPCHappiness` | Int32 | `75` | (defecto) | 75..150 | Mantener defecto |  |
| `SlimeExDrop` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido: cambia probabilidades de botín (prohibido). |
| `LavalessLavaSlime` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Mantenido: redundante con Calamity (RemoveLavaDropsFromLavaSlimes). |
| `TravellingMerchantStay` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido: con 'refrescar' activo, un mercader permanente = re-tiradas ilimitadas de su tienda. |
| `TravellingMerchantRefresh` | Boolean | `true` | (defecto) |  | Mantener defecto | Se mantiene: re-tirar solo mientras está de visita (Dealer de Useful NPCs ya vende su stock más caro). |
| `QuickNurse` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BestiaryQuickUnlock` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `BannerRequirement` | Single | `1` | (defecto) | 0.1..10 | Mantener defecto | 1: no se abaratan estandartes (Fargo los convierte en botín). |
| `ExtraPlayerBuffSlots` | Int32 | `99` | (defecto) | 0..99 | Mantener defecto | Se mantiene: espacios de buff. |
| `AlchemyGrassGrowsFaster` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Mantenido: reduce el grind de hierbas. |
| `AlchemyGrassAlwaysBlooms` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Mantenido: reduce el grind de hierbas (no es botín de enemigos). |
| `PumpkinGrowsFaster` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Mantenido. |
| `LifeFruitGrowsFaster` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido: Fruta de vida es progresión (vida máxima); exploración de jungla. |
| `LifeFruitLimit` | Int32 | `-1` | `30` | 1..60 | **Restablecer a defecto** | Restablecido a -1 (vanilla): densidad de Fruta de vida es progresión. |
| `StaffOfRegenerationAutomaticPlanting` | Boolean | `false` | `true` |  | Mantener valor actual `true` (no defecto) | Mantenido: comodidad de cultivo. |
| `NoBiomeSpread` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: el defecto (true) detiene la expansión de Corrupción/Carmesí/Sagrado en TODO el mundo; la protección debe ser local (Pylon Shield). |
| `RespawnWithFullHP` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `DontDeleteBuff` | Boolean | `true` | (defecto) |  | Mantener defecto | Se mantiene (también en el preset 'I LOVE Balance'). |
| `JourneyResearch` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `BanDamageVar` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `NoLakeSizePenalty` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ResurrectionTimeShortened` | Int32 | `0` | (defecto) | 0..100 | Mantener defecto |  |
| `BOSSBattleResurrectionTimeShortened` | Int32 | `0` | (defecto) | 0..100 | Mantener defecto |  |
| `BanTombstone` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `LongerExpertDebuff` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `LightNotBlocked` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `BombsNotDamage` | BombsNotDamageType | `"Disabled (0)"` | `1` | Disabled=0, Item=1, ItemAndRocket=2 | Mantener valor actual `"Item"` (no defecto) | Mantenido (Item): explosivos lanzados no rompen bloques (protege construcciones). |
| `DisableNonPlayerBombsExplosions` | DisableNonPlayerBombsExplosionsType | `"Disabled (0)"` | `1` | Disabled=0, FTW=1, FTWAndExplosives=2 | Mantener valor actual `"FTW"` (no defecto) | Mantenido (FTW): solo actúa en mundos FTW. |
| `AmmoChain` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `SimpleVeinMining` | Boolean | `true` | (defecto) |  | Mantener defecto | Sin efecto: se desactiva solo al estar Ore Excavator cargado. |
| `DisableVeinMiningPopup` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `TreeGrowFaster` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ShakeTreeFruit` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido: cambia probabilidades de botín. |
| `GemTreeAlwaysDropGem` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido: cambia probabilidades de botín. |
| `MostTreeMin` | Int32 | `5` | `22` | 1..80 | **Restablecer a defecto** | Restablecido: árboles 22–36 alteran crecimiento/generación; HighTrees queda por defecto. |
| `MostTreeMax` | Int32 | `16` | `36` | 1..80 | **Restablecer a defecto** | Restablecido. |
| `PalmTreeMin` | Int32 | `10` | `22` | 1..80 | **Restablecer a defecto** | Restablecido. |
| `PalmTreeMax` | Int32 | `20` | `36` | 1..80 | **Restablecer a defecto** | Restablecido. |
| `GemTreeMin` | Int32 | `7` | `20` | 1..80 | **Restablecer a defecto** | Restablecido. |
| `GemTreeMax` | Int32 | `12` | `30` | 1..80 | **Restablecer a defecto** | Restablecido. |
| `ShareCraftingStation` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ShareInfBuffs` | Boolean | `false` | (defecto) |  | Mantener defecto | false: no multiplicar buffs infinitos entre jugadores. |
| `ShareRange` | Int32 | `-1` | (defecto) | -1..2000 | Mantener defecto |  |
| `TeamAutoJoin` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `BedOnlyOne` | Boolean | `false` | `true` |  | **Restablecer a defecto** | Restablecido a false: en cooperativo el salto de tiempo requiere consenso (regla vanilla). |
| `NoConditionTP` | Boolean | `true` | (defecto) |  | Mantener defecto | Se mantiene: teletransporte a compañeros (cooperativo). |
| `OnlyHost` | Boolean | `false` | (defecto) |  | Mantener defecto | false: grupo de amigos; cualquier jugador puede ajustar configs. |
| `OnlyHostByPassword` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `SpawnRateMaxValue` | Int32 | `50` | (defecto) | 4..100 | Mantener defecto | Se mantiene: control de aparición del jugador (como poción de batalla). |
| `SpawnRateMinValue` | Single | `0` | (defecto) | 0..1 | Mantener defecto |  |
| `EmptyAutofisher` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ExStorageSearchDistance` | Int32 | `11` | (defecto) | 5..60 | Mantener defecto |  |
| `ICanSeeForeverAllBag` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `WorldFeaturePanel` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: el panel permite activar semillas secretas (FTW, Constant, Zenith…) dentro del mundo = cambiar dificultad. |
| `WeatherControl` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `QuickShimmer` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `MinimapMark` | Boolean | `true` | (defecto) |  | Mantener defecto | Se mantiene (localizadores con coste); ver riesgos. |
| `WandMaterialNoConsume` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `DummyCustomAIStyleAllowed` | Boolean | `false` | (defecto) |  | Mantener defecto |  |

#### ImproveGame 1.8.3 — `FavoritedConfigs` (`ImproveGame_FavoritedConfigs.json`, no existe = todo por defecto)

Criterio general: Valor por defecto del mod: comodidad sin romper progresión.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `FavoriteIntroduction` | Object | `"—"` | (defecto) |  | Mantener defecto |  |

#### MagicStorage 0.7.0.11 — `MagicStorageServerConfig` (`MagicStorage_MagicStorageServerConfig.json`, no existe = todo por defecto)

Criterio general: Almacenamiento: valores por defecto.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `allowAutomatonToMoveIn` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `auditLog` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `localHostAdmin` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `automatonHappiness` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### MBStats 0.4.10 — `MBStatsConfigServer` (`MBStats_MBStatsConfigServer.json`, no existe = todo por defecto)

Criterio general: Estadísticas de combate en el chat: solo informativo.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `ShowDamageDealt` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ShowDamageTaken` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ShowTimeAliveDeathCount` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `ShowAverageDPS` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `UseTimeAliveInstead` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `CountAllMobs` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `ClampDamage` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `DamageContribution` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### miningcracks_take_on_luiafk 1.2.5 — `LuiAFKConfig` (`miningcracks_take_on_luiafk_LuiAFKConfig.json`, no existe = todo por defecto)

Criterio general: Comodidades de construcción/almacenamiento de LuiAFK se mantienen.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `harvesterAvailability` | String | `"Expert+"` | (defecto) | Disabled / Normal+ / Expert+ / Master+ | **Cambiar → `"Disabled"`** | Disabled: los recolectores AFK incluyen Enemy Harvester (botín raro de enemigos, p. ej. Rod of Discord, sin combatir) y Fish Harvester (cajas AFK). Madera/bloques ya cubiertos por Fargo (Lumberjack) y Useful NPCs (Builder). |
| `potionsEnable` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: 'Unlimited X' cuesta 30 pociones; duplica el sistema de pociones infinitas sin umbral significativo. |
| `vanillaPotionsEnable` | String | `"1 Unlimited Potion Present"` | (defecto) | Disabled / Always / 1 Unlimited Potion Present | **Cambiar → `"Disabled"`** | Disabled: con una poción ilimitada presente, 90+ pociones de curación y 225+ de maná quedaban infinitas. |
| `PaperAmountForScrollCrafting` | Int32 | `5` | (defecto) | 0..100 | Mantener defecto |  |
| `ultimateBattlerTimer` | String | `"Before Enable"` | (defecto) | Disabled / Before Enable / Before Disable | Mantener defecto |  |
| `manaEnable` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: maná ilimitado elimina la gestión de recursos del mago (225 pociones menores de maná). |
| `superTools` | Boolean | `true` | (defecto) |  | Mantener defecto | Velocidad de herramientas: comodidad. |
| `boneEnable` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `merchantEnable` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `builderEnable` | Boolean | `true` | (defecto) |  | Mantener defecto | Constructores automáticos: comodidad de construcción. |
| `worldRemoverEnable` | Boolean | `true` | (defecto) |  | Mantener defecto | Taladro mejorado: construcción. |
| `moneyEnable` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `killerEnable` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `magnetEnable` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `neededQuests` | Int32 | `5` | (defecto) | 0..100 | Mantener defecto | Anzuelos extra cada 5 misiones: ligado a progreso. |
| `rangerAmmo` | Int32 | `3996` | (defecto) | 0..10000 | **Cambiar → `0`** | 0 (desactivado): infinita en pre-Hardmode con 3996; la regla de Fargo (HM) la sustituye. |
| `thrownAmmo` | Int32 | `999` | (defecto) | 0..10000 | **Cambiar → `0`** | 0 (desactivado): arrojadizas infinitas con solo 999; Fargo cubre HM + 3996. |

#### MoreCritters 0.5.4 — `MoreCrittersConfig` (`MoreCritters_MoreCrittersConfig.json`, no existe = todo por defecto)

Criterio general: Tasas de aparición de critters por defecto.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `MonkeySpawnRate` | Single | `1` | (defecto) | 0..4 | Mantener defecto |  |
| `CowSpawnRate` | Single | `1` | (defecto) | 0..4 | Mantener defecto |  |
| `TruffletSpawnRate` | Single | `1` | (defecto) | 0..4 | Mantener defecto |  |
| `LizardSpawnRate` | Single | `1` | (defecto) | 0..4 | Mantener defecto |  |
| `RattlesnakeSpawnRate` | Single | `1` | (defecto) | 0..4 | Mantener defecto |  |
| `SnowyOwlSpawnRate` | Single | `1` | (defecto) | 0..4 | Mantener defecto |  |
| `AxolotlSpawnRate` | Single | `1` | (defecto) | 0..4 | Mantener defecto |  |

#### NoFishingQuests 3.2.0.5 — `Config` (`NoFishingQuests_Config.json`, no existe = todo por defecto)

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `useCustomCurrency` | Boolean | `false` | (defecto) |  | **Cambiar → `true`** | true: la tienda del Pescador cobra Monedas de Pescador (1–4 por misión) en vez de oro (oro x2 era barato a mitad de partida). Las recompensas siguen ligadas a misiones, sin RNG. |
| `minAnglerCoins` | Int32 | `1` | (defecto) | 1..10 | Mantener defecto | Se mantiene (1). |
| `maxAnglerCoins` | Int32 | `5` | (defecto) | 1..10 | Mantener defecto | Se mantiene (5; el mod usa límite superior exclusivo → 1–4). |
| `goldMultiplier` | Single | `2` | (defecto) | 0.5..10 | Mantener defecto | Irrelevante con moneda propia. |

#### NoMoreTombs 2.1 — `Configuration` (`NoMoreTombs_Configuration.json`, no existe = todo por defecto)

Criterio general: Sin lápidas: comodidad (Fargo/QoT no duplican).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `NoTombstones` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `NoDeathMessage` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `TownNPCTombs` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `NoTownNPCTombs` | Boolean | `false` | (defecto) |  | Mantener defecto |  |

#### OreExcavator 0.8.9 — `OreExcavatorConfig_Server` (`OreExcavator_OreExcavatorConfig_Server.json`, no existe = todo por defecto)

Criterio general: Valores de servidor por defecto: carga normal de objetos, sin modo creativo, sin multiplicador de mena.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `showWelcome` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `recursionLimit` | Int32 | `10000` | (defecto) | -2147483648..2147483647 | **Cambiar → `600`** | 600 (defecto 10000): límite por excavación = defecto del cliente; impide que un cliente suba a 10000 y excave zonas enteras. |
| `allowDiagonals` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `chainPlacing` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `chainSeeding` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `chainPainting` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `allowQuickWhitelisting` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `manaConsumption` | Single | `0` | (defecto) | 0..6 | Mantener defecto |  |
| `oreMultiplier` | Single | `1` | (defecto) | 1..5 | Mantener defecto | 1: no se multiplican menas. |
| `teleportLoot` | Boolean | `false` | (defecto) |  | Mantener defecto | false (no recomendado en multijugador). |
| `safeItems` | Boolean | `false` | (defecto) |  | Mantener defecto | false. |
| `creativeMode` | Boolean | `false` | (defecto) |  | Mantener defecto | false: no consumir/ignorar poder de pico sería trampa. |
| `aggressiveModCompatibility` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `allowPickaxing` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `tileBlacklistToggled` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `tileBlacklist` | HashSet`1 | `"(complejo)"` | (defecto) |  | Mantener defecto |  |
| `allowHammering` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `wallBlacklistToggled` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `wallBlacklist` | HashSet`1 | `"(complejo)"` | (defecto) |  | Mantener defecto |  |
| `allowReplace` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `itemBlacklistToggled` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `itemBlacklist` | HashSet`1 | `"(complejo)"` | (defecto) |  | Mantener defecto |  |

#### PeacefulAether 0.1.2 — `PeacefulAetherConfig` (`PeacefulAether_PeacefulAetherConfig.json`, no existe = todo por defecto)

Criterio general: Propósito del mod (Aether sin enemigos); no altera progresión.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `DisableLifeRegeneration` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `DisableTakingDamage` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `DisableDealingDamage` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `DisableMobSpawn` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### Pings 0.3.0.4 — `ServerConfig` (`Pings_ServerConfig.json`, no existe = todo por defecto)

Criterio general: Pings cooperativos con valores por defecto.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `PingsPerPlayer` | Int32 | `3` | (defecto) | 1..10 | Mantener defecto |  |
| `PingDuration` | Int32 | `300` | (defecto) | 10..1800 | Mantener defecto |  |
| `PingCooldown` | Int32 | `1` | (defecto) | 1..60 | Mantener defecto |  |

#### PylonShield 2.1.1 — `PylonShieldServerConfig` (`PylonShield_PylonShieldServerConfig.json`, no existe = todo por defecto)

Criterio general: Protección LOCAL alrededor de pilones (Corrupción/Carmesí y modded como Astral); con limpieza activa y desgaste de rango por defecto.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `PylonRequireActive` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `PylonPreventEvils` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `PylonPreventModded` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `PylonBlockProjectile` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `PylonPreventHallow` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `PylonActiveClean` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `PylonBlockSolution` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `PylonActiveCleanDelay` | Single | `100` | (defecto) | 10..1000 | Mantener defecto |  |
| `PylonActiveCleanRandom` | Single | `20` | (defecto) | 1..200 | Mantener defecto |  |
| `PylonUpkeepTilesPerDay` | Int32 | `5` | (defecto) | 0..20 | Mantener defecto |  |
| `PylonUpkeepRate` | Single | `1` | (defecto) | 0.25..5 | Mantener defecto |  |
| `PylonCustomConversion` | Dictionary`2 | `"(complejo)"` | (defecto) |  | Mantener defecto |  |
| `PylonDebugMode` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `PylonServerAuth` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### SharedMap 0.1.5.2 — `ServerConfig` (`SharedMap_ServerConfig.json`, no existe = todo por defecto)

Criterio general: Compartir mapa manual activo; auto-compartir desactivado (sin sincronización periódica innecesaria).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `autosharesettings` | objeto | — | (defecto) | | ver sub-claves | |
| `autosharesettings.enable` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `autosharesettings.interval` | Int32 | `15` | (defecto) | 5..60 | Mantener defecto |  |
| `allowsend` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `allowrequest` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `sharecooldown` | Int32 | `1` | (defecto) | 0..60 | Mantener defecto |  |
| `requestcooldown` | Int32 | `1` | (defecto) | 0..60 | Mantener defecto |  |

#### ShimmerQoL 1.1.5.5 — `Config` (`ShimmerQoL_Config.json`, no existe = todo por defecto)

Criterio general: Comodidades de Shimmer por defecto (Aether Well, brújula post-EoC, de-transmutar cofres de bioma desactivado).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `transmuteTooltip` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `compoundTooltip` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `wellCrafting` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `wellAether` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `unrestrictLunarBrick` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `tooltipFix` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `sellAetherCompass` | Int32 | `100` | (defecto) | 0..100 | Mantener defecto |  |
| `postEyeCompass` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `sellAetherPylon` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `shimmerPylon` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `aetherPylonNPCS` | Int32 | `1` | (defecto) | 0..20 | Mantener defecto |  |
| `enableConduit` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `aetherPrefixing` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `usePrefixWhitelist` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `prefixWhitelist` | List`1 | `"(complejo)"` | (defecto) |  | Mantener defecto |  |
| `usePrefixBlacklist` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `prefixBlacklist` | List`1 | `"(complejo)"` | (defecto) |  | Mantener defecto |  |
| `nerfPrefixing` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `detransmuteBoosters` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `detransmuteUnsafeWalls` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `detransmuteBricks` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `detransmuteBiomeChests` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `aetheriumBlockTransmute` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### SubworldLibrary 2.3.0.1 — `Config` (`SubworldLibrary_Config.json`, no existe = todo por defecto)

Criterio general: Precarga de subservidores por defecto.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `PreloadSubservers` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### UsefulNPCs 3.0.4 — `UsefulConfig` (`UsefulNPCs_UsefulConfig.json`, no existe = todo por defecto)

Criterio general: NPC de suministros (Alchemist, Builder, Hephaestus, Dealer, Shooting Star) se mantienen.

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `dealer` | Boolean | `true` | (defecto) |  | Mantener defecto | Se mantiene: stock del mercader con precio x2,5–5. |
| `builder` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
| `hephaestus` | Boolean | `true` | (defecto) |  | Mantener defecto | Se mantiene: menas por progreso y tesoros de cofre tras EoW/BoC (evita registrar cientos de cofres para 4 jugadores); ver riesgos. |
| `alchemist` | Boolean | `true` | (defecto) |  | Mantener defecto | Se mantiene: suministros/pociones a 50 plata; ver riesgos. |
| `martian` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: vende monturas raras, llaves de bioma (20 de oro) y accesorios expertos de jefes. |
| `oldChampion` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: duplica a Mutant/Deviantt de Fargo con invocadores de enemigos raros sin el requisito de haberlos matado. |
| `shootingStar` | Boolean | `true` | (defecto) |  | Mantener defecto |  |

#### WeaponDisplay 1.20.1 — `ConfigurationServer` (`WeaponDisplay_ConfigurationServer.json`, no existe = todo por defecto)

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `UseHitbox` | Boolean | `true` | (defecto) |  | **Cambiar → `false`** | false: hitbox vanilla en vez de la hitbox ampliada del barrido. |
| `ItemAttackCD` | Int32 | `4` | (defecto) | 1..20 | **Cambiar → `3`** | 3 ≈ vanilla (0,33 de la animación); el defecto 4 da más golpes por barrido. |
| `CanParry` | Boolean | `true` | (defecto) |  | Mantener defecto | Solo afecta a armas de la lista; se mantiene. |
| `ParryItems` | List`1 | `"(complejo)"` | (defecto) |  | Mantener defecto | Lista por defecto. |

#### WingSlotExtra 1.4.9 — `WingSlotGameplayConfig` (`WingSlotExtra_WingSlotGameplayConfig.json`, no existe = todo por defecto)

Criterio general: Varias alas en secuencia desactivado (equilibrio).

| Clave | Tipo | Defecto | Actual | Rango / opciones | Decisión | Motivo |
|---|---|---|---|---|---|---|
| `AllowMultipleWings` | Boolean | `false` | (defecto) |  | Mantener defecto |  |
| `LoadoutSupportEnabled` | Boolean | `true` | (defecto) |  | Mantener defecto |  |
