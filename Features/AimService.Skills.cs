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
        private GImage? _icon, _iconShadow;
        private GComponent? _buttonFace;
        private GGraph? _buttonFill;
        private readonly SkillAimLine _line = new();
        private float _buttonSize, _faceScale = 1f;
        private TargetKind? _iconKind;
        private Skill? _aimSkill;
        private long _skillSn;
        private bool _mouseStarted, _buttonPress;
        private bool _stageBound;
        private bool _lastHeld;
        private int _lastShortcutFrame = -1;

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
            AnimateSkillButton(ready);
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
                long target = _targeting.DetectSkill(_native, rule.Kind, allowed, true);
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
                // The Move resource contains its own painted label. Do not clone it or resize
                // its internal texture. Give the aim button a separate, label-free circular face.
                _skillButton = new GButton { name = "DirectTargetCastSkillAim", opaque = true };
                _buttonFace = new GComponent { touchable = false, opaque = false };
                _buttonFace.SetPivot(.5f, .5f, true);
                _skillButton.AddChild(_buttonFace);
                _buttonFace.AddChild(new GGraph { name = "Rim", touchable = false });
                _buttonFace.AddChild(new GGraph { name = "Ring", touchable = false });
                _buttonFill = new GGraph { touchable = false };
                _buttonFace.AddChild(_buttonFill);
                _iconShadow = new GImage { touchable = false, color = new Color(.11f, .09f, .08f, 1f) };
                _icon = new GImage { touchable = false, color = new Color(.30f, .26f, .21f, 1f) };
                _buttonFace.AddChild(_iconShadow);
                _buttonFace.AddChild(_icon);
                view.AddChild(_skillButton);
                _skillButton.onTouchBegin.AddCapture(OnSkillButtonDown);
                Stage.inst.onTouchEnd.AddCapture(OnSkillTouchEnd);
                _stageBound = true;
                _iconKind = null; _buttonSize = 0f; _faceScale = 1f;
            }
            bool newIcon = _iconKind != kind || _icon!.texture != texture;
            if (newIcon) { _icon!.texture = texture; _iconShadow!.texture = texture; _iconKind = kind; }
            var moveRect = view.GlobalToLocal(view.btn_Move.LocalToGlobal(new Rect(0, 0, view.btn_Move.width, view.btn_Move.height)));
            var skillRect = view.GlobalToLocal(origin.LocalToGlobal(new Rect(0, 0, origin.width, origin.height)));
            float size = Mathf.Min(Mathf.Min(moveRect.width, moveRect.height) * .72f, skillRect.height * .90f);
            if (size < 16f) { _skillButton.visible = false; return false; }
            var buttonPos = new Vector2(skillRect.xMin - size - 8f, skillRect.center.y - size * .5f);
            var newRect = new Rect(buttonPos.x, buttonPos.y, size, size);
            if (newRect.Overlaps(moveRect)) {
                buttonPos.x = Mathf.Min(buttonPos.x, moveRect.xMin - size - 8f);
                newRect.x = buttonPos.x;
            }
            if (buttonPos.x < 0 || newRect.Overlaps(moveRect)) { _skillButton.visible = false; return false; }
            _skillButton.SetXY(buttonPos.x, buttonPos.y, true);
            if (newIcon || !Mathf.Approximately(_buttonSize, size)) {
                _buttonSize = size;
                _skillButton.SetSize(size, size);
                _buttonFace!.SetSize(size, size);
                _buttonFace.SetXY(size * .5f, size * .5f);
                ((GGraph)_buttonFace.GetChild("Rim")).DrawEllipse(size, size, new Color(.35f, .28f, .20f, 1f));
                var ring = (GGraph)_buttonFace.GetChild("Ring");
                ring.DrawEllipse(size * .94f, size * .94f, new Color(.78f, .65f, .44f, 1f));
                ring.SetXY(size * .03f, size * .03f);
                _buttonFill!.DrawEllipse(size * .84f, size * .84f, new Color(.94f, .87f, .72f, 1f));
                _buttonFill.SetXY(size * .08f, size * .08f);
                // Preserve the original HUD icon's aspect ratio; a second dark layer improves contrast.
                float w = size * .54f, h = w;
                if (texture.width > texture.height) h *= (float)texture.height / texture.width;
                else if (texture.height > 0) w *= (float)texture.width / texture.height;
                _icon!.SetSize(w, h); _icon.SetXY((size - w) * .5f, (size - h) * .5f);
                _iconShadow!.SetSize(w + 2f, h + 2f); _iconShadow.SetXY((size - w) * .5f - 1f, (size - h) * .5f - 1f);
            }
            _skillButton.visible = true;
            return true;
        }
        private void AnimateSkillButton(bool ready) {
            if (_buttonFace == null || _buttonFill == null || _skillButton == null) return;
            bool hover = ready && Targeting.Contains(_skillButton, Stage.inst.touchPosition);
            bool pressed = ready && _buttonPress && InputService.IsMouseButtonHeld(0);
            float targetScale = pressed ? .90f : hover ? 1.06f : 1f;
            float t = Mathf.Clamp01(Time.unscaledDeltaTime * 18f);
            _faceScale = Mathf.Lerp(_faceScale, targetScale, t);
            _buttonFace.SetScale(_faceScale, _faceScale);
            var face = pressed || _aimSkill != null ? new Color(.82f, .70f, .47f, 1f) :
                hover ? new Color(1f, .95f, .81f, 1f) : new Color(.94f, .87f, .72f, 1f);
            _buttonFill.color = Color.Lerp(_buttonFill.color, face, t);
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
                long target = _targeting.DetectSkill(_native, rule!.Kind, allowed, false);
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
            if (_aimSkill != null && _skillButton != null && !_skillButton.isDisposed) _line.Update(_skillButton);
        }
        private void ClearSkillAim() {
            if (_aimSkill != null) { _targeting.Clear(); _preview.Hide(); }
            _aimSkill = null; _skillSn = 0; _mouseStarted = false; _buttonPress = false;
            _line.Hide();
        }
        private void RemoveSkillButton() {
            ClearSkillAim();
            if (_stageBound) { Stage.inst.onTouchEnd.RemoveCapture(OnSkillTouchEnd); _stageBound = false; }
            if (_skillButton != null && !_skillButton.isDisposed) {
                _skillButton.onTouchBegin.RemoveCapture(OnSkillButtonDown);
                _skillButton.Dispose();
            }
            _skillButton = null; _icon = null; _iconShadow = null; _buttonFace = null; _buttonFill = null; _iconKind = null;
            _line.Dispose();
        }
    }
}
