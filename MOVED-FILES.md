# Legacy source move map

The v1.6.0 source preserves the previous quick-panel and extra-hotkey implementation under `Disabled/`. These files are intentionally excluded from compilation.

## Archived source

- `Disabled/LegacyQuickPanel/CardSelectionPanel.cs`
- `Disabled/LegacyQuickPanel/LocalTooltip.cs`
- `Disabled/LegacyQuickPanel/AimService.Cards.Legacy.cs`
- `Disabled/LegacyQuickPanel/AimService.Legacy.cs`
- `Disabled/LegacyHotkeys/HotkeyChord.cs`
- `Disabled/LegacyHotkeys/NativeHotkeyGroup.cs`
- `Disabled/LegacyHotkeys/AimService.Skills.Legacy.cs`
- `Disabled/LegacyHotkeys/DirectTargetCastMod.Legacy.cs`

## Old paths removed by the Git patches

- `Features/CardSelectionPanel.cs`
- `Features/LocalTooltip.cs`
- `Framework/Settings/NativeHotkeyGroup.cs`
- `Input/HotkeyChord.cs`

When upgrading by ZIP overlay, remove these four old paths after copying the new `Disabled/` folder. The updated `AimService`, `AimService.Cards`, `AimService.Skills`, and `DirectTargetCastMod` files remain at their normal project paths.

The project excludes `Disabled/**/*.cs` as well as the four old paths, so leftover old copies will not be compiled. Remove them to keep the project tree clean. Git patch installation performs the moves automatically.
