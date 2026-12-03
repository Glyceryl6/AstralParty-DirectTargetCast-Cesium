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
        private GButton? _skillButton;
        private GImage? _icon;
        private GGraph? _line;
        private TargetKind? _iconKind;
        private Skill? _aimSkill;
        private long _skillSn;
        private bool _mouseStarted, _buttonPress;
        private bool _stageBound;
        private bool _lastHeld;
        private int _lastShortcutFrame = -1;
        private bool _fallbackButton;

        private bool GetSkill(out Skill? skill, out TargetRule? rule) {
            skill = _native.Self?.CharacterInst?.skill; rule = null;
            return skill != null && skill.skillConfig != null &&
                _rules.Skills.TryGetValue(skill.skillId, out rule) && rule.IsSingle(skill.skillConfig.Params) &&
                skill.GetType().Name == "Skill_" + skill.skillId;
        }
        private bool SkillReady(Skill skill, bool recheck = false) {
            var native = _native.View!.com_Skill.btn_Skill;
            return _native.CanAct(_attempted) && _dragCard == null && GObject.draggingObject == null &&
                native.visible && native.touchable && !native.grayed &&
                _native.Self!.CharacterInst.activeSkillVail && (!recheck || skill.SkillUsable(_native.Self.player.Id));
        }
        private void TickSkills() {
            if (!GetSkill(out var skill, out var rule)) { RemoveSkillButton(); return; }
            if (!EnsureSkillButton(rule!.Kind)) { ClearSkillAim(); return; }
            bool ready = SkillReady(skill!);
            _skillButton!.touchable = ready; _skillButton.grayed = !ready;
            if (_aimSkill != null && (!ready || !ReferenceEquals(skill, _aimSkill) || _native.Sn != _skillSn ||
                InputService.IsKeyDown(KeyCode.Escape) || InputService.IsMouseButtonPressed(1))) ClearSkillAim();
            bool held = InputService.IsMouseButtonHeld(0);
            if (ready && _shortcut.Valid && !_shortcut.ConflictsWithGame && !(GRoot.inst.focus is GTextInput) &&
                UIManager.inst.setting?.isShowing != true && HasFocus() && _shortcut.Pressed() && _lastShortcutFrame != Time.frameCount) {
                _lastShortcutFrame = Time.frameCount;
                if (_aimSkill == null && !held) BeginSkillAim(skill!, false);
                else ClearSkillAim();
            }
            if (_aimSkill != null) {
                var allowed = _native.SkillTargets(_aimSkill);
                if (allowed == null) { ClearSkillAim(); return; }
                long target = _targeting.Detect(_native, rule.Kind, allowed, null, true);
                _preview.Update(_native, target, _aimSkill.skillConfig.NameID, UIStringType.Skill, _aimSkill.skillId);
                UpdateLine();
                if (held && !_lastHeld) _mouseStarted = true;
                // Fallback for a mouse release on the world where FairyGUI has no target.
                if (_mouseStarted && !held && _lastHeld) { if (HasFocus()) ReleaseSkillPointer(); else ClearSkillAim(); }
            }
            _lastHeld = held;
        }
        private bool EnsureSkillButton(TargetKind kind) {
            var view = _native.View!;
            var origin = view.com_Skill.btn_Skill;
            if (!origin.visible || !origin.onStage || !view.btn_Move.visible) { RemoveSkillButton(); return false; }
            var menu = (UIManager.inst.expression.contentPane as UIExpressionWindow)?.com_ChatMenu;
            if (menu == null || menu.isDisposed) { RemoveSkillButton(); return false; }
            var texture = (kind == TargetKind.Player ? menu.image_HP : menu.image_Attack)?.texture;
            if (texture == null) { RemoveSkillButton(); return false; }
            if (_skillButton == null || _skillButton.isDisposed) {
                var raw = string.IsNullOrEmpty(view.btn_Move.resourceURL) ? null : UIPackage.CreateObjectFromURL(view.btn_Move.resourceURL);
                _skillButton = raw as GButton;
                if (_skillButton == null) { raw?.Dispose(); _skillButton = new GButton { opaque = true }; _fallbackButton = true; }
                else _fallbackButton = false;
                _skillButton.name = "DirectTargetCastSkillAim";
                _skillButton.title = ""; _skillButton.icon = "";
                if (_fallbackButton) {
                    var bg = new GGraph { name = "DirectTargetCastCircle", touchable = false };
                    _skillButton.AddChild(bg);
                }
                _icon = new GImage { touchable = false, color = new Color(.13f, .15f, .18f, 1f) };
                _skillButton.AddChild(_icon);
                view.AddChild(_skillButton);
                _skillButton.onTouchBegin.AddCapture(OnSkillButtonDown);
                // Capture the release before native click actions, then cancel that click.
                Stage.inst.onTouchEnd.AddCapture(OnSkillTouchEnd);
                _stageBound = true;
                _iconKind = null;
            }
            if (_iconKind != kind || _icon!.texture != texture) { _icon!.texture = texture; _iconKind = kind; }
            float size = Mathf.Min(Mathf.Min(view.btn_Move.width, view.btn_Move.height), origin.height);
            if (size < 16f) { _skillButton.visible = false; return false; }
            var skillLeft = view.GlobalToLocal(origin.LocalToGlobal(Vector2.zero));
            var skillBottom = view.GlobalToLocal(origin.LocalToGlobal(new Vector2(0, origin.height)));
            var buttonPos = new Vector2(skillLeft.x - size - 8f, (skillLeft.y + skillBottom.y - size) * .5f);
            // Do not cover the movement button. If there is no room, leave the stock layout intact.
            var moveRect = view.GlobalToLocal(view.btn_Move.LocalToGlobal(new Rect(0, 0, view.btn_Move.width, view.btn_Move.height)));
            var newRect = new Rect(buttonPos.x, buttonPos.y, size, size);
            if (newRect.Overlaps(moveRect)) {
                // If Move already occupies that slot, put aim immediately to its left instead.
                buttonPos.x = Mathf.Min(buttonPos.x, moveRect.xMin - size - 8f);
                newRect.x = buttonPos.x;
            }
            if (buttonPos.x < 0 || newRect.Overlaps(moveRect)) { _skillButton.visible = false; return false; }
            _skillButton.SetSize(size, size);
            _skillButton.SetXY(buttonPos.x, buttonPos.y, true);
            if (_fallbackButton && _skillButton.GetChild("DirectTargetCastCircle") is GGraph bgGraph)
                bgGraph.DrawEllipse(size, size, new Color(.86f, .84f, .78f, 1f));
            _icon!.SetSize(size * .58f, size * .58f); _icon.SetXY(size * .21f, size * .21f);
            _skillButton.visible = true;
            return true;
        }
        private void OnSkillButtonDown(EventContext e) {
            if (!_skillsEnabled || _skillFault || _disposed || e.inputEvent == null || e.inputEvent.button != 0) return;
            try {
                if (!_native.Refresh() || !GetSkill(out var skill, out _) || !SkillReady(skill!, true)) return;
                BeginSkillAim(skill!, true);
                e.CaptureTouch();
                e.StopPropagation();
            } catch (Exception ex) { FailSkill(ex); }
        }
        private void BeginSkillAim(Skill skill, bool mouseStarted) {
            ClearSkillAim(); CancelCardAim();
            if (!SkillReady(skill, true) || _native.SkillTargets(skill) == null) return;
            _aimSkill = skill; _skillSn = _native.Sn; _mouseStarted = mouseStarted; _buttonPress = mouseStarted;
            _lastHeld = InputService.IsMouseButtonHeld(0);
            UpdateLine();
        }
        private void OnSkillTouchEnd(EventContext e) {
            if (_aimSkill == null || e.inputEvent == null || e.inputEvent.button != 0) return;
            try {
                // An explicit pointer release while aiming is a single selection attempt.
                if (!_mouseStarted && !_lastHeld && !InputService.IsMouseButtonHeld(0)) {
                    // A fast click between updates is still an explicit release (not a skill-key release).
                    _mouseStarted = true;
                }
                Stage.inst.CancelClick(e.inputEvent.touchId);
                e.StopPropagation();
                ReleaseSkillPointer();
            } catch (Exception ex) { FailSkill(ex); }
        }
        private void ReleaseSkillPointer() {
            // A short click on the new button also enters persistent aim mode.
            if (_buttonPress && Targeting.Contains(_skillButton, Stage.inst.touchPosition)) {
                _buttonPress = false; _mouseStarted = false; _lastHeld = false; return;
            }
            FinishSkillAim();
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
                    !GetSkill(out var current, out var rule) || !ReferenceEquals(aim, current) || !SkillReady(aim, true)) return;
                var allowed = _native.SkillTargets(aim);
                if (allowed == null) return;
                long target = _targeting.Detect(_native, rule!.Kind, allowed, null, false);
                if (target == 0) return;
                _attempted = _skillSn;
                MarkInputConsume.Consume();
                locked = true;
                _native.Forbid();
                var native = _native.View!.com_Skill.btn_Skill;
                native.touchable = false; native.grayed = true;
                if (_skillButton != null) { _skillButton.touchable = false; _skillButton.grayed = true; }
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
            if (_aimSkill == null || _skillButton == null || _skillButton.isDisposed) return;
            var root = GRoot.inst;
            if (_line == null || _line.isDisposed) {
                _line = new GGraph { name = "DirectTargetCastAimLine", touchable = false, sortingOrder = 3000 };
                root.AddChild(_line);
            }
            var a = root.GlobalToLocal(_skillButton.LocalToGlobal(new Vector2(_skillButton.width * .5f, _skillButton.height * .5f)));
            var b = root.GlobalToLocal(Stage.inst.touchPosition);
            var delta = b - a;
            _line.DrawRect(Mathf.Max(1f, delta.magnitude), 4f, 0, Color.clear, new Color(1f, .82f, .48f, .92f));
            _line.SetPivot(0f, .5f, true); _line.SetXY(a.x, a.y);
            _line.rotation = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            _line.visible = true;
        }
        private void ClearSkillAim() {
            if (_aimSkill != null) { _targeting.Clear(); _preview.Hide(); }
            _aimSkill = null; _skillSn = 0; _mouseStarted = false; _buttonPress = false;
            if (_line != null && !_line.isDisposed) _line.visible = false;
        }
        private void RemoveSkillButton() {
            ClearSkillAim();
            if (_stageBound) { Stage.inst.onTouchEnd.RemoveCapture(OnSkillTouchEnd); _stageBound = false; }
            if (_skillButton != null && !_skillButton.isDisposed) {
                _skillButton.onTouchBegin.RemoveCapture(OnSkillButtonDown);
                _skillButton.Dispose();
            }
            _skillButton = null; _icon = null; _iconKind = null;
            if (_line != null && !_line.isDisposed) _line.Dispose();
            _line = null;
        }
    }
}
