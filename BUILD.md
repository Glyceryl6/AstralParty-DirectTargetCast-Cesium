# DirectTargetCast 1.6.0 - Build Notes

## Project

- Target framework: `netstandard2.0`
- SDK: CesiumLoader 4.1.14
- Runtime: Unity IL2CPP + HybridCLR
- No Harmony dependency

## New world-target selection flow

`Features/AimService.Cards.cs` binds a Stage touch-end capture while the hand-card panel is active. A world click is resolved through the existing `Targeting.DetectPanelTarget` and `Targeting.DetectPanelLand` paths.

- Monster cards are filtered through `Card.GetTargetPlayers()` and the current card action's native validity.
- Tile cards are filtered through the original land range and building-slot checks.
- The skill button is shown only when the current skill is ready and its native target list contains the selected monster.
- Selection revalidates the action sequence, card state, target, range, and building ids before calling the native request.
- The panel uses a separate `UIExpression_Com_Preview` instance and `UICom_Card` thumbnails rendered by `CommonUIManager.RendererCardInRoom`.
- Monster and tile highlighting use the existing `Targeting` / `LandAimVisual` paths.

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
