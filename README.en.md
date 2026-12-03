# Direct Target Casting

[简体中文](README.md)

Point your effect cards and active skills at their targets instead of repeatedly opening target-selection windows. Designed for cooperative PvE and campaign maps in Astral Party. It does not change card or skill range, effects, costs or cooldowns.

## Install / upgrade

If upgrading from PointCast, exit the game and remove the old mod DLL and metadata (or move its entire directory away) before installing the renamed mod. To preserve settings, copy the old `config.json` into the new mod directory; the legacy numeric shortcut is imported when the new shortcut setting is absent.

Install CesiumLoader 4.1.14 (or a compatible later release). Put the compiled `DirectTargetCast.dll` and `DirectTargetCast.json` in `AstralParty_ModLoader/mods/DirectTargetCast/`, then restart the game. The source archive must be built first; see [BUILD.md](BUILD.md).

## Effect cards

Drag a supported single-target card from your hand onto a player in the action list or a player/monster on the map. A valid target is highlighted and a local preview shows “Use [card name in green] on [target name in red]”. Release the left mouse button to use the card. If you release outside the hand without a valid target, the mod attempts the normal selection or confirmation flow. Drop back into the hand to cancel. Unsupported and multi-step cards retain their original behavior.

## Active skills

A circular aim button appears to the left of the normal skill button when the current skill is supported. It uses the game's healing or attack icon. Hold and drag from it to a valid target, or click it and then click the target. Press **G** to start aiming with the keyboard. Press Esc, right click, or press the shortcut again to cancel; release without a valid target to cancel. A valid target shows the same colored preview using the current skill name. The preview is local only and does not send a mark or quick chat message. Both buttons obey the same skill restrictions. The aim button stays hidden if the skill is unsupported or UI space/assets are unavailable.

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
