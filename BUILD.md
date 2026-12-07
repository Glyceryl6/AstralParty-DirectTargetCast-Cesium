# DirectTargetCast 1.6.7 - Build Notes

## Project

- Target framework: `netstandard2.0`
- SDK: CesiumLoader 4.1.14
- Runtime: Unity IL2CPP + HybridCLR
- No Harmony dependency

## World-target selection

`Features/AimService.World.cs` owns the map selection session. It captures a left-button press/release at FairyGUI Stage and uses the SDK held-button edge as a fallback, deduplicated by frame. Actual hand art and operation buttons block world selection; the full hand container does not. A valid `UICom_AttrInfo` nameplate click resolves its `PlayerData`, and only an accepted picker click cancels the stock click. The click-consumed frame is skipped during panel refresh.

- `Targeting.DetectPanelTarget` accepts native player rows only when explicitly aiming; the initial world click rejects them at press/release and in target detection. The world picker otherwise uses map nameplates and the stock scene ray. Native `Card.GetTargetPlayers()` and the skill selector remain authoritative for target restrictions. Land selection uses native range and building-slot checks.
- A skill-only panel can be shown. The world session requires the local player's current `CARD` operation and revalidates the native sequence and hand before every request.
- A sent action enters a non-interactive waiting state. No additional request is made until a new `CardSN` arrives, the stock UI permits action, and state settles for 0.20 seconds. A map click outside the picker during this wait hides the picker but preserves the pending server state, including clicks over the native player/action list. Closing the picker or pressing Escape/right-click has the same behavior. When another card action is ready, a still-visible picker resumes and refreshes against the new `CardSN` and native hand; if it was dismissed, the old session is cleared and the next map click opens a fresh picker. The wait terminates on a turn/room change, move phase, or a 25-second timeout. No speculative use-count increments or finished-SN edits are made by the picker.
- `WorldTargetSelectionPanel` uses `UICom_BuffInfo.di` (or the stock mark-preview background if the Common component cannot be created), native card renderers and a two-layer rounded outline. The close control prefers a native close button (`BattleRelicInfo`, `Rule`, or `ActivityPopup` package), then falls back to a self-contained button if those optional packages are unavailable; the skill action clones the complete `UIHandCard_Com_Skill` component so the original button skin, text, cooldown overlay and state transitions are retained. The fallback does not depend on any original UI package.
- The title bar uses FairyGUI's native draggable/`StartDrag` flow to move the panel itself. Eight opaque `GComponent` edge/corner hit areas capture touch movement with `EventContext.CaptureTouch`; their opaque hit regions keep Unity's camera controller from treating the gesture as a map drag. The root remains at scale 1; only whole card visuals scale. User size is session-local, viewport-clamped, and is not persisted to config.
- World target projection follows the game's own `UIBattleInfoPanel` convention: `WorldToScreenPoint`, invert screen Y, then pass raw screen coordinates to `GRoot.GlobalToLocal`. Do not multiply by Stage/Screen ratios. `FollowTarget` retains the last visible window position when projection is unavailable and preserves the chosen offset after dragging or resizing. `SkillAimLine` attaches the native 1013 effect to a full-screen graph under `GRoot`, above the picker, so the connection remains visible even when the original expression window is hidden.
- Card requests enter the native action wait state. Skill requests call the native `RequestReleaseSkillBySelectTarget`, which clears `CardSN` immediately; the picker closes after a skill is submitted and the skill-aim title is used during retarget aiming instead of the card-wait label.
- The extra `TargetPreview` instance uses the same native aim prompt and `CardImpactPreview` without receiving pointer input; it is hidden on wait/retarget aim/close and disposed on detach.
- Card grouping uses the native card renderers. Group key: ID, temporary status, purification count, effective cost, current description. The representative GUID and widget identity are checked before use. Each click consumes one card. `debug.world_selection` logs input and state only when enabled. `cards.skip_effect_result_animation` skips the result-window display when the viewed player uses an ordinary `CardType.Effect` card or a `CardType.Build` card inheriting the stock `Card_Building.CardCallBack`. `cards.skip_teammate_effect_result_animation` independently skips the same display when a same-team player uses either supported card type; the setting is local to this client. Opponents, reversed-card results and `CardType.Counter` cards keep the native result flow. The movement-state cleanup used by cards 20011 and 20026 is retained.

### Manual regression checks

1. Click a monster model, its nameplate, a teammate and an empty buildable land while the local player's effect-card action is ready. Check both the selection list and native outline. Include target names with nested UBB formatting, image/link tags and literal bracketed text; the title must show readable text without injected formatting. Check a skill-only target as well.
2. Click a monster without any applicable action; its stock Buff information must remain accessible. Do not open a picker over a modal dialog, during another player's turn, or after dragging the camera.
3. With multiple uses available, use a duplicate card and check that the count updates after the next action is ready; verify cards that grant an extra use keep the open picker usable. Repeat after dismissing the picker with its close button, Escape, right-click, a map click, and a click on a native player-info row while the request is pending; once the next action is ready, the picker should reopen on a new target click.
4. Kill the original monster while another valid target remains. Confirm the list changes to retarget mode, then click a card, aim and use it on the new target. Check invalid/out-of-range targets cannot submit. If no further action is permitted, the list closes.
5. Test cancellation, a delayed response, phase changes, and a pooled/replaced card widget. No duplicate request is allowed. Check all five languages.
6. Resize the picker from each edge and corner. Release outside the window and verify no card is used, UI labels keep their size and thumbnails remain within the panel. Test many cards and changed resolution.
7. Hover damage/heal/building cards and compare their tooltip against click-to-aim. Verify the tooltip cannot intercept a click and disappears on release/cancel/wait. Test the native background and optional glow.
8. Click the left teammate row during a valid action: its native info window should open; while aiming a valid card/skill, the same row must remain selectable. Check camera pan/zoom and off-screen/re-entry behavior. Verify the connection line follows the target even if the expression window is hidden.
9. Toggle `cards.skip_effect_result_animation` and `cards.skip_teammate_effect_result_animation` independently. Verify local-player and same-team effect/building-card results follow their respective settings, while opponents, counter cards and reversed-card results retain the native presentation. Repeat on a second client to confirm each client controls only its own display.
10. Drag the title bar and all eight resize handles. Confirm the map does not move during either operation, both native and fallback close buttons respond, and the full native skill component retains the game's hover/pressed/cooldown states. Use a skill and verify the picker closes instead of showing the card-wait label.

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
