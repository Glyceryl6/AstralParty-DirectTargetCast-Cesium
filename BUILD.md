# DirectTargetCast 1.7.1 - Build Notes

## Project

- Target framework: `netstandard2.0`
- SDK: CesiumLoader 4.1.14
- Runtime: Unity IL2CPP + HybridCLR
- No Harmony dependency

## World-target selection

`Features/AimService.World.cs` owns the map selection session. It captures right-button press/release at FairyGUI Stage (button 1) and uses the SDK mouse edge as a fallback, deduplicated by frame and accepted button. Left-button presses only dismiss an open picker or confirm an explicit retarget aim; ordinary native left clicks are not consumed. Actual hand art and operation buttons block world selection; the full hand container does not. Floating `UICom_AttrInfo` / `UICom_PlayerAttrInfo` subtrees do not supply the map target ID. Scene rays find the actor or underlying tile instead; only an accepted picker/retarget click cancels the matching stock click. The click-consumed frame is skipped during panel refresh.

- `Targeting.DetectPanelTarget` accepts native player rows on right-click and during explicit retarget aiming. An action-row right-click selects only that row’s player; the picker anchors to the row and uses the native `OnMarkHoverEnter` / `image_Hover`, without drawing a second row border. Map target selection uses the stock Character/MapLand ray and independent MapLand ray. Native `Card.GetTargetPlayers()` and the skill selector remain authoritative for target restrictions. Land selection uses native range and building-slot checks.
- A map character opens a candidate list derived from `BattleLogic.PlayerDatas` and `CharacterInst.standLand.Id`. Visible heroes and monsters sharing that tile are listed, with stable player IDs; a temporarily hidden selected character is retained if an original action can still target it. If the hit character has no action but another candidate does, the panel opens with the hit character selected and an empty-action message. Candidate clicks revalidate the session, current native sequence and membership, then recompute cards and skill availability. If a selected target disappears, the remaining candidates stay selectable; no other target is chosen automatically.
- `WorldTargetSelectionPanel` renders a passive `TextureLoader` for each available `RoomPlayer.standingPainting.ProfilePhoto` (the game's portrait address, rather than a fabricated filename). Portrait URLs are assigned only after the row and visible picker are attached to the FairyGUI stage, so the game-specific external loader has a valid display transform even when the addressable texture is already cached. Portraits fit a 54×54 logical-unit box; names are plain text after UBB stripping, blue for heroes and orange-red for monsters. Three options per page leave room for the card grid. Card groups are paged separately (three or six per page depending on viewport height). Missing portrait resources fall back to names. Target-choice widgets are disposed when hidden/rebuilt; ordinary refreshes reuse the current page.
- A skill-only panel can be shown. `NativeContext.CanReleaseSkill()` follows the stock skill action gate (`CardSN`, `PlayerAction.CARD`, input-consumption and modal checks) without applying the card-only attempted/finished-sequence or hand-container touchable checks, while retaining the action-timer expiry guard. World skill availability is re-evaluated from `activeSkillVail` and `SkillUsable()` rather than trusting the native button's cached disabled state. This allows cooldown reductions from card/character effects to become available in the picker as soon as the game publishes a valid `CARD` action. Card submissions still use the original attempted-sequence guard.
- A sent action enters a non-interactive waiting state. No additional request is made until a new `CardSN` arrives, the stock UI permits action, and state settles for 0.20 seconds. A map click outside the picker during this wait hides the picker but preserves the pending server state, including clicks over the native player/action list. Closing the picker, pressing Escape, or clicking outside during the wait has the same behavior. Right-click outside after the wait selects a new target; right-click during explicit retarget aiming cancels the aim. When another card action is ready, a still-visible picker resumes and refreshes against the new `CardSN` and native hand; if it was dismissed, the old session is cleared and the next right-click opens a fresh picker. The wait terminates on a turn/room change, move phase, or a 25-second timeout. No speculative use-count increments or finished-SN edits are made by the picker. The native `cardUseTimes / CardMaxVailUseCount` is read live. An acknowledged card request updates the matching visible card count; the next native hand refresh remains authoritative.
- `WorldTargetSelectionPanel` uses `UICom_BuffInfo.di` (or the stock mark-preview background if the Common component cannot be created), native card renderers and a two-layer rounded outline. The close control prefers a native close button (`BattleRelicInfo`, `Rule`, or `ActivityPopup` package), then falls back to a self-contained button if those optional packages are unavailable; the skill action clones the complete `UIHandCard_Com_Skill` component so the original button skin, text and cooldown display are retained; its enabled state is driven by the live skill rules rather than a possibly stale native-button flag. The fallback does not depend on any original UI package.
- The title bar uses FairyGUI's native draggable/`StartDrag` flow to move the panel itself. Eight opaque `GComponent` edge/corner hit areas capture touch movement with `EventContext.CaptureTouch`; their opaque hit regions keep Unity's camera controller from treating the gesture as a map drag. The root remains at scale 1; only whole card visuals scale. User size is session-local, viewport-clamped, and is not persisted to config.
- World target projection (for map targets) follows the game's own `UIBattleInfoPanel` convention: `WorldToScreenPoint`, invert screen Y, then pass raw screen coordinates to `GRoot.GlobalToLocal`. Do not multiply by Stage/Screen ratios. `FollowTarget` retains the last visible window position when projection is unavailable and preserves the chosen offset after dragging or resizing. `SkillAimLine` attaches the native 1013 effect to a full-screen graph under `GRoot`, above the picker, so the connection remains visible even when the original expression window is hidden.
- Card requests enter the native action wait state. Skill requests call the native `RequestReleaseSkillBySelectTarget`, which clears `CardSN` immediately; the picker closes after a skill is submitted and the skill-aim title is used during retarget aiming instead of the card-wait label.
- The extra `TargetPreview` instance uses the same native aim prompt and `CardImpactPreview` without receiving pointer input; it is hidden on wait/retarget aim/close and disposed on detach.
- Card grouping uses the native card renderers. Group key: ID, temporary status, purification count, effective cost, current description. The representative GUID and widget identity are checked before use. Each click consumes one card. `debug.world_selection` logs input and state only when enabled. `cards.skip_effect_result_animation` skips the result-window display when the viewed player uses an ordinary `CardType.Effect` card or a `CardType.Build` card inheriting the stock `Card_Building.CardCallBack`. `cards.skip_teammate_effect_result_animation` independently skips the same display when a same-team player uses either supported card type; the setting is local to this client. Opponents, reversed-card results and `CardType.Counter` cards keep the native result flow. The movement-state cleanup used by cards 20011 and 20026 is retained.

- `target.map_players.enabled` filters heroes out of map candidates only; action-row selection remains explicit. Where applicable, the candidate list also offers the tile (ID 0, never sent as an actor target). Selected monster presentation uses its native outline, raises its sprite in its existing sorting layer and raises its information component, then restores the owned changes when selection ends. The existing land effect 8000100 matches the stock land-selection visual.
- The direct-use list is collapsed by default. It includes only the source-verified targetless effect-card IDs 20002, 20005, 20006, 20009, 20011, 20014, 20020, 20021, 20023, 20024, 20026, 20032, 21004, 21005 and 21023, subject to native usable-card checks, `VailStatus`, Self/None config and no choice-card interface. A click uses the native targetless request. For skipped successful local card results, only the matching stock confirmation/result window is closed via `OnCloseWin`; unrelated dialogs are untouched.

### Manual regression checks

1. Right-click a monster model, the ground behind a nameplate, a teammate and an empty buildable land while the local player's effect-card action is ready. Check both the selection list and native outline. Include target names with nested UBB formatting, image/link tags and literal bracketed text; the title must show readable text without injected formatting. Check a skill-only target as well.
2. Right-click a lone monster without any applicable action; its stock Buff information must remain accessible. Do not open a picker over a modal dialog, during another player's turn, or after dragging the camera.
3. With multiple uses available, use a duplicate card and check that the count updates after the successful reply, before the next action is ready; verify cards that grant an extra use keep the open picker usable. Repeat after dismissing the picker with its close button, Escape, right-click, a map click, and a click on a native player-info row while the request is pending; once the next action is ready, the picker should reopen on a new right-click.
4. Kill the original monster while another valid target remains. If there are remaining co-located candidates, verify they can be selected explicitly; otherwise confirm retarget mode, then click a card and left-click a legal target. Check invalid/out-of-range targets cannot submit. If no further action is permitted, the list closes.
5. Test cancellation, a delayed response, phase changes, and a pooled/replaced card widget. No duplicate request is allowed. Check all five languages.
6. Resize the picker from each edge and corner. Release outside the window and verify no card is used, UI labels keep their size and thumbnails remain within the panel. Test many cards and changed resolution.
7. Hover damage/heal/building cards and compare their tooltip against click-to-aim. Verify the tooltip cannot intercept a click and disappears on release/cancel/wait. Test the native background and optional glow.
8. Left-click the teammate name or head: native player info/camera behavior must remain unchanged. Right-click the same row: the picker must open for that player alone, highlight the whole row, and clear the highlight on close/turn change. While aiming a valid card/skill, the same row must remain selectable. Check camera pan/zoom and off-screen/re-entry behavior. Verify the connection line follows the target even if the expression window is hidden.
9. Toggle `cards.skip_effect_result_animation` and `cards.skip_teammate_effect_result_animation` independently. Verify local-player and same-team effect/building-card results follow their respective settings, while opponents, counter cards and reversed-card results retain the native presentation. Repeat on a second client to confirm each client controls only its own display.
10. Drag the title bar and all eight resize handles. Confirm the map does not move during either operation, both native and fallback close buttons respond, and the skill component keeps the game's original appearance and cooldown display while its enabled state follows the live skill rules. Use a skill and verify the picker closes instead of showing the card-wait label.

11. Place heroes and multiple monsters on one tile, including two monsters with the same name. Right-click each actual map actor and beneath overlapping nameplates, check all co-located candidates, name colors, portrait scale, page arrows and selected border. Switch to an actor with no available action, then back; the card list and skill button must update without sending a request. Verify a different tile does not appear, unavailable/destroyed candidates cannot submit, and missing portrait assets do not prevent selection. Check both a cold portrait load and an already-cached portrait load.
12. Reduce a skill cooldown with a card and with a character effect until the skill becomes usable. Verify the picker reopens on right-click, the skill button is enabled, and the native skill request is sent only once. Also test while the previous picker remains open and after it has been dismissed.
13. Right-drag the camera, right-click over the panel or hand, and left-click the action list with the picker visible. Verify drag does not open the picker, no duplicate input is dispatched, and the left-click info window still opens. Check small UI resolutions and all five languages.

14. Disable map player targets and check a mixed tile, a player-only tile, and the explicit action-row selection, including yourself. Expand direct-use cards and test permitted targetless effects, duplicate counts, errors and cooldown reduction. Place consecutive buildings with result skipping enabled; check that only the corresponding confirmation closes. Check monster sprite/information ordering restores on target switch, close and turn change.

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
