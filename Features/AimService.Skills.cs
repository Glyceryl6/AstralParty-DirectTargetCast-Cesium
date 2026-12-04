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
        // This is the game's original skill button. No additional button is created.
        private UIHandCard_Button_Skill? _skillButton;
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
        private int _lastShortcutFrame = -1;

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

        private void TickSkills() {
            TryUnlockNativeClick();
            if (!EnsureSkillHooks()) { ClearSkillAim(); return; }
            if (!GetSkill(out var skill, out var rule)) { ClearSkillAim(); return; }

            bool ready = SkillReady(skill!);
            if (_aimSkill != null && (!ready || !ReferenceEquals(skill, _aimSkill) || _native.Sn != _skillSn ||
                InputService.IsKeyDown(KeyCode.Escape) || InputService.IsMouseButtonPressed(1))) ClearSkillAim();

            bool held = InputService.IsMouseButtonHeld(0);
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
                if (held && !_lastHeld) _mouseStarted = true;
                // Fallback if the UI event is lost while the pointer is released outside the stage.
                if (_mouseStarted && !held && _lastHeld && HasFocus()) FinishSkillAim();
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
            if (e.inputEvent == null || e.inputEvent.button != 0 || _aimSkill != null) return;
            TryBeginFromButton(true);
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
            if (!SkillReady(skill, true) || _native.SkillTargets(skill) == null) return;
            _aimSkill = skill;
            _skillSn = _native.Sn;
            _mouseStarted = mouseStarted;
            _lastHeld = InputService.IsMouseButtonHeld(0);
            UpdateLine();
        }

        private void OnSkillTouchEnd(EventContext e) {
            if (_aimSkill == null || e.inputEvent == null || e.inputEvent.button != 0) return;
            try {
                // Consume the click after TouchEnd, while still allowing the original button
                // to finish its visual up-state transition.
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
            _line.Hide();
        }

        private void RemoveSkillHooks() {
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
        }
    }
}
