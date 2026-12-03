# Direct Target Casting

[简体中文](README.md)

Point your effect cards and active skills at their targets instead of repeatedly opening target-selection windows. Designed for cooperative PvE and campaign maps in Astral Party. It does not change card or skill range, effects, costs or cooldowns.

## Install / upgrade

If upgrading from PointCast, exit the game and remove the old mod DLL and metadata (or move its entire directory away) before installing the renamed mod. To preserve settings, copy the old `config.json` into the new mod directory; the legacy numeric shortcut is imported when the new shortcut setting is absent.

Install CesiumLoader 4.1.14 (or a compatible later release). Put the compiled `DirectTargetCast.dll` and `DirectTargetCast.json` in `AstralParty_ModLoader/mods/DirectTargetCast/`, then restart the game. The source archive must be built first; see [BUILD.md](BUILD.md).

## Effect cards

Drag a supported card from your hand. The large native use area is hidden during this drag, and the card art retains 82% of its original opacity. The original animated arrow is preserved without an additional reticle.

Point the mouse cursor or any of the four corners of the card art at a player in the action list or a player/monster on the map. A valid cursor hit takes priority. If the cursor has no valid target, the closest valid hit corner wins. A valid target uses the original mark highlight and local colored preview. Release the left mouse button to use the card. Release outside the hand with no valid target to open the original selection or confirmation flow. Drop back into the hand to cancel.

Unsupported cards, cards with no explicit target and additional-choice cards retain the native drag behavior. Card 20007 retains the native flow when two targets are required. PvP remains outside this mod's scope. The mouse cursor and the four card corners are the actual hit-test points, regardless of the animated arrow's current frame.

## Active skills

A label-free circular aim button appears to the left of the normal skill button when the current skill is supported. It reuses the original pink Move button resource at about 88% of its size, including its native hover and press states. It uses the game's healing icon for player-type targets and attack icon for monster or enemy targets. Enemy-type skills can target a valid enemy player or monster, as determined by the original game. Hold and drag from it to a valid target, or click it and then click the target. Press **G** to start aiming with the keyboard using the original mark-line effect. Press Esc, right click, or press the shortcut again to cancel; release without a valid target to cancel. A valid target shows the original mark HUD preview with spaced text, a red default target name and green action name. Supported UBB styling in player nicknames (including colors, gradients and bold) is preserved, with bounded font sizes and no links or images. The preview is local only and does not send a mark or quick chat message. Both buttons obey the same skill restrictions. The aim button stays hidden if the skill is unsupported or UI space/assets are unavailable.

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

This is a source release awaiting compilation and in-game verification. PvP, tutorial, replay, spectator and standalone single-player modes are outside its initial scope. Use only where mods are permitted. If there is an issue, disable the affected module and re-enter the game; keep DirectTargetCast warnings for troubleshooting.
