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
        private GComponent? _buttonHost;
        private readonly SkillAimLine _line = new();
        private float _buttonSize, _faceScale = 1f;
        private TargetKind? _iconKind;
        private Skill? _aimSkill;
        private long _skillSn;
        private bool _mouseStarted;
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
            var move = view.btn_Move;
            if (!origin.visible || !origin.onStage || !move.visible) { RemoveSkillButton(); return false; }
            var menu = (UIManager.inst.expression.contentPane as UIExpressionWindow)?.com_ChatMenu;
            if (menu == null || menu.isDisposed) { RemoveSkillButton(); return false; }
            var texture = (kind == TargetKind.Player ? menu.image_HP : menu.image_Attack)?.texture;
            if (texture == null) { RemoveSkillButton(); return false; }
            if (_skillButton == null || _skillButton.isDisposed || _buttonHost == null || _buttonHost.isDisposed) {
                RemoveSkillButton();
                // Create a fresh package instance, NOT the live Move button: keep the original
                // pink artwork, state controller, sound and hover/down effects, but no Move callback.
                var raw = string.IsNullOrEmpty(move.resourceURL) ? null : UIPackage.CreateObjectFromURL(move.resourceURL);
                if (!(raw is GButton button)) { raw?.Dispose(); return false; }
                _skillButton = button;
                button.name = "NativeAimButton";
                button.opaque = true;
                button.relatedController = null;
                button.linkedPopup = null;
                button.changeStateOnClick = false;
                button.selected = false;
                button.title = string.Empty; button.selectedTitle = string.Empty;
                // Some package labels are nested rather than named 'title'. Clear the actual
                // text objects in this new button, not the original movement button.
                HideMoveText(button);
                var title = button.GetChild("title");
                if (title != null) title.visible = false;
                button.xMin = 0f; button.yMin = 0f;

                // Scale the parent, not the native button, so its own downEffect=scale and
                // over/down state transitions remain independent of the layout scale.
                _buttonHost = new GComponent { name = "DirectTargetCastSkillAim", opaque = false };
                _buttonHost.SetSize(button.width, button.height);
                _buttonHost.AddChild(button);
                var icons = new GComponent { name = "AimIcon", touchable = false, opaque = false };
                icons.SetSize(button.width, button.height);
                button.AddChild(icons);
                _iconShadow = new GImage { touchable = false, color = new Color(.17f, .09f, .15f, 1f) };
                _icon = new GImage { touchable = false, color = new Color(.38f, .14f, .27f, 1f) };
                icons.AddChild(_iconShadow);
                icons.AddChild(_icon);
                view.AddChild(_buttonHost);
                // Let native displayObject listeners run normally. A capture handler which
                // stops propagation suppresses the original down/up/click state transitions.
                button.onTouchBegin.Add(OnSkillButtonDown);
                button.onClick.Add(OnSkillButtonClick);
                Stage.inst.onTouchEnd.AddCapture(OnSkillTouchEnd);
                _stageBound = true;
                _iconKind = null;
            }
            if (_iconKind != kind || _icon!.texture != texture) {
                _icon!.texture = texture; _iconShadow!.texture = texture; _iconKind = kind;
                float w = Mathf.Min(_skillButton.width, _skillButton.height) * .54f, h = w;
                if (texture.width > texture.height) h *= (float)texture.height / texture.width;
                else if (texture.height > 0) w *= (float)texture.width / texture.height;
                float x = (_skillButton.width - w) * .5f, y = (_skillButton.height - h) * .5f;
                _icon.SetSize(w, h); _icon.SetXY(x, y);
                _iconShadow.SetSize(w + 2f, h + 2f); _iconShadow.SetXY(x - 1f, y - 1f);
            }
            var moveRect = Targeting.BoundsIn(move, view);
            var skillRect = Targeting.BoundsIn(origin, view);
            float scale = .88f * Mathf.Min(moveRect.width / Mathf.Max(1f, _buttonHost.width),
                moveRect.height / Mathf.Max(1f, _buttonHost.height));
            float wScaled = _buttonHost.width * scale, hScaled = _buttonHost.height * scale;
            if (Mathf.Min(wScaled, hScaled) < 16f) { _buttonHost.visible = false; return false; }
            var buttonPos = new Vector2(skillRect.xMin - wScaled - 8f, skillRect.center.y - hScaled * .5f);
            var newRect = new Rect(buttonPos.x, buttonPos.y, wScaled, hScaled);
            if (newRect.Overlaps(moveRect)) {
                buttonPos.x = Mathf.Min(buttonPos.x, moveRect.xMin - wScaled - 8f);
                newRect.x = buttonPos.x;
            }
            if (buttonPos.x < 0 || newRect.Overlaps(moveRect)) { _buttonHost.visible = false; return false; }
            if (!Mathf.Approximately(_buttonHost.scaleX, scale) || !Mathf.Approximately(_buttonHost.scaleY, scale))
                _buttonHost.SetScale(scale, scale);
            _buttonHost.SetXY(buttonPos.x, buttonPos.y);
            _buttonHost.visible = true;
            return true;
        }
        private static void HideMoveText(GComponent component) {
            for (int i = 0; i < component.numChildren; i++) {
                var child = component.GetChildAt(i);
                if (child is GTextField text) { text.text = string.Empty; text.visible = false; }
                else if (child is GComponent nested) HideMoveText(nested);
            }
        }
        private void OnSkillButtonDown(EventContext e) {
            if (e.inputEvent == null || e.inputEvent.button != 0) return;
            TryBeginFromButton(true);
            // No StopPropagation: preserve the native GButton touch capture and animation.
        }
        private void OnSkillButtonClick(EventContext e) {
            if (e.inputEvent == null || e.inputEvent.button != 0 ||
                !Targeting.Contains(_buttonHost, Stage.inst.touchPosition)) return;
            // A normal click is an independent entry point if TouchBegin was not delivered.
            // If the press already began aiming, never toggle/cancel it on this same click.
            if (_aimSkill == null) TryBeginFromButton(false);
        }
        private void TryBeginFromButton(bool pressed) {
            if (!_skillsEnabled || _skillFault || _disposed) return;
            try {
                if (!_native.Refresh() || !GetSkill(out var skill, out _) || !SkillReady(skill!, true)) return;
                BeginSkillAim(skill!, pressed);
            } catch (Exception ex) { FailSkill(ex); }
        }
        private void BeginSkillAim(Skill skill, bool mouseStarted) {
            ClearSkillAim(); CancelCardAim();
            if (!SkillReady(skill, true) || _native.SkillTargets(skill) == null) return;
            _aimSkill = skill; _skillSn = _native.Sn; _mouseStarted = mouseStarted;
            _lastHeld = InputService.IsMouseButtonHeld(0);
            UpdateLine();
        }
        private void OnSkillTouchEnd(EventContext e) {
            if (_aimSkill == null || e.inputEvent == null || e.inputEvent.button != 0) return;
            try {
                if (Targeting.Contains(_buttonHost, Stage.inst.touchPosition)) {
                    // A click on the aim button itself must not be consumed or treated as a
                    // target selection. Let GButton receive TouchEnd and its normal Click.
                    _mouseStarted = false; _lastHeld = false; return;
                }
                // Prevent the target click from triggering a second UI action, but do not
                // stop TouchEnd propagation: the native pressed button must reset its state.
                Stage.inst.CancelClick(e.inputEvent.touchId);
                ReleaseSkillPointer();
            } catch (Exception ex) { FailSkill(ex); }
        }
        private void ReleaseSkillPointer() {
            if (Targeting.Contains(_buttonHost, Stage.inst.touchPosition)) {
                _mouseStarted = false; _lastHeld = false; return;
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
            _aimSkill = null; _skillSn = 0; _mouseStarted = false;
            _line.Hide();
        }
        private void RemoveSkillButton() {
            ClearSkillAim();
            if (_stageBound) { Stage.inst.onTouchEnd.RemoveCapture(OnSkillTouchEnd); _stageBound = false; }
            if (_skillButton != null && !_skillButton.isDisposed) {
                _skillButton.onTouchBegin.Remove(OnSkillButtonDown);
                _skillButton.onClick.Remove(OnSkillButtonClick);
            }
            if (_buttonHost != null && !_buttonHost.isDisposed) _buttonHost.Dispose();
            else if (_skillButton != null && !_skillButton.isDisposed) _skillButton.Dispose();
            _skillButton = null; _buttonHost = null; _icon = null; _iconShadow = null; _iconKind = null;
            _line.Dispose();
        }
    }
}
