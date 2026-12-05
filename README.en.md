# DirectTargetCast — Direct Target Casting for Cards and Skills

**Version:** 1.5.2

**Mod ID:** `DirectTargetCast`  
**SDK:** CesiumLoader 4.1.14

Directly aim at valid targets instead of opening the original target-selection windows. The mod keeps the game's original validation and request flow.

## Features

### Active skills

- For supported single-target skills, click the original **Use Skill** button to enter aim mode, then click a valid target. You can also hold the button, drag to a target and release.
- Reuses the original marker line and target highlights. Releasing without a valid target cancels the aim instead of opening the native selection window.
- A separate circular target badge appears to the left of the original button: the native healing icon for player targets and the native attack icon for monster/enemy targets. PvP always uses the attack icon.
- The badge keeps its custom-drawn circle and shadow, with deep pink `#ff2c91`, an approximately 1 mm black outline and an opaque icon. The native mark-HUD icon keeps its original aspect ratio.
- Hovering the badge, the native skill component or its target-tip icon uses the game's native tooltip mechanism and shows the actual target type (such as “Targets monsters”, “Targets teammates”, “Targets self / teammates” or “Targets enemy players”), rather than the generic “Skill target” label. The original tooltip text is restored when the badge is removed. Hovering does not trigger a skill, and the badge is not covered or dimmed by the cooldown overlay.
- Unsupported, multi-target or unavailable skills keep the original behavior.
- The default shortcut is `G`; it can be changed in the game's native key-binding settings.

### Quick Effect Cards panel

- Click the **Quick Effect Cards** header above the skill controls to expand or collapse the panel. The header text is larger. The panel appears as soon as the battle hand is available, even when it is not your turn; cards remain disabled until you can act.
- The panel is temporarily hidden behind CardWindow, skill cut-in and other modal windows, but its expanded/collapsed state is preserved and restored when those windows close. Repeated card uses and skill animations no longer require reopening the panel.
- Cards are grouped by their actual target: player (self, teammate, or self/teammate), monster, player/monster, tile, and building. Enemy-player or unusual player-target combinations use a separate player group. Each entry shows a thumbnail and copy count; hovering shows the card name.
- Battle cards such as Attack, Defend and Counter are excluded from this panel.
- Card thumbnails can be selected directly and show the card name on hover; building cards also show the native building details. The hit area now sits inside an interactive group container so click and hover events reach the card.
- Select a card to enter its corresponding action:
  - **Player/monster target:** shows the native marker line; click a valid highlighted target to use the card.
  - **Tile target:** highlights the tile; click a valid tile to use the card.
  - **Building card:** ignores ordinary card range, but requires a valid empty building slot and shows the native building preview.
  - **Self target:** enables the bottom **Confirm Use** button.
- Unsupported cards and cards with no currently valid target are grayed out.
- An invalid target is highlighted red and displays **Unavailable** below the target prompt. The aim line also turns bright red. Clicking it does nothing and keeps aim mode active.
- When no target is selected, a clear left-click instruction appears near the pointer. Clicking a non-target area cancels the current aim. Selecting another card replaces the previous selection.
- Panel aiming shows only the target/card prompt; it does not show the monster information panel used during physical card dragging.
- The panel is temporarily hidden by `FightWindow`, `LandShopWindow`, `RelicWindow`, card-selection windows and skill cut-ins; its expanded state is restored when the window closes. Press `F8` to expand/collapse the panel (rebindable in the native key settings).
- In the original hand, player/monster-target effect cards and building cards can be clicked without dragging to enter aim mode. Left-click a valid target to use it; invalid targets show a red highlight and ray. Clicking empty space cancels. Clicking settles the card at its original hand position without replaying the return tween on cancellation.
- Building cards also support native hand-card single-click aim: click a building card, move the aim line to an empty valid building tile, then left-click the tile to place the building immediately. Valid tiles show the native tile highlight and building preview; hovering for about one second also displays the native tile information; invalid tiles stay red and do not submit. Clicking outside a tile cancels. Native drag placement remains unchanged.
- When aiming at a teammate or monster, an estimated healing/damage value appears below the target prompt. This works for physical hand-card dragging, single-click aiming and the quick panel. Monster damage includes the current effects of Ninja Throwing Darts, Piercing Gun, Mark, Reverse Scale, Fragile Core, Ashes and Stabilization Core. A marked monster adds a flat 1 damage regardless of mark stacks, shown as “(mark +1)”; separate relic bonuses still apply.
- Fixed prompt copy is always white; only the target name is red and the card/skill name is green, regardless of the stock preview component's default text tint.

