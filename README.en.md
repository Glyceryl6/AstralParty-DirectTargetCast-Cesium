# Direct Target Casting

[简体中文](README.md)

Point your effect cards and active skills at their targets instead of repeatedly opening target-selection windows. Designed for cooperative PvE and campaign maps in Astral Party. It does not change card or skill range, effects, costs or cooldowns.

## Install

Install CesiumLoader 4.1.14 (or a compatible later release). Put the compiled `DirectTargetCast.dll` and `DirectTargetCast.json` in `AstralParty_ModLoader/mods/DirectTargetCast/`, then restart the game. The source archive must be built first; see [BUILD.md](BUILD.md).

## Effect cards

Drag a supported single-target card from your hand onto a player in the action list or a player/monster on the map. A valid target is highlighted. Release the left mouse button to use the card. If you release outside the hand without a valid target, the mod attempts the normal selection or confirmation flow. Drop back into the hand to cancel. Unsupported and multi-step cards retain their original behavior.

## Active skills

A circular aim button appears to the left of the normal skill button when the current skill is supported. It uses the game's healing or attack icon. Hold and drag from it to a valid target, or click it and then click the target. Press **G** to start aiming with the keyboard. Press Esc, right click, or press the shortcut again to cancel; release without a valid target to cancel. Both buttons obey the same skill restrictions. The aim button stays hidden if the skill is unsupported or UI space/assets are unavailable.

## Configuration

Edit `AstralParty_ModLoader/mods/DirectTargetCast/config.json` or use the loader's configuration tool. Changes are reloaded automatically.

| Key | Default | Purpose |
| --- | --- | --- |
| `cards.enabled` | `true` | Enable card targeting |
| `skills.enabled` | `true` | Enable skill targeting |
| `skills.shortcutKey` | `103` | Unity KeyCode number (103=G, 104=H, 106=J, 0=disabled) |

Native shortcut conflicts disable the custom shortcut. This initial version configures the key through the mod configuration, not the game's native keyboard menu.

This is an initial source release awaiting compilation and in-game verification. PvP, tutorial, replay, spectator and standalone single-player modes are outside its initial scope. Use only where mods are permitted. If there is an issue, disable the affected module and re-enter the game; keep DirectTargetCast warnings for troubleshooting.
