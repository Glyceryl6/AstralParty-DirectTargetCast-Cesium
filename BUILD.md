# DirectTargetCast 1.6.2 - Build Notes

## Project

- Target framework: `netstandard2.0`
- SDK: CesiumLoader 4.1.14
- Runtime: Unity IL2CPP + HybridCLR
- No Harmony dependency

## World-target selection

`Features/AimService.World.cs` owns the map selection session. It captures a left-button press/release at FairyGUI Stage and uses the SDK held-button edge as a fallback, deduplicated by frame. Actual hand art and operation buttons block world selection; the full hand container does not. A valid `UICom_AttrInfo` nameplate click resolves its `PlayerData`, and only an accepted picker click cancels the stock click. The click-consumed frame is skipped during panel refresh.

- `Targeting.DetectPanelTarget` uses native player rows, world nameplates and the stock scene ray. Native `Card.GetTargetPlayers()` and the skill selector remain authoritative for target restrictions. Land selection uses native range and building-slot checks.
- A skill-only panel can be shown. The world session requires the local player's current `CARD` operation and revalidates the native sequence and hand before every request.
- A sent action enters a non-interactive waiting state. No additional request is made until a new `CardSN` arrives, the stock UI permits action, and state settles for 0.20 seconds. The waiting state may survive temporary hand-panel hiding; it terminates on a turn/room change, move phase, manual cancellation or a 25-second timeout. No speculative use-count increments or finished-SN edits are made by the picker.
- If the original target remains usable, refresh its actions; otherwise collect cards with at least one native valid target and switch to retarget mode. Click a card/skill, then aim the stock line. No automatic target selection is performed.
- `WorldTargetSelectionPanel` uses the stock preview HUD and native card renderers. Group key: ID, temporary status, purification count, effective cost, current description. The representative GUID and widget identity are checked before use. Each click consumes one card. `debug.world_selection` logs input and state only when enabled.

### Manual regression checks

1. Click a monster model, its nameplate, a teammate and an empty buildable land while the local player's effect-card action is ready. Check both the selection list and native outline. Check a skill-only target as well.
2. Click a monster without any applicable action; its stock Buff information must remain accessible. Do not open a picker over a modal dialog, during another player's turn, or after dragging the camera.
3. With multiple uses available, use a duplicate card and check that the count drops after the new action is ready; verify a building that grants an extra use can continue without closing the list.
4. Kill the original monster while another valid target remains. Confirm the list changes to retarget mode, then click a card, aim and use it on the new target. Check invalid/out-of-range targets cannot submit. If no further action is permitted, the list closes.
5. Test cancellation, a delayed response, phase changes, and a pooled/replaced card widget. No duplicate request is allowed. Check all five languages.

## Archived source

The old extra-hotkey and quick-card-panel source is retained but intentionally not compiled:

```text
Disabled/
├── LegacyHotkeys/
│   ├── NativeHotkeyGroup.cs
│   ├── HotkeyChord.cs
│   ├── AimService.Skills.Legacy.cs
│   └── DirectTargetCastMod.Legacy.cs
└── LegacyQuickPanel/
    ├── CardSelectionPanel.cs
    ├── LocalTooltip.cs
    ├── AimService.Cards.Legacy.cs
    └── AimService.Legacy.cs
```

`DirectTargetCast.csproj` contains:

```xml
<Compile Remove="Disabled/**/*.cs;Features/CardSelectionPanel.cs;Features/LocalTooltip.cs;Framework/Settings/NativeHotkeyGroup.cs;Input/HotkeyChord.cs" />
```

Do not remove this exclusion unless those legacy features are intentionally restored and their references are reconnected.

The game's native skill shortcut is not an extra Mod shortcut. `OnNativeSkillShortcutKeyDown` remains only to route the original game shortcut through the same aim flow as the original skill button.

## Build requirements

Place game-version-matched references in `refs/`:

- `CesiumLoader.SDK.dll`
- `AstralParty.Runtime.dll`
- `UnityEngine.CoreModule.dll`
- `UnityEngine.PhysicsModule.dll`
- `UnityEngine.InputLegacyModule.dll`
- `Unity Timer.dll`
- `UniTask.dll`
- `Google.Protobuf.Runtime.dll`
- `FairyGUI.dll` (if provided separately)

Build with the SDK version and game references used by the target installation. The `Build/TargetRules.targets` and `Build/Languages.targets` tasks generate embedded C# constants before compilation.

## Notes

The current environment does not include the game reference DLLs or .NET SDK, so this source revision has not been compiled here. Verify the Stage click capture order, FairyGUI card rendering, and native card/skill requests in a local game build before release.
