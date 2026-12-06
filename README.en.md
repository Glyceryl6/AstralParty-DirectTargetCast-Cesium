# DirectTargetCast

**Version:** 1.6.5
**Author:** Glyceryl6
**CesiumLoader SDK:** 4.1.14

DirectTargetCast lets you click a monster, teammate or tile on the map, then choose an available effect or building card from a compact target-selection panel. If the current skill can affect the selected character, the panel also shows a **Use Skill** button.

## Features

### Click a character to choose a card

- Left-click a monster or teammate during your own card action phase.
- If your hand contains a valid effect card or your active skill can target that character, a selection panel appears.
- The panel shows scaled full-card previews, including artwork, name, cost, and description.
- Click a card to use it on the selected character directly. You do not need to drag the hand card or open the native target-selection window.
- If the current active skill can also target the character, a **Use Skill** button appears below the cards.
- Clicking another valid target switches the target. Clicking an empty area with no valid target closes the panel.

### Resize and follow the target

- The picker uses the native rounded monster-Buff background. Its close control and **Use Skill** button are cloned from native game buttons instead of being drawn by the mod.
- Drag the title bar to move the window; drag any edge or corner to resize it. The mod captures pointer input during both operations so the map does not pan at the same time. Full card previews scale proportionally while the title, count badges and tooltip text keep their font sizes. The chosen size is retained for the current mod session.
- Hover a card to see the same native-style cast prompt used by aim mode, including the card name and, where applicable, estimated damage or healing. In retarget mode only the card name is shown until a new target is selected.
- A highlighted border and an independently mounted native mark line connect the picker to the highlighted map target, even while the original expression window is hidden.
- The picker follows the target when the camera moves or zooms. When the target is outside the view, the window stays in its last position and the connection line is hidden until the target returns.
- Normal clicks on the left teammate information list open the native player details, not the picker. Active card/skill aiming can still select a legal teammate there.

### Click a tile to choose a card

- Left-click a tile on the map.
- If an effect or building card can be used on that tile, the corresponding card list appears.
- Click a card to use it. Building cards still check whether the tile allows construction and whether it is already occupied.
- Clicking another tile switches the list; clicking empty space closes it.

### Target and action checks

- The panel appears only when it is your turn, the native game allows card actions, and at least one card or skill is valid for the selected target.
- No panel is shown when neither an applicable card nor a valid skill is available.
- Character lists contain only cards whose native target list includes that character.
- Tile lists contain only effect/building cards valid for that tile, including range and building-slot checks.
- The skill button appears only when the current skill is ready and its native target list includes the selected character.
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
3. During your own action phase, left-click a monster, teammate or tile on the map.
4. Click an available card in the popup. If **Use Skill** is shown, you can use it directly.
5. Click another target to switch the list, or click an empty area to close it.

## Continuing an action

- After a card request, the list stays visible in a disabled waiting state until the game confirms the action and publishes the next usable action. After a skill request, the picker closes immediately because the native skill request consumes the current card-action sequence.
- Continue on the same valid target. If that target is defeated or no longer has available actions (for example, after construction occupies a tile), the list switches to retarget mode when other valid targets exist.
- Click a card or skill in retarget mode, then aim the native line and click the new valid target. The mod never chooses a target or uses the remaining cards on its own.
- Identical cards share a thumbnail with a count at its lower left. Temporary, purified, differently priced or differently described cards are not merged. A click uses one copy.
- Close with the × button, Escape, right click, or a click on blank space. The list closes when the turn changes, no legal actions remain, or confirmation times out.
- Monster map nameplates can also be clicked. The left player action list keeps its native information click; it remains selectable while aiming a card or skill. A skill-only list is allowed if the native skill is ready for that target.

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
| `cards.skip_effect_result_animation` | `true` | Skip the result-card flip when you use an effect card; counter cards are unaffected |
| `cards.skip_teammate_effect_result_animation` | `true` | Skip the result-card flip when a teammate uses an effect card. When disabled, the native animation is shown on this client only; teammates’ own clients, opponents, and counter cards are unaffected |
| `debug.world_selection` | `false` | Log world target clicks and action state for troubleshooting |

The additional skill shortcut and the old quick-card panel are no longer available.

## Compatibility

- The target panel is shown only when the native game allows the local player to perform card actions.
- Card availability, native target lists, distance, and tile/building state are checked again before a request is sent.
- Existing restrictions for PvP, spectators, replays, and unsupported map modes remain unchanged.
- The mod does not bypass server validation or modify card/skill effects.

## Reporting issues

If the target panel does not appear, include the game version, selected target, a screenshot of your hand, and the CesiumLoader console log.
