# Direct Target Casting

[简体中文](README.md)

Point your effect cards and active skills at their targets instead of repeatedly opening target-selection windows. Designed for cooperative PvE and campaign maps in Astral Party. It does not change card or skill range, effects, costs or cooldowns.

## Install / upgrade

If upgrading from PointCast, exit the game and remove the old mod DLL and metadata (or move its entire directory away) before installing the renamed mod. To preserve settings, copy the old `config.json` into the new mod directory; the legacy numeric shortcut is imported when the new shortcut setting is absent.

Install CesiumLoader 4.1.14 (or a compatible later release). Put the compiled `DirectTargetCast.dll` and `DirectTargetCast.json` in `AstralParty_ModLoader/mods/DirectTargetCast/`, then restart the game. The source archive must be built first; see [BUILD.md](BUILD.md).

## Effect cards

Drag a supported card from your hand. The large native use area is hidden during this drag, and the card art retains 82% of its original opacity. The original animated arrow is preserved without an additional reticle.

Point the mouse cursor or any of the four corners of the card art at a player in the action list or a player/monster on the map. A valid cursor hit takes priority. If the cursor has no valid target, the closest valid hit corner wins. A valid target uses the original mark highlight and local colored preview. When the target is a monster, its stock selection-row panel with HP, Max HP, ATK, DEF, state and buff icons is embedded inside the same rounded tip frame. The frame expands to contain both the monster row and the instruction text. The panel is read-only and does not intercept targeting. Release the left mouse button to use the card. Release outside the hand with no valid target to open the original selection or confirmation flow. Drop back into the hand to cancel.

Supported land-target and building cards can also be dragged directly onto a tile. Valid tiles use the game's original highlight; building cards show the original building preview. Release the left mouse button to use the card without opening the tile-selection window. Invalid or out-of-range tiles fall back to the original selection flow. Cards that require multiple tiles keep the original flow.
Card targeting is no longer maintained as a list of card IDs in JSON. The mod reads `CardInfoConfigure.CardType` and `CardTargetType` at runtime: `Effect + Target` identifies player/monster-targeted effects, with `IsContainPlayer` and `IsContainMonster` determining the target category; `Effect + Land` identifies ordinary tile effects and uses `Params[0] + CardAddDistance` for range; `Build` combined with a `Card_Building` action identifies a building card, which has no ordinary card-range limit but still requires an empty building slot.

Unsupported cards, cards with no explicit target and additional-choice cards retain the native drag behavior. Card 20007 retains the native flow when two targets are required. PvP card and skill direct casting remains disabled. The mouse cursor and the four card corners are the actual hit-test points, regardless of the animated arrow's current frame.

## Active skills

For supported single-target skills, the original **Use Skill** button becomes the aiming entry point; no extra skill button is created. Click the button once to enter aim mode, then click a valid target to cast; or hold and drag the button toward a valid target and release to cast. An invalid target cancels the attempt and does not open the native target-selection window.

- A target icon appears to the left of the button text: the original healing icon for player targets, and the original attack icon for monster/enemy targets. PvP always shows the attack icon. Unsupported character skills do not show an icon and keep the original behavior.
- The game's native skill shortcut and the mod shortcut (default **G**) can both enter aim mode. After entering aim mode with a shortcut, click a valid target to cast. Press Esc, right-click, or click the skill button again to cancel.
- The aim line starts at the original skill button and reuses the native marker effect. Target highlighting also uses the game's original marker callbacks.
- Player skills can target the left action list or map characters. Monster skills target monsters on the map. Enemy-type skills remain limited to the original candidate list.
- A valid target shows the stock marker HUD tip with a red target name and green current skill name. The tip is local only; it does not send a quick phrase or marker.
- Unsupported, multi-target or currently unavailable skills keep the original game flow.

## Keyboard settings

Open **Settings → Keyboard settings → Direct Target Casting → Aim skill**, click the shortcut row and press the new key. Single keys and Ctrl/Shift/Alt chords are supported. Backspace clears the shortcut; Esc cancels editing. Edit one mod shortcut at a time. Native shortcut conflicts are rejected; avoid conflicts with other mods manually.

## Configuration

Edit `AstralParty_ModLoader/mods/DirectTargetCast/config.json` or use the loader's configuration tool. Changes are reloaded automatically.

| Key | Default | Purpose |
| --- | --- | --- |
| `cards.enabled` | `true` | Enable card targeting |
| `skills.enabled` | `true` | Enable skill targeting |
| `skills.shortcut` | `"G"` | Skill aim shortcut, e.g. `"H"`, `"Ctrl+G"`, `"None"` (disabled) |

The in-game keyboard row and the mod config share the same value. Native key conflicts disable the shortcut until you choose another key.

This is a source release awaiting compilation and in-game verification. In PvP, supported skills only show the attack icon; direct casting remains disabled. Tutorial, replay, spectator and standalone single-player modes are outside its initial scope. Use only where mods are permitted. If there is an issue, disable the affected module and re-enter the game; keep DirectTargetCast warnings for troubleshooting.
