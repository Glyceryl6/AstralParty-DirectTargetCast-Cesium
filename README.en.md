# DirectTargetCast

**Version:** 1.9.1
**Author:** Glyceryl6
**CesiumLoader SDK:** 4.1.14

Right-click a monster, player, tile, or a player in the turn-order list to see available cards and skills. You can also skip the effect/building card flip animation for yourself and your teammates.

## How to use

1. In a supported PvE or campaign battle, **right-click** a monster, player or tile during your card action phase.
2. Right-click a player in the left turn-order list to select them directly. The row uses the game’s native hover highlight. Left-clicking still opens native player information or switches the camera.
3. When multiple characters occupy a tile, only targets with a currently available action (an effect card, active skill, or direct-use card) are listed, with their portraits and names; a player or monster that the current hand cannot affect is not shown. Player names are blue, monster names are orange-red, and a highlighted border marks the selected target. Use the page arrows when there are more targets. Monster health is displayed beside each name; the selected monster and its information are brought forward. When tile-targeted cards are available and valid character targets are listed, the tile is also available as an entry.
4. **Left-click** a target in the list to update the available cards and skills. After a card is used, if the current target has no remaining action, the picker switches to another valid target on the same tile; invalid targets are not left in the list.
5. Left-click a card or **Use Skill** to use it. Right-click another target or turn-order row to switch; click blank space, ×, or press Escape to close.

## Other features

- Scaled full card previews show art, cost, description and counts for identical cards. The count decreases when the game confirms success. Within one target selection, card groups keep fixed positions for the whole session: hand refreshes/reordering and count changes never move the other cards; a completed group stays in place as a dimmed ×0 placeholder so later cards never slide under the pointer. Switching targets or reopening the picker starts a fresh order. The top of the window shows card uses.
- Select yourself and expand Direct-use cards to access supported cards that need no target. This section starts collapsed to prevent accidental use.
- Drag the window's top area to move it, or its edges and corners to resize it. The window follows its map target or stays anchored to the turn-order row.
- Hover a card to see the native-style cast prompt and estimated damage or healing when applicable.
- Native hand-card dragging, click-to-aim and the skill shortcut remain available. In retarget aim mode, left-click confirms the target and right-click cancels aiming.
- After a card is used, the panel waits for the game's confirmation. It refreshes if another action is allowed, including when a card or character effect reduces skill cooldown; if dismissed, it can be reopened once the action is ready.
- Independently skip effect/building card flip animations for yourself or teammates. Counter cards are unaffected.
- Supports active skills that target a tile (e.g. characters 122, 129, 130 and 306): click the skill button, then left-click a valid tile to cast without the native tile-selection window.

## Configuration

Configuration file:

```text
AstralParty_ModLoader/mods/DirectTargetCast/config.json
```

| Setting | Default | Description |
|---|---:|---|
| `cards.enabled` | `true` | Enable effect/building card targeting |
| `skills.enabled` | `true` | Enable active-skill targeting |
| `cards.drag.monster_direct.enabled` | `true` | Allow dragging a native hand card directly onto a map monster |
| `cards.drag.teammate_direct.enabled` | `false` | Allow dragging a native hand card directly onto a teammate. When disabled, dropping a card on a teammate will not cast it immediately; use the native selection window or the action bar instead |
| `cards.drag.monster_preselect.enabled` | `true` | Show the native monster pre-selection list while dragging monster-target cards |
| `cards.skip_effect_result_animation` | `true` | Skip the result-card flip when you use an effect or building card; counter cards are unaffected |
| `cards.skip_teammate_effect_result_animation` | `true` | Skip the result-card flip when a teammate uses an effect or building card. When disabled, the native animation is shown on this client only; teammates’ own clients, opponents, and counter cards are unaffected |
| `target.map_players.enabled` | `true` | Include players in map target lists. Disable to select monsters or tiles only; players remain selectable via the turn-order list |
| `debug.world_selection` | `false` | Log right-click target selection for troubleshooting |

The additional skill shortcut and the old quick-card panel are no longer available.

## Development: one-command build, package and deploy

The project root includes the reusable script [Publish-Mod.ps1](Publish-Mod.ps1). Copy it to the root of any mod project and run it without filling in a mod name, version or archive path:

```powershell
.\Publish-Mod.ps1
```

The script runs `apcsm build`, then `apcsm package`, finds the newest package belonging to the current mod in the project directory, and extracts it with 7-Zip into the fixed game mods directory (default `G:\Steam\steamapps\common\Astral Party\8vJXn6CN\AstralParty_ModLoader\mods`). Extraction only overwrites files in the archive and keeps an existing `config.json`.

- If you already ran `apcsm build` and `apcsm package`, deploy only with `.\Publish-Mod.ps1 -DeployOnly`.
- `-SkipBuild` and `-SkipPackage` skip individual steps.
- `-ZipPath` selects a specific archive; `-ModsDir` and `-SevenZipPath` override the mods directory and 7-Zip path.

## Compatibility

- The panel opens during your own card action phase when an applicable card or skill is available.
- Card, skill, distance and building rules remain those of the original game.
- Existing restrictions for PvP, spectators, replays, and unsupported map modes remain unchanged.
- The mod does not bypass server validation or modify card/skill effects.

## Reporting issues

If the target panel does not appear, include the game version, selected target, a screenshot of your hand, and the CesiumLoader console log.
