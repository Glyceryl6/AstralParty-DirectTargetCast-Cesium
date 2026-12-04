using System;
using System.Collections.Generic;
using CesiumLoader.SDK.Inputs;
using Core;
using Core.Mark;
using FairyGUI;
using GameLogic;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed partial class AimService {
        // The original skill button remains untouched. A separate, passive target badge
        // sits immediately to its left and is independent of the cooldown overlay.
        private UIHandCard_Button_Skill? _skillButton;
        private UIHandCardPanel? _skillBadgeView;
        private GComponent? _skillTargetBadge;
        private GImage? _skillTargetIcon;

        private readonly SkillAimLine _line = new();
        private Skill? _aimSkill;
        private long _skillSn;
        private bool _mouseStarted;
        private bool _stageBound;
        private bool _keyBound;
        private bool _nativeClickLocked;
        private bool _unlockNativeClickPending;
        private int _unlockNativeClickFrame;
        private bool _lastHeld;
        private bool _buttonPressPending;
        private bool _buttonPressMoved;
        private bool _buttonPressCancels;
        private Vector2 _buttonPressOrigin;
        private int _lastShortcutFrame = -1;
        private const float ButtonDragThreshold = 12f;

        private bool GetSkill(out Skill? skill, out TargetRule? rule) {
            skill = _native.Self?.CharacterInst?.skill;
            rule = null;
            return skill != null && skill.skillConfig != null &&
                _rules.Skills.TryGetValue(skill.skillId, out rule) && rule.IsSingle(skill.skillConfig.Params) &&
                skill.GetType().Name == "Skill_" + skill.skillId;
        }

        private bool SkillReady(Skill skill, bool recheck = false) {
            var button = _native.View!.com_Skill.btn_Skill;
            return _native.CanAct(_attempted) && _dragCard == null && GObject.draggingObject == null &&
                button.visible && button.onStage && button.touchable && !button.grayed &&
                _native.Self!.CharacterInst.activeSkillVail &&
                (!recheck || skill.SkillUsable(_native.Self.player.Id));
        }

        private void RefreshSkillButtonVisual() {
            if (!_skillsEnabled || _skillFault ||
                !_native.TryGetSkillVisualContext(out var view, out var skill, out var room) ||
                view == null || skill == null || skill.skillConfig == null) {
                RestoreSkillButtonVisual();
                return;
            }
            var button = view.com_Skill.btn_Skill;
            if (button == null || button.isDisposed || !button.onStage ||
                !_rules.Skills.TryGetValue(skill.skillId, out var rule) || !rule.IsSingle(skill.skillConfig.Params) ||
                skill.GetType().Name != "Skill_" + skill.skillId) {
                RestoreSkillButtonVisual();
                return;
            }

            var menu = (UIManager.inst.expression?.contentPane as UIExpressionWindow)?.com_ChatMenu;
            var texture = room!.IsPVP() ? menu?.image_Attack?.texture :
                rule.Kind == TargetKind.Player ? menu?.image_HP?.texture : menu?.image_Attack?.texture;
            if (texture == null) return; // Expression package may not be loaded yet; retry next frame.

            if (!ReferenceEquals(_skillBadgeView, view) || _skillTargetBadge == null || _skillTargetBadge.isDisposed)
                CreateSkillTargetBadge(view);
            if (_skillTargetBadge == null || _skillTargetIcon == null) return;
            _skillTargetIcon.texture = texture;
            _skillTargetIcon.color = new Color(.28f, .24f, .18f, 1f);
            _skillTargetIcon.alpha = 1f;
            _skillTargetIcon.grayed = false;
            _skillTargetIcon.SetSize(31f, 31f);
            _skillTargetBadge.visible = true;

            // Place the badge outside the original button so the game's cooldown mask,
            // grayscale and click state can never cover or disable it.
            Vector2 buttonLeft = view.GlobalToLocal(button.LocalToGlobal(new Vector2(0f, button.height * .5f)));
            const float badgeSize = 58f;
            float x = buttonLeft.x - badgeSize - 8f;
            if (x < 2f) x = buttonLeft.x + button.width + 8f;
            _skillTargetBadge.SetXY(x, buttonLeft.y - badgeSize * .5f);
            _skillTargetBadge.SetSize(badgeSize, badgeSize);
            _skillTargetBadge.sortingOrder = 32000;
        }

        private void CreateSkillTargetBadge(UIHandCardPanel view) {
            RestoreSkillButtonVisual();
            var badge = new GComponent {
                name = "DirectTargetCast.SkillTargetBadge",
                touchable = false,
                opaque = false
            };
            badge.SetSize(58f, 58f);
            badge.sortingOrder = 32000;

            var shadow = new GGraph { touchable = false };
            shadow.SetSize(58f, 58f);
            shadow.DrawEllipse(58f, 58f, new Color(0f, 0f, 0f, .42f));
            shadow.SetXY(0f, 2f);
            badge.AddChild(shadow);

            var outer = new GGraph { touchable = false };
            outer.SetSize(56f, 56f);
            outer.DrawEllipse(56f, 56f, new Color(.69f, .52f, .27f, 1f));
            outer.SetXY(1f, 0f);
            badge.AddChild(outer);

            var inner = new GGraph { touchable = false };
            inner.SetSize(49f, 49f);
            inner.DrawEllipse(49f, 49f, new Color(.91f, .84f, .68f, 1f));
            inner.SetXY(4.5f, 3.5f);
            badge.AddChild(inner);

            var icon = new GImage { name = "DirectTargetCast.SkillTargetIcon", touchable = false };
            icon.SetSize(31f, 31f);
            icon.SetXY(13.5f, 12.5f);
            icon.color = new Color(.28f, .24f, .18f, 1f);
            icon.alpha = 1f;
            icon.grayed = false;
            badge.AddChild(icon);
            view.AddChild(badge);
            _skillBadgeView = view;
            _skillTargetBadge = badge;
            _skillTargetIcon = icon;
        }

        private void RestoreSkillButtonVisual() {
            var badge = _skillTargetBadge;
            _skillTargetBadge = null;
            _skillTargetIcon = null;
            _skillBadgeView = null;
            if (badge != null && !badge.isDisposed) {
                try { badge.RemoveFromParent(); badge.Dispose(); } catch (Exception) { }
            }
        }

        private void TickSkills() {
            TryUnlockNativeClick();
            if (!EnsureSkillHooks()) { ClearSkillAim(); return; }
            if (!GetSkill(out var skill, out var rule)) { ClearSkillAim(); return; }

            bool ready = SkillReady(skill!);
            if (_aimSkill != null && (!ready || !ReferenceEquals(skill, _aimSkill) || _native.Sn != _skillSn ||
                InputService.IsKeyDown(KeyCode.Escape) || InputService.IsMouseButtonPressed(1))) ClearSkillAim();

            bool held = InputService.IsMouseButtonHeld(0);
            if (_buttonPressPending && held && !_buttonPressCancels) {
                Vector2 delta = Stage.inst.touchPosition - _buttonPressOrigin;
                if (delta.sqrMagnitude >= ButtonDragThreshold * ButtonDragThreshold) _buttonPressMoved = true;
            }

            if (ready && _shortcut.Valid && !_shortcut.ConflictsWithGame && !(GRoot.inst.focus is GTextInput) &&
                UIManager.inst.setting?.isShowing != true && HasFocus() && _shortcut.Pressed() &&
                _lastShortcutFrame != Time.frameCount) {
                _lastShortcutFrame = Time.frameCount;
                if (_aimSkill == null) BeginSkillAim(skill!, false);
                else ClearSkillAim();
            }

            if (_aimSkill != null) {
                var allowed = _native.SkillTargets(_aimSkill);
                if (allowed == null) { ClearSkillAim(); return; }
                long target = _targeting.DetectSkill(_native, rule!.Kind, allowed, true);
                _preview.Update(_native, target, _aimSkill.skillConfig.NameID, UIStringType.Skill, _aimSkill.skillId);
                UpdateLine();
                // Fallback for a lost TouchEnd event. A plain button click leaves aim mode active;
                // only a real pointer drag is completed on button release.
                if (_buttonPressPending && _buttonPressMoved && _mouseStarted && !held && _lastHeld && HasFocus()) {
                    _buttonPressPending = false;
                    FinishSkillAim();
                }
            }
            _lastHeld = held;
        }

        private bool EnsureSkillHooks() {
            var button = _native.View!.com_Skill.btn_Skill;
            if (!button.visible || !button.onStage || button.isDisposed) {
                RemoveSkillHooks();
                return false;
            }
            if (ReferenceEquals(_skillButton, button)) return true;

            RemoveSkillHooks();
            _skillButton = button;
            button.onTouchBegin.AddCapture(OnNativeSkillButtonDown);
            Stage.inst.onTouchEnd.AddCapture(OnSkillTouchEnd);
            Stage.inst.onKeyDown.AddCapture(OnNativeSkillShortcutKeyDown);
            _stageBound = true;
            _keyBound = true;
            return true;
        }

        private void OnNativeSkillButtonDown(EventContext e) {
            if (e.inputEvent == null || e.inputEvent.button != 0) return;
            try {
                if (_aimSkill != null) {
                    // Clicking the native button a second time cancels the active aim.
                    ClearSkillAim();
                    _buttonPressPending = true;
                    _buttonPressCancels = true;
                    _buttonPressMoved = false;
                    _buttonPressOrigin = Stage.inst.touchPosition;
                    e.CaptureTouch();
                    LockNativeClickForCurrentKey();
                    return;
                }
                if (!TryBeginFromButton(true)) return;
                _buttonPressPending = true;
                _buttonPressCancels = false;
                _buttonPressMoved = false;
                _buttonPressOrigin = Stage.inst.touchPosition;
                e.CaptureTouch();
                LockNativeClickForCurrentKey();
            } catch (Exception ex) { FailSkill(ex); }
        }

        private void OnNativeSkillShortcutKeyDown(EventContext e) {
            if (e.inputEvent == null || e.inputEvent.keyCode == KeyCode.None ||
                e.inputEvent.keyCode != GameSettings.GetShortcutKey(KeyboardType.Skill) ||
                GRoot.inst.focus is GTextInput || UIManager.inst.setting?.isShowing == true) return;

            // HandCardPanel handles this same key later and calls btn_Skill.onClick.Call().
            // Retain the original click bridge before that listener runs so it cannot
            // release the skill through the old target-selection window.
            bool intercepted;
            if (_aimSkill != null) { ClearSkillAim(); intercepted = true; }
            else intercepted = TryBeginFromButton(false);
            if (intercepted) LockNativeClickForCurrentKey();
        }

        private void LockNativeClickForCurrentKey() {
            if (_skillButton == null || _skillButton.isDisposed) return;
            if (!_nativeClickLocked) {
                _skillButton.onClick.Retain();
                _nativeClickLocked = true;
            }
            _unlockNativeClickPending = true;
            _unlockNativeClickFrame = Time.frameCount + 1;
        }

        private void TryUnlockNativeClick() {
            if (!_nativeClickLocked || !_unlockNativeClickPending || Time.frameCount < _unlockNativeClickFrame ||
                InputService.IsMouseButtonHeld(0)) return;
            if (_skillButton != null && !_skillButton.isDisposed) _skillButton.onClick.Release();
            _nativeClickLocked = false;
            _unlockNativeClickPending = false;
        }

        private bool TryBeginFromButton(bool pressed) {
            if (!_skillsEnabled || _skillFault || _disposed) return false;
            try {
                if (!_native.Refresh() || !ReferenceEquals(_native.View!.com_Skill.btn_Skill, _skillButton) ||
                    !GetSkill(out var skill, out _) || !SkillReady(skill!, true)) return false;
                BeginSkillAim(skill!, pressed);
                return _aimSkill != null;
            } catch (Exception ex) {
                FailSkill(ex);
                return false;
            }
        }

        private void BeginSkillAim(Skill skill, bool mouseStarted) {
            ClearSkillAim();
            CancelCardAim();
            ClearQuickCardSelection();
            if (!SkillReady(skill, true) || _native.SkillTargets(skill) == null) return;
            _aimSkill = skill;
            _skillSn = _native.Sn;
            _mouseStarted = mouseStarted;
            _lastHeld = InputService.IsMouseButtonHeld(0);
            UpdateLine();
        }

        private void OnSkillTouchEnd(EventContext e) {
            if (e.inputEvent == null || e.inputEvent.button != 0) return;
            try {
                if (_buttonPressPending) {
                    Vector2 releasedDelta = Stage.inst.touchPosition - _buttonPressOrigin;
                    bool moved = _buttonPressMoved || releasedDelta.sqrMagnitude >= ButtonDragThreshold * ButtonDragThreshold;
                    bool cancel = _buttonPressCancels;
                    _buttonPressPending = false;
                    _buttonPressMoved = false;
                    _buttonPressCancels = false;
                    _mouseStarted = false;
                    Stage.inst.CancelClick(e.inputEvent.touchId);
                    if (!cancel && moved) FinishSkillAim();
                    // A click without movement deliberately leaves the aim active so the
                    // next click can select a player or monster.
                    return;
                }
                if (_aimSkill == null) return;
                // Consume the target click so a player-row or other UI click cannot leak through.
                Stage.inst.CancelClick(e.inputEvent.touchId);
                FinishSkillAim();
            } catch (Exception ex) { FailSkill(ex); }
        }

        private static bool HasFocus() {
            // Query via reflection: this getter may be stripped in some HybridCLR builds.
            try { return typeof(Application).GetProperty("isFocused")?.GetValue(null, null) is bool b && b; }
            catch (Exception) { return false; }
        }

        private void FinishSkillAim() {
            var aim = _aimSkill;
            if (aim == null) return;
            bool locked = false, sendStarted = false;
            long sn = _skillSn;
            try {
                if (!_skillsEnabled || _skillFault || !_native.Refresh() || _native.Sn != _skillSn ||
                    !ReferenceEquals(_native.View!.com_Skill.btn_Skill, _skillButton) ||
                    !GetSkill(out var current, out var rule) || !ReferenceEquals(aim, current) || !SkillReady(aim, true)) return;
                var allowed = _native.SkillTargets(aim);
                if (allowed == null) return;
                long target = _targeting.DetectSkill(_native, rule!.Kind, allowed, false);
                // No legal target means cancel. Do not fall back to the original selection window.
                if (target == 0) return;

                _attempted = _skillSn;
                MarkInputConsume.Consume();
                locked = true;
                _native.Forbid();
                // ForbidOperate now owns the native click lock until the game restores it.
                _nativeClickLocked = false;
                _unlockNativeClickPending = false;
                var native = _native.View!.com_Skill.btn_Skill;
                native.touchable = false;
                native.grayed = true;
                sendStarted = true;
                aim.RequestReleaseSkillBySelectTarget(sn, new List<long> { target });
                if (rule.Kind == TargetKind.Player) _native.Logic!.action.playerAction = PlayerActionEnum.NONE;
            } catch (Exception ex) {
                if (locked && !sendStarted) {
                    try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                }
                FailSkill(ex);
            } finally { ClearSkillAim(); }
        }

        private void UpdateLine() {
            if (_aimSkill != null && _skillButton != null && !_skillButton.isDisposed)
                _line.Update(_skillButton);
        }

        private void ClearSkillAim() {
            if (_aimSkill != null) { _targeting.Clear(); _preview.Hide(); }
            _aimSkill = null;
            _skillSn = 0;
            _mouseStarted = false;
            _buttonPressPending = false;
            _buttonPressMoved = false;
            _buttonPressCancels = false;
            _line.Hide();
        }

        private void RemoveSkillHooks(bool restoreVisual = true) {
            ClearSkillAim();
            if (_stageBound) { Stage.inst.onTouchEnd.RemoveCapture(OnSkillTouchEnd); _stageBound = false; }
            if (_keyBound) { Stage.inst.onKeyDown.RemoveCapture(OnNativeSkillShortcutKeyDown); _keyBound = false; }
            if (_skillButton != null && !_skillButton.isDisposed) {
                _skillButton.onTouchBegin.RemoveCapture(OnNativeSkillButtonDown);
                if (_nativeClickLocked) _skillButton.onClick.Release();
            }
            _skillButton = null;
            _nativeClickLocked = false;
            _unlockNativeClickPending = false;
            _line.Dispose();
            if (restoreVisual) RestoreSkillButtonVisual();
        }
    }
}
