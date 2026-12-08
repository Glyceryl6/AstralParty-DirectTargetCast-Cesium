using System;
using System.Collections.Generic;
using CesiumLoader.SDK.Inputs;
using CesiumLoader.SDK.Logging;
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
        private string _skillTargetTooltipText = string.Empty;
        private GComponent? _nativeSkillContainer;
        private string? _nativeSkillContainerOriginalTooltip;
        private GImage? _nativeSkillTipImage;
        private string? _nativeSkillTipOriginalTooltip;
        private GImage? _nativeSkillHoverImage;
        private string? _nativeSkillHoverOriginalTooltip;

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

            string targetTooltip = SkillTargetTooltip(skill.skillId, rule.Kind, room!.IsPVP());
            var menu = (UIManager.inst.expression?.contentPane as UIExpressionWindow)?.com_ChatMenu;
            var texture = room!.IsPVP() ? menu?.image_Attack?.texture :
                rule.Kind == TargetKind.Player ? menu?.image_HP?.texture : menu?.image_Attack?.texture;
            if (texture == null) {
                // The native target-tip icon can still show the correct target type even
                // while the expression package (used only for the badge texture) is loading.
                _skillTargetTooltipText = targetTooltip;
                ApplyNativeSkillTooltips(view, targetTooltip);
                if (_skillTargetBadge != null && !_skillTargetBadge.isDisposed) _skillTargetBadge.visible = false;
                return;
            }

            if (!ReferenceEquals(_skillBadgeView, view) || _skillTargetBadge == null || _skillTargetBadge.isDisposed) {
                try { CreateSkillTargetBadge(view); }
                catch (Exception ex) {
                    // A badge resource failure must not disable the actual skill aim hooks.
                    RestoreSkillButtonVisual();
                    SdkLog.Warn("DirectTargetCast", Lang.Get("log_skill_badge_unavailable") + ex.Message);
                    return;
                }
            }
            if (_skillTargetBadge == null || _skillTargetIcon == null) return;
            if (!ReferenceEquals(_skillTargetIcon.texture, texture)) {
                _skillTargetIcon.texture = texture;
                FitSkillTargetIcon(_skillTargetIcon, texture, 34f);
            }
            // Keep the original mark-HUD texture's native pink/white colors. The old
            // brown tint made the icon look unrelated to the in-game mark menu.
            _skillTargetIcon.color = Color.white;
            _skillTargetIcon.alpha = 1f;
            _skillTargetIcon.grayed = false;
            _skillTargetTooltipText = targetTooltip;
            // The visible target icon is part of the native UIHandCard_Com_Skill. Its
            // package tooltip used to remain the generic "技能目标" label. Update the
            // native icon and hover overlay as well as our badge, using the same localized
            // target description. This keeps the game's normal tooltip behavior/style.
            ApplyNativeSkillTooltips(view, _skillTargetTooltipText);
            _skillTargetBadge.visible = true;
            _skillTargetBadge.touchable = true;
            _skillTargetBadge.opaque = true;
            _skillTargetBadge.grayed = false;
            _skillTargetBadge.alpha = 1f;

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
            // Keep the custom-drawn badge. Use the game's deep pink (#ff2c91) with
            // a black outline; do not replace the existing button with a native asset.
            var badge = new GComponent {
                name = "DirectTargetCast.SkillTargetBadge",
                touchable = true,
                opaque = true
            };
            badge.SetSize(58f, 58f);
            badge.sortingOrder = 32000;
            badge.tooltips = _skillTargetTooltipText;
            badge.onClick.Set((EventCallback0)(() => { }));

            var shadow = new GGraph { touchable = false };
            shadow.SetSize(58f, 58f);
            shadow.DrawEllipse(58f, 58f, new Color(0f, 0f, 0f, .42f));
            shadow.SetXY(0f, 2f);
            badge.AddChild(shadow);

            var outline = new GGraph { touchable = false };
            // Keep the original self-drawn circle, but make the black ring about 1 mm
            // thick at the game's UI scale (4 UI units on a 58-unit badge).
            outline.SetSize(58f, 58f);
            outline.DrawEllipse(58f, 58f, Color.black);
            outline.SetXY(0f, 0f);
            badge.AddChild(outline);

            var fill = new GGraph { touchable = false };
            fill.SetSize(50f, 50f);
            fill.DrawEllipse(50f, 50f, new Color(1f, 44f / 255f, 145f / 255f, 1f));
            fill.SetXY(4f, 4f);
            badge.AddChild(fill);

            var icon = new GImage { name = "DirectTargetCast.SkillTargetIcon", touchable = false };
            icon.color = Color.white;
            icon.alpha = 1f;
            icon.grayed = false;
            badge.AddChild(icon);
            view.AddChild(badge);
            _skillBadgeView = view;
            _skillTargetBadge = badge;
            _skillTargetIcon = icon;
        }

        private static void FitSkillTargetIcon(GImage icon, NTexture texture, float maxSize) {
            float aspect = texture == null || texture.height <= 0
                ? 1f : Mathf.Max(.1f, texture.width / (float)texture.height);
            float width = aspect >= 1f ? maxSize : maxSize * aspect;
            float height = aspect >= 1f ? maxSize / aspect : maxSize;
            icon.SetSize(width, height);
            icon.SetXY((58f - width) * .5f, (58f - height) * .5f);
        }

        private static string SkillTargetTooltip(int skillId, TargetKind kind, bool isPvp) {
            // The badge describes the native selection rules, independently of cooldown.
            // Put the actual target in the text; never spend the first line on a generic header.
            if (kind == TargetKind.Land) return Lang.Get("skill_target_land");
            switch (skillId) {
                case 10701: case 10901: case 11201: case 11501:
                case 12001: case 12501: case 12701:
                    return Lang.Get("skill_target_enemy_player");
            }
            if (kind == TargetKind.Monster) return Lang.Get("skill_target_monster");
            if (kind == TargetKind.Player) {
                if (isPvp) return Lang.Get("skill_target_player");
                if (skillId == 12401 || skillId == 12402 || skillId == 30402)
                    return Lang.Get("skill_target_teammate");
                return Lang.Get("skill_target_self_or_teammate");
            }
            return Lang.Get(isPvp ? "skill_target_enemy_player" : "skill_target_enemy");
        }

        private static string SkillAimPrompt(TargetKind kind) {
            if (kind == TargetKind.Land)
                return Lang.Get("skill_aim_land");
            if (kind == TargetKind.Player)
                return Lang.Get("skill_aim_player");
            if (kind == TargetKind.Monster)
                return Lang.Get("skill_aim_monster");
            return Lang.Get("skill_aim_enemy");
        }

        private static void SetNativeTooltip(GObject target, string text) {
            if (target != null && !target.isDisposed && target.tooltips != text) target.tooltips = text;
        }

        private void ApplyNativeSkillTooltips(UIHandCardPanel view, string text) {
            var container = view.com_Skill;
            if (container != null && !container.isDisposed) {
                if (!ReferenceEquals(_nativeSkillContainer, container)) {
                    RestoreNativeSkillContainerTooltip();
                    _nativeSkillContainer = container;
                    _nativeSkillContainerOriginalTooltip = container.tooltips;
                }
                SetNativeTooltip(container, text);
            }
            var tip = view.com_Skill.image_Tip;
            if (tip != null && !tip.isDisposed) {
                if (!ReferenceEquals(_nativeSkillTipImage, tip)) {
                    RestoreNativeSkillTipTooltip();
                    _nativeSkillTipImage = tip;
                    _nativeSkillTipOriginalTooltip = tip.tooltips;
                }
                SetNativeTooltip(tip, text);
            }
            var hover = view.com_Skill.image_Hover;
            if (hover != null && !hover.isDisposed) {
                if (!ReferenceEquals(_nativeSkillHoverImage, hover)) {
                    RestoreNativeSkillHoverTooltip();
                    _nativeSkillHoverImage = hover;
                    _nativeSkillHoverOriginalTooltip = hover.tooltips;
                }
                SetNativeTooltip(hover, text);
            }
            if (_skillTargetBadge != null && !_skillTargetBadge.isDisposed && _skillTargetBadge.tooltips != text)
                _skillTargetBadge.tooltips = text;
        }

        private void RestoreNativeSkillContainerTooltip() {
            if (_nativeSkillContainer != null && !_nativeSkillContainer.isDisposed)
                _nativeSkillContainer.tooltips = _nativeSkillContainerOriginalTooltip ?? string.Empty;
            _nativeSkillContainer = null;
            _nativeSkillContainerOriginalTooltip = null;
        }

        private void RestoreNativeSkillTipTooltip() {
            if (_nativeSkillTipImage != null && !_nativeSkillTipImage.isDisposed)
                _nativeSkillTipImage.tooltips = _nativeSkillTipOriginalTooltip ?? string.Empty;
            _nativeSkillTipImage = null;
            _nativeSkillTipOriginalTooltip = null;
        }

        private void RestoreNativeSkillHoverTooltip() {
            if (_nativeSkillHoverImage != null && !_nativeSkillHoverImage.isDisposed)
                _nativeSkillHoverImage.tooltips = _nativeSkillHoverOriginalTooltip ?? string.Empty;
            _nativeSkillHoverImage = null;
            _nativeSkillHoverOriginalTooltip = null;
        }

        private void RestoreNativeSkillTooltips() {
            RestoreNativeSkillContainerTooltip();
            RestoreNativeSkillTipTooltip();
            RestoreNativeSkillHoverTooltip();
        }

        private void RestoreSkillButtonVisual() {
            RestoreNativeSkillTooltips();
            _skillTargetTooltipText = string.Empty;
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

            if (_aimSkill != null) {
                TargetRule aimRule = _rules.Skills[_aimSkill.skillId];
                if (aimRule.Kind == TargetKind.Land) {
                    int landRange = SkillLandRange(_aimSkill, aimRule);
                    var land = _targeting.DetectPanelLand(_native, landRange, false, true,
                        out bool landValid);
                    _line.SetInvalid(land != null && !landValid);
                    if (land == null) _preview.ShowInstruction(SkillAimPrompt(TargetKind.Land));
                    else _preview.UpdateLand(land, _aimSkill.skillConfig.NameID, _aimSkill.skillId,
                        unavailable: !landValid);
                } else {
                    var allowed = _native.SkillTargets(_aimSkill);
                    if (allowed == null) { ClearSkillAim(); return; }
                    var hit = _targeting.DetectSkillHit(_native, rule!.Kind, allowed, true);
                    _line.SetInvalid(hit.Id != 0 && !hit.Valid);
                    if (hit.Id == 0) _preview.ShowInstruction(SkillAimPrompt(rule.Kind));
                    else _preview.Update(_native, hit.Id, _aimSkill.skillConfig.NameID, UIStringType.Skill,
                        _aimSkill.skillId, unavailable: !hit.Valid);
                }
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
            ClearWorldTargetSelection();
            ClearHandCardAim();
            TargetRule rule = _rules.Skills[skill.skillId];
            if (!SkillReady(skill, true)) return;
            if (rule.Kind == TargetKind.Land) {
                _aimSkill = skill;
                _skillSn = _native.Sn;
                _mouseStarted = mouseStarted;
                _lastHeld = InputService.IsMouseButtonHeld(0);
                _preview.ShowInstruction(SkillAimPrompt(rule.Kind));
                _line.SetInvalid(false);
                UpdateLine();
                return;
            }
            var allowed = _native.SkillTargets(skill);
            if (allowed == null || allowed.Count == 0) return;
            _aimSkill = skill;
            _skillSn = _native.Sn;
            _mouseStarted = mouseStarted;
            _lastHeld = InputService.IsMouseButtonHeld(0);
            _preview.ShowInstruction(SkillAimPrompt(rule.Kind));
            _line.SetInvalid(false);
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
            bool locked = false, sendStarted = false, keepAim = false;
            long sn = _skillSn;
            try {
                if (!_skillsEnabled || _skillFault || !_native.Refresh() || _native.Sn != _skillSn ||
                    !ReferenceEquals(_native.View!.com_Skill.btn_Skill, _skillButton) ||
                    !GetSkill(out var current, out var rule) || !ReferenceEquals(aim, current) || !SkillReady(aim, true)) return;
                if (rule!.Kind == TargetKind.Land) {
                    int landRange = SkillLandRange(aim, rule);
                    var land = _targeting.DetectPanelLand(_native, landRange, false, false,
                        out bool landValid);
                    if (land == null) return; // Clicking empty space cancels aim mode.
                    if (!landValid) {
                        _preview.UpdateLand(land, aim.skillConfig.NameID, aim.skillId,
                            unavailable: true);
                        _line.SetInvalid(true);
                        keepAim = true;
                        return;
                    }

                    _attempted = _skillSn;
                    MarkInputConsume.Consume();
                    locked = true;
                    _native.Forbid();
                    _nativeClickLocked = false;
                    _unlockNativeClickPending = false;
                    var landButton = _native.View!.com_Skill.btn_Skill;
                    landButton.touchable = false;
                    landButton.grayed = true;
                    sendStarted = true;
                    _native.Logic!.card.RequestReleaseSkillC2S(sn, aim.skillId, null, null, null, 0,
                        new List<int> { land.Id });
                    return;
                }
                var allowed = _native.SkillTargets(aim);
                if (allowed == null) return;
                var hit = _targeting.DetectSkillHit(_native, rule!.Kind, allowed, true);
                if (hit.Id == 0) return; // Clicking empty space cancels aim mode.
                if (!hit.Valid) {
                    _preview.Update(_native, hit.Id, aim.skillConfig.NameID, UIStringType.Skill,
                        aim.skillId, unavailable: true);
                    _line.SetInvalid(true);
                    keepAim = true;
                    return;
                }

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
                aim.RequestReleaseSkillBySelectTarget(sn, new List<long> { hit.Id });
                if (rule.Kind == TargetKind.Player) _native.Logic!.action.playerAction = PlayerActionEnum.NONE;
            } catch (Exception ex) {
                if (locked && !sendStarted) {
                    try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                }
                FailSkill(ex);
            } finally { if (!keepAim) ClearSkillAim(); }
        }

        private static int SkillLandRange(Skill skill, TargetRule rule) {
            if (skill.skillConfig == null || rule.RangeParam < 0) return -1;
            var parameters = skill.skillConfig.Params;
            return parameters != null && rule.RangeParam < parameters.Count
                ? parameters[rule.RangeParam] : 0;
        }

        // World selection follows the stock skill action gate and live skill rules, not
        // the native button's cached grayed/touchable state. Some card effects update
        // activeSkillCD after the last DealUseEffectCard UI refresh, so the button can lag.
        private bool SkillReadyForWorld(Skill skill) {
            var button = _native.View?.com_Skill?.btn_Skill;
            var self = _native.Self;
            return CanWorldSkillAct() && _dragCard == null && _handAimCard == null && _aimSkill == null &&
                GObject.draggingObject == null && button != null && !button.isDisposed && button.visible && button.onStage &&
                self != null && self.player != null && self.CharacterInst != null && self.CharacterInst.activeSkillVail &&
                skill.SkillUsable(self.player.Id);
        }

        private bool CanUseWorldSkill(long targetId, out Skill? skill) {
            skill = null;
            if (!_skillsEnabled || _skillFault || !GetSkill(out skill, out var rule) ||
                skill == null || rule == null || rule.Kind == TargetKind.Land ||
                !SkillReadyForWorld(skill)) return false;
            var allowed = _native.SkillTargets(skill);
            if (allowed == null) return false;
            if (targetId != 0) return WorldTargetAvailable(targetId) && allowed.Contains(targetId);
            foreach (long id in allowed) if (WorldTargetAvailable(id)) return true;
            return false;
        }

        private void UseWorldTargetSkill() {
            try {
                if (!_worldSession || _worldWaiting || !_native.Refresh() ||
                    _native.Sn != _worldTargetSn || !CanUseWorldSkill(_worldTargetCharacterId, out var skill) || skill == null) return;
                if (_worldTargetCharacterId == 0) {
                    StartWorldRetarget(null, skill);
                    return;
                }
                SendWorldSkill(skill, _worldTargetCharacterId);
            } catch (Exception ex) { FailWorldTargetSelection(ex); }
        }

        private void SendWorldSkill(Skill skill, long targetId) {
            if (!CanUseWorldSkill(targetId, out var current) || !ReferenceEquals(skill, current)) return;
            long sn = _native.Sn;
            bool locked = false, sendStarted = false;
            try {
                var rule = _rules.Skills[skill.skillId];
                _attempted = sn;
                MarkInputConsume.Consume();
                _native.Forbid();
                locked = true;
                _nativeClickLocked = false;
                _unlockNativeClickPending = false;
                var nativeButton = _native.View!.com_Skill.btn_Skill;
                nativeButton.touchable = false;
                nativeButton.grayed = true;
                sendStarted = true;
                // The stock target-skill request clears CardSN immediately. It is not a
                // card-use wait, so do not leave the picker showing "waiting for card".
                skill.RequestReleaseSkillBySelectTarget(sn, new List<long> { targetId });
                if (rule.Kind == TargetKind.Player) _native.Logic!.action.playerAction = PlayerActionEnum.NONE;
                ClearWorldTargetSelection();
            } catch (Exception ex) {
                if (locked && !sendStarted) {
                    try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                }
                SdkLog.Warn("DirectTargetCast", Lang.Get("log_world_skill_failed") + ex.Message);
                ClearWorldTargetSelection();
            }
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
