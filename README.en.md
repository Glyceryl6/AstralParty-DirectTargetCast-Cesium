# DirectTargetCast

**Version:** 1.6.0
**Author:** Glyceryl6
**CesiumLoader SDK:** 4.1.14

DirectTargetCast lets you click a monster or tile on the map, then choose an available effect or building card from a compact target-selection panel. If the current skill can affect the selected monster, the panel also shows a **Use Skill** button.

## Features

### Click a monster to choose a card

- Left-click a monster during your own battle action phase.
- If your hand contains an effect card that can target that monster, a selection panel appears.
- The panel shows scaled full-card previews, including artwork, name, cost, and description.
- Click a card to use it on the selected monster directly. You do not need to drag the hand card or open the native target-selection window.
- If the current active skill can also target the monster, a **Use Skill** button appears below the cards.
- Clicking another monster switches the target. Clicking an empty area with no valid target closes the panel.

### Click a tile to choose a card

- Left-click a tile on the map.
- If an effect or building card can be used on that tile, the corresponding card list appears.
- Click a card to use it. Building cards still check whether the tile allows construction and whether it is already occupied.
- Clicking another tile switches the list; clicking empty space closes it.

### Target and action checks

- The panel appears only when it is your turn, the native game allows card actions, and at least one card is valid for the selected target.
- No panel is shown when no applicable card is available.
- Monster lists contain only cards whose native target list includes that monster.
- Tile lists contain only effect/building cards valid for that tile, including range and building-slot checks.
- The skill button appears only when the current skill is ready and its native target list includes the selected monster.
- Card and skill use still go through the game's native requests, cost checks, action sequence numbers, and server confirmation.

### Existing features retained

- Native hand-card dragging and the native monster pre-selection list.
- Click-a-hand-card-to-aim behavior.
- Aiming through the original **Use Skill** button and the game's native skill shortcut.
- Building previews, target highlights, native mark line, colored target prompt, and five languages.

The extra skill shortcut and the previous quick-card panel have been removed. Their source files are preserved under `Disabled/` and excluded from compilation.

## How to use

1. Install and enable DirectTargetCast.
2. Enter a supported PvE or campaign battle.
3. During your own action phase, left-click a monster or tile on the map.
4. Click an available card in the popup. If **Use Skill** is shown, you can use it directly.
5. Click another target to switch the list, or click an empty area to close it.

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
| `cards.drag.monster_preselect.enabled` | `true` | Show the native monster pre-selection list while dragging monster-target cards |

The additional skill shortcut and the old quick-card panel are no longer available.

## Compatibility

- The target panel is shown only when the native game allows the local player to perform card actions.
- Card availability, native target lists, distance, and tile/building state are checked again before a request is sent.
- Existing restrictions for PvP, spectators, replays, and unsupported map modes remain unchanged.
- The mod does not bypass server validation or modify card/skill effects.

## Reporting issues

If the target panel does not appear, include the game version, selected target, a screenshot of your hand, and the CesiumLoader console log.
