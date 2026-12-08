# UI design spec (decided by the orchestrator — implement as written)

## Tokens (`src/Zero.ConfigManager.App/Themes/Tokens.xaml`, the only place colors/sizes are defined)
- Colors: Bg #101216 · Bg2 #191D24 · Surface #202630 · SurfaceHover #262D39 · SurfaceRaised #2A3240 ·
  Stroke #FFFFFF14 · StrokeStrong #FFFFFF26 · Accent #3D8BFF · AccentHover #5A9DFF · AccentSoft #3D8BFF26 ·
  Text #F3F5F8 · Text2 #929CAB · Text3 #6B7482 · Success #43C98B · Warning #E9B44C · Error #EF6464
  (+ each status at 15% alpha as `*Soft`). Background brush: vertical gradient Bg → #0C0E11, plus a radial accent
  glow (#3D8BFF at 8% alpha) top-left of the content area.
- Type: `Segoe UI Variable Display/Text` fallback `Segoe UI`. Display 28 SemiBold · Title 20 SemiBold ·
  Subtitle 16 SemiBold · Body 14 · Caption 12 · Overline 11 SemiBold, letter-spaced, uppercase, Text3.
- Spacing 4/8/12/16/24/32. Radius: controls 8, cards 12, pills 999. Icons: `Segoe Fluent Icons` (fallback
  `Segoe MDL2 Assets`), 16px.
- Motion: hover color 100 ms; toggle thumb 120 ms; page enter fade + translateY 8→0 in 180 ms (CubicEase out);
  pending bar slide-up 200 ms. Shadows only on dialogs and toasts.

## Shell
- Custom chrome (`WindowChrome`, caption 40px, own min/max/close buttons; close hover = Error). Default 1280×800,
  min 1024×680. Try Mica (`DwmSetWindowAttribute` DWMWA_SYSTEMBACKDROP_TYPE=2 + dark mode attribute) and fall back
  silently to the gradient.
- Left nav rail 248px, Bg2, right border Stroke. Top: brand block — "ZERO" (26px Black, letter spacing 0.3em,
  Text) with a 2px accent gradient underline 28px wide, then "Configuration Manager" Caption Text2 and
  "CALAMITY CO-OP" Overline. Groups with Overline headers: OVERVIEW (Dashboard, Performance) · SETTINGS
  (Graphics & Lighting, Audio & Ambience, Interface & HUD, Accessibility, Advanced) · MANAGE (Profiles, Server,
  Backups, Settings). Item 40px, radius 8, icon + label; hover SurfaceHover; selected Surface + 3px accent bar at left +
  Text; others Text2. Bottom: game status pill (dot + text): green "tModLoader closed", amber "tModLoader running".
- Content: header row (page title Display + one-line subtitle Text2; right: search box 320px, radius 8, Surface,
  magnifier glyph, placeholder "Search settings…", Ctrl+F focuses, Esc clears). Content padding 32, max width 1200.
- Game-running banner under the header when running: WarningSoft background, Warning 1px border, text
  "tModLoader is running. Settings are read-only until the game closes; pending changes can be applied
  automatically when it exits."
- Pending bar: floating card bottom-center (width min(900, content), 64px, SurfaceRaised, accent left border 3px),
  visible when pending > 0: "N pending changes" + "Review" link (opens dialog listing Mod · Setting: old → new,
  each removable) + Discard (ghost) + Apply (accent). When the game runs Apply is disabled and a checkbox
  "Apply when game closes" (bound to AppSettings) is shown.

## Reusable controls
- Buttons: Accent (filled), Secondary (Surface + Stroke), Ghost (transparent), Danger (Error text, ErrorSoft hover).
  Height 36, padding 16×0, radius 8, disabled 40% opacity.
- ToggleSwitch (CheckBox style): 40×20 track, Stroke track/Text3 thumb off, Accent track/white thumb on.
- Slider: 4px track, accent fill, 16px thumb; paired with a 72px numeric box; respects step; floats show up to
  3 decimals.
- ComboBox, TextBox, NumberBox styled to tokens; thin overlay scrollbars.
- SettingCard (row): left = label (Body SemiBold) with 6px accent dot when modified, description (Caption Text2,
  max 2 lines, full text in tooltip), chips (Pending = AccentSoft "Pending", "Reload required", "Default unknown");
  right = editor (by type) + reset icon button (visible on hover or when modified; tooltip "Reset to default
  (value)"). Disabled with reason tooltip when the mod is missing or the file is corrupt.
- StatCard (Dashboard), PresetCard, StatusChip (OK/Warning/Error/Neutral), ToastHost (top-right stack, 340px,
  4 s auto-dismiss, colored left bar), DialogHost (in-window modal: dim #000000AA, card 560px, title, body,
  buttons; used for confirm, preview and import flows).

## Pages
- **Dashboard**: hero card (Surface with accent-glow gradient): "ZERO: CALAMITY CO-OP" Title, compatibility status
  chip ("Compatible" / "N mods missing" / "Version differences"), tModLoader path. Stat grid (responsive 4→2
  columns): Supported mods detected (x / y), Active preset, Modified settings, Pending changes, Last backup
  (relative time). Quick actions: Choose preset, Create backup now, Open ModConfigs folder, Rescan. Mod
  compatibility table: mod, installed version, tested version, status chip.
- **Performance**: two groups. "Official presets" — 5 PresetCards in a responsive row (name in Title with letter
  spacing, hardware line, 5-segment quality meter, visual summary; ACTIVE chip + accent border when detected
  active). "Personal" — CUSTOM card (dashed Stroke border) active when no preset matches. Selecting a card shows a
  detail panel: description, trade-offs, "What will change" list (only settings whose value differs from the
  current effective value: Mod · Setting: current → new; settings of missing mods listed as skipped), Apply button →
  confirm dialog with the same concise preview → transaction → toast. No FPS numbers anywhere.
- **Category pages** (Graphics & Lighting, Audio & Ambience, Interface & HUD, Accessibility, Advanced): one
  generic page. Sections per mod (header: display name, version chip, status chip, "Reset mod" ghost button);
  subheader per config when a mod has several; registry `header` values become small Overline separators.
  Accessibility shows category Accessibility + `alsoIn` Accessibility. Empty state when nothing applies.
- **Search**: non-empty search shows results across all categories, grouped by category then mod, same cards.
- **Profiles**: "Official" (5 read-only rows, Apply) and "Personal" (cards: name, description, created, settings
  count; Apply, Rename, Duplicate, Export, Delete) + "Save current as profile" + "Import…". Import → preview dialog
  (warnings: modpack id, missing mods, version differences, ignored settings; change list) → Apply.
- **Server**: header card (ZERO server configuration; two lines: only the host's files matter, synced to clients on join; "Open ModConfigs folder"). "Server presets": three cards RELAXED / STANDARD / CHALLENGE like the Performance cards (name, one-line Spanish description, "Comfort" 3-segment meter, ACTIVE chip on the card whose full plan has no differences; a "Custom" note when none matches). Detail card of the selected preset: name, status chip ("Server config applied" / "N differences" / "Game running"), Spanish intent, summary and the accent button "Apply <NAME>" (confirm dialog names the preset, with counts and reload note, disabled with tooltip while the game runs). "Differences" (of the selected preset): per mod, per config cards of rows (label, reason in Spanish, current → desired, "Reload required" and "Reset to default" chips); a collapsed "Already as desired (N)" list; info cards for Evil spread (spreads normally; active pylons protect locally via Pylon Shield) and the group decision (boss-fight lives: Vanilla in RELAXED/STANDARD, the mod default 3 in CHALLENGE).
- **Backups**: "Create backup now" + "Full snapshot"; list (date, reason, kind chip, files, validity chip); expand
  to see files with per-file Restore; Restore all; Delete (disabled for the last valid backup with tooltip).
- **Settings**: detected save dir and install dir with Browse… override and "Use automatic"; apply-when-closed
  toggle; backup retention number; Open logs folder; About (version, modpack id, "No telemetry. Works offline.").