### Original hand-card dragging

The original hand-card drag flow remains available. Supported player, monster, tile and building cards can still use the existing drag-to-target behavior. Monster information and Buff previews remain available during physical card dragging. Direct map targeting of monsters and the native `BattlePreMonsterWindow` pre-selection list have independent settings: `cards.drag.monster_direct.enabled` controls map-based monster drops, while `cards.drag.monster_preselect.enabled` controls whether the pre-selection list appears during dragging. Either can remain enabled without the other. If both are disabled, monster selection falls back to the native `BattleSelectMonsterWindow`.

## Target rules

- Card categories are read from `CardInfoConfigure.CardType`, `CardTargetType`, `IsContainSelf`, `IsContainPlayer`, `IsContainMonster`, `IsFriendly` and `IsHostile`; no per-card ID list is maintained in JSON.
- The panel only lists recognized non-battle effect cards and building cards. Attack, Defend and Counter cards are excluded.
- Ordinary tile-effect cards keep the native range check. Building cards are classified separately and are not limited by ordinary card range.
- Cards requiring multiple tile selections keep the original selection flow.
- Skill target categories and target-count parameters remain in `Resources/target_rules.json` because no single native API has yet been confirmed to replace those rules.

## Configuration

Configuration path:

```text
AstralParty_ModLoader/mods/DirectTargetCast/config.json
```

- `cards.enabled`: enables the quick-card panel and card target casting.
- `skills.enabled`: enables active-skill target casting.
- `skills.shortcut`: skill-aim shortcut; defaults to `G`.
- `cards.panel.enabled`: show the quick-card panel; defaults to `true`. Disabling it does not disable native hand-card targeting.
- `cards.panel.toggleShortcut`: quick-card panel expand/collapse shortcut; defaults to `F8`.
- `cards.drag.monster_direct.enabled`: allow dragging a hand card directly onto a monster on the map; defaults to `true`.
- `cards.drag.monster_preselect.enabled`: show the native monster pre-selection list while dragging a monster-target card; defaults to `true`.

For dense monster groups, disable `cards.drag.monster_direct.enabled` and leave `cards.drag.monster_preselect.enabled` enabled to choose a specific monster from the list. If both are disabled, dropping on a monster falls back to the native monster-selection window. These settings affect physical hand-card dragging only; the quick-card panel and click-to-aim are unchanged. Both shortcuts can also be changed in the game's native key-binding page.

## Installation

1. Exit the game.
2. Back up and remove the old `DirectTargetCast` DLL and metadata.
3. Place the new DLL, mod metadata and configuration under `mods/DirectTargetCast/`.
4. Launch the game. Do not load the old and new versions together.

## Compatibility and validation

This source update targets CesiumLoader SDK 4.1.14. The delivery is an incremental source package and does not include a compiled DLL verified in-game. The custom pink skill badge tooltip size, red/green/white prompt colors, native hand-card single-click animation, panel state and hiding over FightWindow/LandShopWindow/RelicWindow, panel shortcut/config toggle, monster pre-selection drag behavior, estimated healing/damage values, red target rays and building previews still require in-game testing. Estimates are client-side previews based on the native card description and current target state; the server remains authoritative. Cards without a parseable numeric effect value do not display an estimate.

Quick target casting is not enabled in PvP, tutorial, spectator, replay or unsupported solo modes.

### Languages

The mod's targeting instructions, quick-card categories, skill badge tooltips, impact previews and keyboard settings follow the game language (Simplified Chinese, Traditional Chinese, English, Japanese and Korean). The skill badge displays the actual target category, such as “Targets monsters” or “Targets teammates.” Native card, character and skill names still come from the game.
