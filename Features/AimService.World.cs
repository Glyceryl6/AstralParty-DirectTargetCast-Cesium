using System;
using System.Collections.Generic;
using Core;
using Core.Mark;
using Core.Net;
using Core.Scene;
using Core.Unit;
using CesiumLoader.SDK.Inputs;
using CesiumLoader.SDK.Logging;
using FairyGUI;
using GameLogic;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed partial class AimService {
        private const float WorldClickThreshold = 12f;
        private const float WorldWaitTimeout = 25f;
        private readonly SkillAimLine _worldLine = new SkillAimLine();
        private readonly TargetPreview _worldHoverPreview = new TargetPreview(32761);
        private bool _worldSession, _worldWaiting, _worldRetarget, _worldPressed, _worldPressBlocked;
        private Vector2 _worldPressPoint, _worldTargetAnchor;
        private int _worldClickFrame = -1, _worldConsumeFrame = -1, _worldAimFrame = -1, _worldPressButton = -1, _worldConsumedButton = -1;
        private bool _worldFromActionRow;
        private int? _worldGroupLandId;
        private long _worldTargetCharacterId, _worldTargetSn;
        private UnitLand? _worldTargetLand;
        private float _worldWaitUntil, _worldNextRefresh, _worldReadySince = -1f;
        private UIHandCard_Button_Card? _worldAimCard;
        private int _worldAimGuid;
        private Skill? _worldAimSkill;

        // Card submissions are guarded by the attempted sequence number. Skill readiness is
        // evaluated separately because a card can reduce activeSkillCD without granting a
        // second card submission for the same sequence.
        private bool CanWorldAct() => _native.CanAct(_attempted, allowCardPreview: true) &&
            _native.Logic?.battle.curPlayerId == _native.Self?.player?.Id;

        private bool CanWorldSkillAct() => _native.CanReleaseSkill() &&
            _native.Logic?.battle.curPlayerId == _native.Self?.player?.Id;

        private bool CanWorldInputAct() => CanWorldAct() || CanUseWorldSkill(0L, out _);

        private bool WorldInputAvailable() => !_disposed && ((_cardsEnabled && !_cardFault) || (_skillsEnabled && !_skillFault)) &&
            _dragCard == null && _handAimCard == null && _aimSkill == null && GObject.draggingObject == null;

        private void BindWorldInput() {
            if (_worldClickBound) return;
            Stage.inst.onTouchBegin.AddCapture(OnWorldTargetTouchBegin);
            Stage.inst.onTouchEnd.AddCapture(OnWorldTargetTouchEnd);
            _worldClickBound = true;
        }

        private void UnbindWorldInput() {
            if (!_worldClickBound) return;
            try {
                Stage.inst.onTouchBegin.RemoveCapture(OnWorldTargetTouchBegin);
                Stage.inst.onTouchEnd.RemoveCapture(OnWorldTargetTouchEnd);
            } catch (Exception) { }
            _worldClickBound = false;
            _worldPressed = false; _worldPressButton = -1;
        }

        private void OnWorldTargetTouchBegin(EventContext e) {
            if (e.inputEvent == null) return;
            int button = e.inputEvent.button;
            if (button != 1 && (button != 0 || !_worldSession)) return;
            try { RecordWorldPress(button); } catch (Exception ex) { FailWorldTargetSelection(ex); }
        }

        private void RecordWorldPress(int button) {
            if (_worldPressed) return;
            _worldPressed = true; _worldPressButton = button;
            _worldPressPoint = Stage.inst.touchPosition;
            _worldPressBlocked = !WorldInputAvailable() || _worldPanel.ContainsPointer || IsPointerOnHandUi(_worldPressPoint);
        }

        private void OnWorldTargetTouchEnd(EventContext e) {
            if (e.inputEvent == null) return;
            int button = e.inputEvent.button;
            bool accepted = _worldPressed && button == _worldPressButton && CompleteWorldClick();
            if (accepted || (_worldConsumeFrame == Time.frameCount && button == _worldConsumedButton))
                Stage.inst.CancelClick(e.inputEvent.touchId);
        }

        // Stage capture is primary; SDK polling covers map paths without a Stage event.
        // Left clicks only dismiss an existing panel or confirm an explicit retarget aim.
        private void PollWorldInput() {
            if (_worldClickFrame == Time.frameCount) return;
            if (_worldPressed) {
                if (!InputService.IsMouseButtonHeld(_worldPressButton)) CompleteWorldClick();
                return;
            }
            if (InputService.IsMouseButtonPressed(1) || InputService.IsMouseButtonHeld(1)) RecordWorldPress(1);
            else if (_worldSession && InputService.IsMouseButtonPressed(0)) RecordWorldPress(0);
        }

        private bool CompleteWorldClick() {
            if (!_worldPressed) return false;
            int button = _worldPressButton;
            _worldPressed = false; _worldPressButton = -1;
            if (_worldClickFrame == Time.frameCount) return false;
            _worldClickFrame = Time.frameCount;
            Vector2 point = Stage.inst.touchPosition;
            if (_worldPanel.ContainsPointer || _worldPanel.InputCaptured) return false;
            try {
                if ((point - _worldPressPoint).sqrMagnitude > WorldClickThreshold * WorldClickThreshold) {
                    LogWorldClick("drag_ignored"); return false;
                }
                if (_worldWaiting) {
                    // A card may finish by reducing the active skill cooldown instead of
                    // granting another card. If the game has already published a valid
                    // CARD action and the skill is now usable, allow this right-click to
                    // reopen the picker without clearing the card duplicate guard.
                    bool refreshed = _native.Refresh();
                    bool skillReady = refreshed && CanUseWorldSkill(0L, out _);
                    bool cardReady = refreshed && _native.Sn != _worldTargetSn && CanWorldAct();
                    if (skillReady || cardReady) {
                        _worldWaiting = false;
                        _worldTargetSn = _native.Sn;
                        _worldReadySince = -1f;
                        _worldWaitUntil = 0f;
                        _worldNextRefresh = 0f;
                        _worldPanel.SetWaiting(false);
                    } else {
                        if (!GRoot.inst.hasModalWindow && !GRoot.inst.modalWaiting && !GRoot.inst.hasAnyPopup)
                            DismissWorldTargetSelection();
                        // Preserve the original left-click player-info/camera handlers.
                        return false;
                    }
                }
                bool aiming = _worldAimCard != null || _worldAimSkill != null;
                if (button == 0 && !aiming) {
                    if (_worldSession) DismissWorldTargetSelection();
                    return false;
                }
                if (button == 1 && aiming) {
                    DismissWorldTargetSelection(); return false;
                }
                if (_worldPressBlocked || !WorldInputAvailable()) {
                    LogWorldClick("press_blocked"); return false;
                }
                if (!_native.Refresh() || !CanWorldInputAct() || IsPointerOnHandUi(point)) {
                    LogWorldClick("blocked"); ClearWorldTargetSelection(); return false;
                }
                if (aiming) {
                    if (Time.frameCount <= _worldAimFrame) return false;
                    bool handled = FinishWorldRetarget();
                    if (handled) { _worldConsumeFrame = Time.frameCount; _worldConsumedButton = button; }
                    return handled;
                }
                if (button != 1) return false;
                var hit = _targeting.DetectPanelTarget(_native, TargetKind.Enemy, null, false, allowPlayerRows: true);
                bool fromRow = Targeting.IsActionListPointer(_native, point);
                long id = hit.Id;
                UnitLand? land = null;
                if (!fromRow) {
                    // Prefer the actual actor hit; otherwise use the independent MapLand ray
                    // under floating labels, even if a monster occupies that tile.
                    if (id != 0 && WorldTargetAvailable(id))
                        land = _native.Logic?.battle.GetPlayerDataById(id)?.CharacterInst?.standLand;
                    if (land == null) land = _targeting.DetectPanelLand(_native, -1, false, false, out _);
                    if (!MapCharacterAllowed(id)) id = 0;
                    if (id == 0 && land != null) {
                        var candidates = CollectWorldTargetIds(0, false, land.Id);
                        // On a crowded tile prefer a monster rather than accidentally selecting a teammate.
                        foreach (long candidate in candidates) {
                            if (_native.Logic?.battle.GetPlayerDataById(candidate)?.characterType == CharacterType.Monster) { id = candidate; break; }
                        }
                        if (id == 0 && candidates.Count != 0) id = candidates[0];
                    }
                }
                if (id != 0 && WorldTargetAvailable(id)) {
                    var cards = CollectCharacterTargetCards(id);
                    bool showSkill = CanUseWorldSkill(id, out _);
                    var group = CollectWorldTargetIds(id, fromRow, land?.Id);
                    bool anyAction = cards.Count != 0 || showSkill || CollectDirectWorldCards(id).Count != 0;
                    if (!anyAction && !fromRow) {
                        long replacement = FindValidWorldTarget(group, id);
                        if (replacement != 0) {
                            id = replacement;
                            cards = CollectCharacterTargetCards(id);
                            showSkill = CanUseWorldSkill(id, out _);
                            anyAction = true;
                        }
                    }
                    LogWorldClick("actor=" + id + " candidates=" + group.Count + " cards=" + cards.Count + " skill=" + showSkill);
                    if (anyAction) {
                        OpenWorldSelection(id, null, point, cards, showSkill, fromRow);
                        MarkInputConsume.Consume(); _worldConsumeFrame = Time.frameCount; _worldConsumedButton = button; return true;
                    }
                }
                // The action row always selects its explicit player, not land behind it.
                if (fromRow) { ClearWorldTargetSelection(); return false; }
                if (land != null) {
                    var cards = CollectLandTargetCards(land);
                    LogWorldClick("land=" + land.Id + " cards=" + cards.Count);
                    if (cards.Count != 0) {
                        OpenWorldSelection(0, land, point, cards, false);
                        MarkInputConsume.Consume(); _worldConsumeFrame = Time.frameCount; _worldConsumedButton = button; return true;
                    }
                }
                if (land == null) LogWorldClick("no_target");
                ClearWorldTargetSelection();
            } catch (Exception ex) { FailWorldTargetSelection(ex); }
            return false;
        }

        private void LogWorldClick(string result) {
            if (!_worldDiagnostics) return;
            SdkLog.Warn("DirectTargetCast", Lang.Get("log_world_diagnostics") + result +
                " action=" + _native.Logic?.action?.playerAction + " sn=" + _native.Sn +
                " self=" + _native.Self?.player?.Id + " turn=" + _native.Logic?.battle.curPlayerId +
                " handTouchable=" + _native.View?.container_Card.touchable +
                " popup=" + GRoot.inst.hasAnyPopup + " modal=" + GRoot.inst.hasModalWindow +
                " ui=" + (GRoot.inst.touchTarget?.GetType().Name ?? "none"));
        }

        private bool IsPointerOnHandUi(Vector2 point) {
            // container_Card spans the map in some layouts. Only the rendered cards and
            // real action buttons are excluded; never exclude the whole container.
            if (Targeting.Contains(_native.View?.btn_Move, point) ||
                Targeting.Contains(_native.View?.com_Skill?.btn_Skill, point)) return true;
            if (_native.Cards != null) {
                foreach (var item in _native.Cards)
                    if (item != null && !item.isDisposed && !item.IsRelease &&
                        Targeting.Contains(item.com_Card, point)) return true;
            }
            return false;
        }

        private bool WorldTargetAvailable(long id) {
            var target = _native.Logic?.battle.GetPlayerDataById(id);
            return target?.player != null && target.CharacterInst != null &&
                (target.characterType == CharacterType.Hero || target.characterType == CharacterType.Monster);
        }

        private bool MapCharacterAllowed(long id) => id != 0 && WorldTargetAvailable(id) && (_mapPlayerTargets ||
            _native.Logic?.battle.GetPlayerDataById(id)?.characterType == CharacterType.Monster);

        private bool WorldTargetAlive(long id) {
            var target = _native.Logic?.battle.GetPlayerDataById(id);
            return WorldTargetAvailable(id) && target!.Property.HP.Value > 0;
        }

        // A target is only worth showing when at least one current action can resolve
        // against it. The native target list (GetTargetPlayers) remains authoritative
        // for team, life, range and card-specific rules.
        private bool WorldTargetHasAction(long id) => id != 0 && WorldTargetAvailable(id) &&
            (CollectCharacterTargetCards(id).Count != 0 || CanUseWorldSkill(id, out _) ||
                CollectDirectWorldCards(id).Count != 0);

        private bool WorldLandHasAction(UnitLand? land) =>
            land != null && CollectLandTargetCards(land).Count != 0;

        private long FindValidWorldTarget(IReadOnlyList<long> ids, long exclude) {
            long fallback = 0;
            foreach (long candidate in ids) {
                if (candidate == exclude || !WorldTargetHasAction(candidate)) continue;
                // Keep the crowded-tile preference for monsters used by the initial pick.
                if (_native.Logic?.battle.GetPlayerDataById(candidate)?.characterType == CharacterType.Monster)
                    return candidate;
                if (fallback == 0) fallback = candidate;
            }
            return fallback;
        }

        private void OpenWorldSelection(long id, UnitLand? land, Vector2 point,
            List<UIHandCard_Button_Card> cards, bool showSkill, bool fromActionRow = false) {
            ClearWorldTargetSelection();
            _worldSession = true;
            _worldTargetCharacterId = id;
            _worldFromActionRow = fromActionRow;
            _worldGroupLandId = fromActionRow ? null : land?.Id ?? (id == 0 ? null : _native.Logic?.battle.GetPlayerDataById(id)?.CharacterInst?.standLand?.Id);
            _worldTargetLand = land;
            _worldTargetSn = _native.Sn;
            _worldTargetAnchor = ProjectWorldTarget() ?? point;
            _native.CloseCardPreview();
            RefreshWorldPanel(cards, showSkill);
            UpdateWorldPresentation();
        }

        // Project the selected map object each frame, using the same screen-Y conversion
        // as the stock UIBattleInfoPanel. Do not clamp an off-screen/behind-camera actor to
        // the screen edge: the picker freezes at its last position in that case.
        private Vector2? ProjectWorldTarget() {
            if (_worldRetarget) return null;
            if (_worldFromActionRow && _worldTargetCharacterId != 0) {
                var row = Targeting.FindActionRow(_native, _worldTargetCharacterId);
                if (row != null) return Targeting.ScreenPoint(row, row.width, row.height * .5f);
            }
            var camera = BattleSceneController.inst?.mainCamera;
            if (camera == null) return null;
            Vector3 position;
            if (_worldTargetCharacterId != 0) {
                var actor = _native.Logic?.battle.GetPlayerDataById(_worldTargetCharacterId)?.CharacterInst?.characterAnimator;
                if (actor == null || actor.IsHide() || !WorldTargetAlive(_worldTargetCharacterId)) return null;
                position = actor.transform.position;
            } else if (_worldTargetLand != null) position = _worldTargetLand.transform.position;
            else return null;
            Vector3 screen = camera.WorldToScreenPoint(position);
            if (screen.z <= 0f || float.IsNaN(screen.x) || float.IsNaN(screen.y) ||
                screen.x < 0f || screen.x >= Screen.width || screen.y < 0f || screen.y >= Screen.height) return null;
            // UIBattleInfoPanel uses the raw Screen coordinates (after Y inversion)
            // with GComponent.GlobalToLocal; do not multiply by Stage/Screen ratios.
            return new Vector2(screen.x, Screen.height - screen.y);
        }

        private void UpdateWorldPresentation() {
            Vector2? point = ProjectWorldTarget();
            _worldPanel.FollowTarget(point);
            _worldPanel.UpdateCardUseCount(_native);
            if (_worldAimCard != null || _worldAimSkill != null) { _worldHoverPreview.Hide(); return; }
            if (point.HasValue && _worldPanel.Visible && !_worldWaiting) {
                _worldLine.SetInvalid(false);
                _worldLine.Update(_worldPanel.ConnectionOrigin(point.Value), point.Value);
            } else _worldLine.Hide();
            if (_worldWaiting) { _worldHoverPreview.Hide(); return; }
            UpdateWorldCardHover();
        }

        private void UpdateWorldCardHover() {
            var item = _worldPanel.HoveredCard();
            if (item == null || !_worldSession || !CanWorldAct()) { _worldHoverPreview.Hide(); return; }
            if (_worldRetarget) {
                string name = item._config.NameID.GetLocal(UIStringType.Card);
                if (string.IsNullOrWhiteSpace(name)) name = item._config.Id.ToString();
                _worldHoverPreview.ShowInstruction(name);
                return;
            }
            if (_worldTargetCharacterId != 0 && GetCard(item, out var action, out _) && action != null && action.VailStatus()) {
                var allowed = _native.CardTargets(action);
                var target = _native.Logic?.battle.GetPlayerDataById(_worldTargetCharacterId);
                if (target != null && allowed != null && allowed.Contains(_worldTargetCharacterId)) {
                    string? impact = CardImpactPreview.Build(_native, action, item, target);
                    _worldHoverPreview.Update(_native, _worldTargetCharacterId, item._config.NameID, UIStringType.Card,
                        item._config.Id, showMonsterInfo: false, impactText: impact);
                    return;
                }
            } else if (_worldTargetLand != null && GetLandCard(item, out var landAction, out bool building, out int range) &&
                landAction != null && landAction.VailStatus() && IsLandInRange(_worldTargetLand, range) &&
                (!building || TryGetBuildingIds(_worldTargetLand, out _))) {
                _worldHoverPreview.UpdateLand(_worldTargetLand, item._config.NameID, item._config.Id);
                return;
            }
            _worldHoverPreview.Hide();
        }

        private void TickWorldTargetSelection() {
            BindWorldInput();
            if (_worldPanel.InputCaptured) MarkInputConsume.Consume();
            PollWorldInput();
            if (!_worldSession) return;
            // Keep the connection attached to the target while the picker itself is being
            // moved or resized. The pointer is captured by its title/edge handles, and the
            // game map input remains consumed for the whole interaction.
            if (_worldPanel.InputCaptured) { UpdateWorldPresentation(); return; }
            // Opening a panel consumes the native input for this frame. Do not mistake
            // our own suppression of the stock Buff click for a loss of card permission.
            if (_worldClickFrame == Time.frameCount || MarkInputConsume.IsConsumed()) {
                UpdateWorldPresentation();
                return;
            }
            if (InputService.IsKeyDown(KeyCode.Escape)) {
                DismissWorldTargetSelection(); return;
            }
            if (!WorldInputAvailable() || _native.Logic?.battle.curPlayerId != _native.Self?.player?.Id ||
                _native.Self?.Property?.HP.Value <= 0) { ClearWorldTargetSelection(); return; }
            if (_worldWaiting) {
                UpdateWorldPresentation();
                // Never predict extra card-use counts or clear finished sequence numbers.
                // Resume when the game publishes another card action or a cooldown-reduced
                // skill becomes usable under the current native CARD action.
                if (Time.unscaledTime >= _worldWaitUntil || _native.Logic?.action.playerAction == PlayerActionEnum.MOVE) {
                    LogWorldClick("wait_ended"); ClearWorldTargetSelection(); return;
                }
                bool cardReady = _native.Sn != _worldTargetSn && CanWorldAct();
                bool skillReady = CanUseWorldSkill(0L, out _);
                if (!cardReady && !skillReady) { _worldReadySince = -1f; return; }
                // Give the stock hand renderer and property updates a short stable frame window.
                if (_worldReadySince < 0f) { _worldReadySince = Time.unscaledTime; return; }
                if (Time.unscaledTime - _worldReadySince < .20f) return;
                if (!_worldPanel.Visible) {
                    // 用户在等待期间关闭了窗口：保留请求状态直到新权限确认，再允许重新点选目标。
                    LogWorldClick("next_action_ready_after_dismiss");
                    ClearWorldTargetSelection();
                    return;
                }
                // 窗口仍打开时沿用原来的目标会话，按新 CardSN 和 UsableCards 刷新，允许连续出牌。
                _worldWaiting = false;
                _worldTargetSn = _native.Sn;
                _worldNextRefresh = 0f;
                _worldPanel.SetWaiting(false);
                if (_worldTargetCharacterId != 0 && !WorldTargetAvailable(_worldTargetCharacterId) &&
                    CollectWorldTargetIds(_worldTargetCharacterId, _worldFromActionRow, _worldGroupLandId).Count == 0)
                    SwitchToWorldRetarget();
                LogWorldClick("next_action_ready");
                return;
            }
            if (!CanWorldInputAct() || _native.Sn != _worldTargetSn) { ClearWorldTargetSelection(); return; }
            if (_worldAimCard != null || _worldAimSkill != null) {
                _worldHoverPreview.Hide();
                _worldPanel.FollowTarget(null);
                UpdateWorldRetarget();
                return;
            }
            if (Time.unscaledTime >= _worldNextRefresh) {
                _worldNextRefresh = Time.unscaledTime + .15f;
                if (!_worldRetarget) EnsureCurrentWorldTargetHasAction();
                List<UIHandCard_Button_Card> cards;
                bool skill;
                if (_worldRetarget) {
                    cards = CollectAnyWorldCards(); skill = CanUseWorldSkill(0, out _);
                } else if (_worldTargetCharacterId != 0) {
                    cards = CollectCharacterTargetCards(_worldTargetCharacterId);
                    skill = CanUseWorldSkill(_worldTargetCharacterId, out _);
                } else if (_worldTargetLand != null) {
                    cards = CollectLandTargetCards(_worldTargetLand); skill = false;
                } else { ClearWorldTargetSelection(); return; }
                // A grouped picker may legitimately have no action for the selected actor.
                // Keep its choices visible; never silently select or submit against another actor.
                bool hasChoices = !_worldRetarget && HasAlternativeWorldTargets();
                bool directAvailable = !_worldRetarget && CollectDirectWorldCards(_worldTargetCharacterId).Count != 0;
                if (cards.Count == 0 && !skill && !_worldRetarget && !hasChoices && !directAvailable) {
                    SwitchToWorldRetarget();
                    cards = CollectAnyWorldCards(); skill = CanUseWorldSkill(0, out _);
                }
                if (cards.Count == 0 && !skill && !hasChoices && !directAvailable) { ClearWorldTargetSelection(); return; }
                RefreshWorldPanel(cards, skill);
            }
            if (_worldTargetCharacterId != 0) _targeting.SetWorldCharacterHover(_native, _worldTargetCharacterId, true, highlightActionRow: true);
            else if (_worldTargetLand != null) _targeting.HighlightLand(_worldTargetLand);
            UpdateWorldPresentation();
        }

        // CardAction for these IDs calls RequestUseEffectCard(_Sn) with no target,
        // choice index or land selection. The normal card request remains authoritative.
        private static bool IsDirectEffectCardId(int id) {
            switch (id) {
                case 20002: case 20005: case 20006: case 20009: case 20011:
                case 20014: case 20020: case 20021: case 20023: case 20024:
                case 20026: case 20032: case 21004: case 21005: case 21023: return true;
                default: return false;
            }
        }

        private bool GetDirectWorldCard(UIHandCard_Button_Card item) =>
            TryGetCardAction(item, out var action) && action != null && action.VailStatus() &&
            item._config.CardType == CardType.Effect && !(action is IChoiceEffectCard) &&
            IsDirectEffectCardId(item._config.Id) &&
            (item._config.CardTargetType == CardTargetType.Self || item._config.CardTargetType == CardTargetType.None);

        private List<UIHandCard_Button_Card> CollectDirectWorldCards(long id) {
            var result = new List<UIHandCard_Button_Card>();
            if (id == 0 || id != _native.Self?.player?.Id || !CanWorldAct() || !_cardsEnabled || _cardFault || _native.Cards == null)
                return result;
            foreach (var item in _native.Cards) if (GetDirectWorldCard(item)) result.Add(item);
            return result;
        }

        private List<UIHandCard_Button_Card> CollectCharacterTargetCards(long id) {
            var result = new List<UIHandCard_Button_Card>();
            if (!CanWorldAct() || !_cardsEnabled || _cardFault || !WorldTargetAvailable(id) || _native.Cards == null) return result;
            foreach (var item in _native.Cards) {
                if (!GetCard(item, out var action, out _) || action == null || !action.VailStatus()) continue;
                var allowed = _native.CardTargets(action);
                if (allowed != null && allowed.Contains(id)) result.Add(item);
            }
            return result;
        }

        private List<UIHandCard_Button_Card> CollectLandTargetCards(UnitLand land) {
            var result = new List<UIHandCard_Button_Card>();
            if (!CanWorldAct() || !_cardsEnabled || _cardFault || land == null || _native.Cards == null) return result;
            foreach (var item in _native.Cards) {
                if (GetLandCard(item, out var action, out bool building, out int range) && action != null &&
                    action.VailStatus() && IsLandInRange(land, range) && (!building || TryGetBuildingIds(land, out _))) result.Add(item);
            }
            return result;
        }

        private List<UIHandCard_Button_Card> CollectAnyWorldCards() {
            var result = new List<UIHandCard_Button_Card>();
            if (!CanWorldAct() || !_cardsEnabled || _cardFault || _native.Cards == null) return result;
            foreach (var item in _native.Cards) {
                if (GetCard(item, out var action, out _) && action != null && action.VailStatus()) {
                    var allowed = _native.CardTargets(action);
                    if (allowed != null) foreach (long id in allowed) {
                        if (WorldTargetAvailable(id)) { result.Add(item); break; }
                    }
                } else if (GetLandCard(item, out var landAction, out bool building, out int range) && landAction != null &&
                    landAction.VailStatus() && SimpleSingletonProvider<LandManager>.hasInstance) {
                    foreach (var land in SimpleSingletonProvider<LandManager>.inst.NodeDict.Values) {
                        if (land != null && IsLandInRange(land, range) && (!building || TryGetBuildingIds(land, out _))) {
                            result.Add(item); break;
                        }
                    }
                }
            }
            return result;
        }

        private bool IsLandInRange(UnitLand land, int range) {
            if (!SimpleSingletonProvider<LandManager>.hasInstance) return false;
            if (range < 0) return true;
            var origin = _native.Self?.CharacterInst?.standLand;
            return origin != null && SimpleSingletonProvider<LandManager>.inst.CheckDistance(origin.Id, land.Id, range, 0);
        }

        private string WorldCharacterName(long id) {
            var target = _native.Logic?.battle.GetPlayerDataById(id);
            if (target?.player == null) return id.ToString();
            string name = target.characterType == CharacterType.Hero ? target.player.GetNick() :
                CharacterHandle.GetCharacterName(target.player.characterConfig.Id, target.characterType);
            if (string.IsNullOrWhiteSpace(name)) name = id.ToString();
            return target.characterType == CharacterType.Monster ? name + " (" + target.player.Hero.MonsterIndex + ")" : name;
        }

        private string LandTargetName(UnitLand land) {
            string name = Lang.Format("target_land_name", land.Id);
            try {
                if (StaticConfigure.Land.InfoDict.TryGetValue((int)land.LandType, out var config) && config != null) {
                    string configured = config.NameID.GetLocal(UIStringType.Land);
                    if (!string.IsNullOrWhiteSpace(configured)) name = configured + " (" + land.Id + ")";
                }
            } catch (Exception) { }
            return name;
        }

        // Use the game's occupied tile, not screen-space overlap or collider order.
        // The action row is an explicit single-player selection, independent of the tile.
        private List<long> CollectWorldTargetIds(long id, bool fromActionRow, int? fallbackLand) {
            var result = new List<long>();
            var battle = _native.Logic?.battle;
            if (battle == null) return result;
            var selected = id == 0 ? null : battle.GetPlayerDataById(id);
            bool available = id != 0 && WorldTargetAvailable(id);
            if (fromActionRow) {
                if (available) result.Add(id);
                return result;
            }
            available = available && MapCharacterAllowed(id);
            var animator = selected?.CharacterInst?.characterAnimator;
            bool visible = available && animator != null && !animator.IsHide();
            int? landId = visible ? selected?.CharacterInst?.standLand?.Id ?? fallbackLand : fallbackLand;
            if (landId.HasValue) {
                foreach (var actor in battle.PlayerDatas) {
                    if (actor?.player == null || actor.CharacterInst == null ||
                        !MapCharacterAllowed(actor.player.Id) ||
                        actor.CharacterInst.standLand?.Id != landId.Value) continue;
                    var model = actor.CharacterInst.characterAnimator;
                    if (model == null || model.IsHide()) continue;
                    if (!result.Contains(actor.player.Id)) result.Add(actor.player.Id);
                }
            }
            if (visible && !result.Contains(id)) result.Add(id);
            // Keep a valid selected target even if its model is temporarily hidden and a
            // native card (for example a revival card) still allows it.
            if (available && !result.Contains(id) &&
                WorldTargetHasAction(id)) result.Add(id);
            result.Sort();
            return result;
        }

        private UnitLand? WorldGroupLand() => !_worldFromActionRow && _worldGroupLandId.HasValue &&
            SimpleSingletonProvider<LandManager>.hasInstance
                ? SimpleSingletonProvider<LandManager>.inst.GetLandById(_worldGroupLandId.Value) : null;

        private bool HasAlternativeWorldTargets() {
            var ids = CollectWorldTargetIds(_worldTargetCharacterId, _worldFromActionRow, _worldGroupLandId);
            foreach (long id in ids)
                if (id != _worldTargetCharacterId && WorldTargetHasAction(id)) return true;
            var land = WorldGroupLand();
            return _worldTargetCharacterId != 0 && WorldLandHasAction(land);
        }

        // If the selected target has no remaining action, continue the same picker on
        // another valid target on that tile instead of showing an empty card list or
        // leaving an invalid target selected.
        private bool EnsureCurrentWorldTargetHasAction() {
            if (_worldRetarget) return true;
            if (_worldTargetCharacterId != 0) {
                if (WorldTargetHasAction(_worldTargetCharacterId)) return true;
                if (_worldFromActionRow) return false;
                long replacement = FindValidWorldTarget(
                    CollectWorldTargetIds(_worldTargetCharacterId, false, _worldGroupLandId), _worldTargetCharacterId);
                if (replacement != 0) {
                    _worldTargetCharacterId = replacement; _worldTargetLand = null;
                    return true;
                }
                var land = WorldGroupLand();
                if (WorldLandHasAction(land)) {
                    _worldTargetCharacterId = 0; _worldTargetLand = land;
                    return true;
                }
                return false;
            }
            if (_worldTargetLand != null && WorldLandHasAction(_worldTargetLand)) return true;
            if (_worldFromActionRow) return false;
            long target = FindValidWorldTarget(
                CollectWorldTargetIds(0, false, _worldGroupLandId), 0);
            if (target != 0) {
                _worldTargetCharacterId = target; _worldTargetLand = null;
                return true;
            }
            var fallbackLand = _worldTargetLand ?? WorldGroupLand();
            if (WorldLandHasAction(fallbackLand)) { _worldTargetLand = fallbackLand; return true; }
            return false;
        }

        private List<WorldTargetOption> BuildWorldTargetOptions() {
            var options = new List<WorldTargetOption>();
            if (_worldRetarget) return options;
            foreach (long id in CollectWorldTargetIds(_worldTargetCharacterId, _worldFromActionRow, _worldGroupLandId)) {
                if (!WorldTargetHasAction(id)) continue;
                var actor = _native.Logic?.battle.GetPlayerDataById(id);
                if (actor?.player == null) continue;
                options.Add(new WorldTargetOption(id, WorldCharacterName(id), actor.player.standingPainting?.ProfilePhoto,
                    actor.characterType == CharacterType.Monster, actor.Property.HP.Value, actor.Property.maxHP));
            }
            var land = WorldGroupLand();
            if (options.Count != 0 && WorldLandHasAction(land))
                options.Add(new WorldTargetOption(0, LandTargetName(land!), null, false, 0, 0));
            return options;
        }

        private void OnWorldTargetOptionSelected(long id) {
            try {
                if (!_worldSession || _worldWaiting || _worldRetarget || id == _worldTargetCharacterId ||
                    !_native.Refresh() || !CanWorldInputAct() || _native.Sn != _worldTargetSn) return;
                var land = id == 0 ? WorldGroupLand() : null;
                if (id == 0 ? !WorldLandHasAction(land) :
                    !CollectWorldTargetIds(_worldTargetCharacterId, _worldFromActionRow, _worldGroupLandId).Contains(id) ||
                    !WorldTargetHasAction(id)) return;
                ClearWorldRetargetAim(); _targeting.Clear(); _preview.Hide(); _worldHoverPreview.Hide();
                _worldTargetCharacterId = id;
                _worldTargetLand = land;
                _worldNextRefresh = 0f;
                RefreshWorldPanel(land != null ? CollectLandTargetCards(land) : CollectCharacterTargetCards(id),
                    id != 0 && CanUseWorldSkill(id, out _));
                UpdateWorldPresentation();
            } catch (Exception ex) { FailWorldTargetSelection(ex); }
        }

        private void RefreshWorldPanel(List<UIHandCard_Button_Card> cards, bool showSkill) {
            string? targetName = _worldRetarget ? null :
                (_worldTargetCharacterId != 0 ? WorldCharacterName(_worldTargetCharacterId) : LandTargetName(_worldTargetLand!));
            if (!_worldFromActionRow && _worldTargetCharacterId != 0) {
                var character = _native.Logic?.battle.GetPlayerDataById(_worldTargetCharacterId)?.CharacterInst;
                if (character != null && character.characterAnimator != null && !character.characterAnimator.IsHide() && character.standLand != null)
                    _worldGroupLandId = character.standLand.Id;
            }
            var options = BuildWorldTargetOptions();
            var directCards = _worldRetarget ? new List<UIHandCard_Button_Card>() : CollectDirectWorldCards(_worldTargetCharacterId);
            long cardOrderKey = _worldRetarget ? -1L : _worldTargetCharacterId;
            if (!_worldPanel.Show(_native, targetName, cards, directCards, showSkill, OnWorldTargetCardSelected,
                UseWorldTargetSkill, DismissWorldTargetSelection, _worldTargetAnchor, options,
                _worldTargetCharacterId, OnWorldTargetOptionSelected, cardOrderKey))
                throw new InvalidOperationException(Lang.Get("error_world_selection_create"));
            if (_worldTargetCharacterId != 0) _targeting.SetWorldCharacterHover(_native, _worldTargetCharacterId, true, highlightActionRow: true);
            else if (_worldTargetLand != null) _targeting.HighlightLand(_worldTargetLand);
        }

        private void OnWorldTargetCardSelected(UIHandCard_Button_Card item) {
            try {
                if (!_worldSession || _worldWaiting || item == null || item.isDisposed || item.CardData == null || item.IsRelease ||
                    !_native.Refresh() || !CanWorldAct() || _native.Sn != _worldTargetSn) return;
                if (_worldRetarget) {
                    if (CollectAnyWorldCards().Contains(item)) StartWorldRetarget(item, null);
                    return;
                }
                if (_worldTargetCharacterId != 0 && _worldTargetCharacterId == _native.Self?.player?.Id && GetDirectWorldCard(item)) {
                    UseWorldTargetCard(item, _worldTargetCharacterId, null, null, direct: true); return;
                }
                if (_worldTargetCharacterId != 0 && GetCard(item, out var action, out _) && action != null && action.VailStatus()) {
                    var allowed = _native.CardTargets(action);
                    if (WorldTargetAvailable(_worldTargetCharacterId) && allowed != null && allowed.Contains(_worldTargetCharacterId)) {
                        UseWorldTargetCard(item, _worldTargetCharacterId, null, null); return;
                    }
                } else if (_worldTargetLand != null && GetLandCard(item, out var landAction, out bool building, out int range) &&
                    landAction != null && landAction.VailStatus() && IsLandInRange(_worldTargetLand, range)) {
                    List<int>? ids = null;
                    if (!building || TryGetBuildingIds(_worldTargetLand, out ids)) { UseWorldTargetCard(item, 0, _worldTargetLand, ids); return; }
                }
                _worldNextRefresh = 0f;
            } catch (Exception ex) { FailWorldTargetSelection(ex); }
        }

        private void SwitchToWorldRetarget() {
            _worldRetarget = true; _worldTargetCharacterId = 0; _worldTargetLand = null;
            _worldFromActionRow = false; _worldGroupLandId = null;
            _worldPanel.SetTitle(Lang.Get("target_action_reselect"));
            ClearWorldRetargetAim(); _targeting.Clear(); _preview.Hide(); _worldHoverPreview.Hide();
        }

        private void StartWorldRetarget(UIHandCard_Button_Card? item, Skill? skill) {
            ClearWorldRetargetAim(); _worldHoverPreview.Hide();
            _worldPanel.SetTitle(skill != null ? Lang.Get("target_action_skill_aim") : Lang.Get("target_action_reselect"));
            _worldAimCard = item; _worldAimGuid = item?.CardData?.Guid ?? 0;
            _worldAimSkill = skill; _worldAimFrame = Time.frameCount;
            UpdateWorldRetarget();
        }

        private void UpdateWorldRetarget() {
            var card = _worldAimCard;
            if (_worldPanel.ContainsPointer) {
                _targeting.Clear(); _preview.Hide(); _worldLine.SetInvalid(false);
                var origin = _worldPanel.GetAimOrigin(card);
                if (origin != null) _worldLine.Update(origin);
                return;
            }
            if (card != null) {
                if (card.isDisposed || card.CardData == null || card.CardData.Guid != _worldAimGuid) { ClearWorldRetargetAim(); return; }
                if (GetCard(card, out var action, out var kind) && action != null && action.VailStatus()) {
                    var allowed = _native.CardTargets(action);
                    if (allowed == null || allowed.Count == 0) { ClearWorldRetargetAim(); return; }
                    var hit = _targeting.DetectPanelTarget(_native, kind, allowed, true);
                    _worldLine.SetInvalid(hit.Id != 0 && !hit.Valid);
                    if (hit.Id != 0) {
                        var target = _native.Logic?.battle.GetPlayerDataById(hit.Id);
                        string? impact = hit.Valid && target != null ? CardImpactPreview.Build(_native, action, card, target) : null;
                        _preview.Update(_native, hit.Id, card._config.NameID, UIStringType.Card, card._config.Id,
                            unavailable: !hit.Valid, impactText: impact);
                    }
                    else _preview.Hide();
                } else if (GetLandCard(card, out var landAction, out bool building, out int range) && landAction != null && landAction.VailStatus()) {
                    var land = _targeting.DetectPanelLand(_native, range, building, true, out bool valid);
                    _worldLine.SetInvalid(land != null && !valid);
                    if (land != null) _preview.UpdateLand(land, card._config.NameID, card._config.Id, unavailable: !valid);
                    else _preview.Hide();
                } else { ClearWorldRetargetAim(); return; }
                _worldLine.Update(_worldPanel.GetAimOrigin(card) ?? card);
            } else if (_worldAimSkill != null && CanUseWorldSkill(0, out var current) && ReferenceEquals(current, _worldAimSkill)) {
                var allowed = _native.SkillTargets(current!);
                if (allowed == null) { ClearWorldRetargetAim(); return; }
                var hit = _targeting.DetectPanelTarget(_native, _rules.Skills[current!.skillId].Kind, allowed, true);
                _worldLine.SetInvalid(hit.Id != 0 && !hit.Valid);
                if (hit.Id != 0) _preview.Update(_native, hit.Id, current.skillConfig.NameID, UIStringType.Skill, current.skillId, unavailable: !hit.Valid);
                else _preview.Hide();
                _worldLine.Update(_worldPanel.GetAimOrigin(null) ?? _native.View!.com_Skill.btn_Skill);
            } else ClearWorldRetargetAim();
        }

        private bool FinishWorldRetarget() {
            var card = _worldAimCard;
            if (card != null && card.CardData != null && card.CardData.Guid == _worldAimGuid) {
                if (GetCard(card, out var action, out var kind) && action != null && action.VailStatus()) {
                    var allowed = _native.CardTargets(action);
                    var hit = _targeting.DetectPanelTarget(_native, kind, allowed, false);
                    if (hit.Valid && WorldTargetAvailable(hit.Id)) { UseWorldTargetCard(card, hit.Id, null, null); return true; }
                    if (hit.Id != 0) return false;
                } else if (GetLandCard(card, out var landAction, out bool building, out int range) && landAction != null && landAction.VailStatus()) {
                    var land = _targeting.DetectPanelLand(_native, range, building, false, out bool valid);
                    List<int>? ids = null;
                    if (land != null && valid && (!building || TryGetBuildingIds(land, out ids))) { UseWorldTargetCard(card, 0, land, ids); return true; }
                    if (land != null) return false;
                }
            } else if (_worldAimSkill != null && CanUseWorldSkill(0, out var current) && ReferenceEquals(current, _worldAimSkill)) {
                var hit = _targeting.DetectPanelTarget(_native, _rules.Skills[current!.skillId].Kind, _native.SkillTargets(current), false);
                if (hit.Valid && CanUseWorldSkill(hit.Id, out _)) { SendWorldSkill(current, hit.Id); return true; }
                if (hit.Id != 0) return false;
            }
            ClearWorldTargetSelection(); return false;
        }

        private void ClearWorldRetargetAim() {
            bool owned = _worldAimCard != null || _worldAimSkill != null;
            _worldAimCard = null; _worldAimSkill = null; _worldAimGuid = 0; _worldAimFrame = -1;
            _worldLine.Hide();
            if (owned) { _targeting.Clear(); _preview.Hide(); }
        }

        private void BeginWorldWait(long sn, long id, UnitLand? land) {
            bool newTarget = id != _worldTargetCharacterId || _worldRetarget;
            ClearWorldRetargetAim();
            if (newTarget) {
                _worldFromActionRow = false;
                _worldGroupLandId = land?.Id ?? (id == 0 ? null : _native.Logic?.battle.GetPlayerDataById(id)?.CharacterInst?.standLand?.Id);
            }
            _worldTargetCharacterId = id; _worldTargetLand = land; _worldRetarget = false;
            _worldTargetSn = sn; _worldWaiting = true; _worldWaitUntil = Time.unscaledTime + WorldWaitTimeout; _worldReadySince = -1f;
            _worldPanel.SetWaiting(true); _targeting.Clear(); _preview.Hide(); _worldHoverPreview.Hide();
        }

        private void UseWorldTargetCard(UIHandCard_Button_Card item, long targetId, UnitLand? land, List<int>? buildingIds, bool direct = false) {
            if (item.CardData == null || !CanWorldAct() || _native.Cards == null || !_native.Cards.Contains(item) ||
                (targetId == 0 && land == null)) return;
            long sn = _native.Sn;
            int guid = item.CardData.Guid;
            int cardId = item._config.Id;
            var requestRoomId = _roomId; var requestRoomTime = _roomTime;
            bool sendStarted = false;
            try {
                item.CardScope(false); _native.CloseCardPreview(); StopHandCardMotion(item);
                BeginWorldWait(sn, targetId, land);
                _attempted = sn;
                MarkInputConsume.Consume();
                if (_native.View != null) _native.View.launchHotZone.selectedIndex = 0;
                _native.Forbid();
                _native.Self!.cardContainer.PreUseCardGuid = guid;
                item.com_Card.visible = false;
                _native.MoveUsedCard(item);
                sendStarted = true;
                RPCAsyncResult result;
                if (direct) result = _native.Logic!.card.RequestUseEffectCardC2S(sn, cardId);
                else if (land != null) result = _native.Logic!.card.RequestUseEffectCardC2S(sn, cardId, null, new List<int> { land.Id }, 0, buildingIds);
                else result = _native.Logic!.card.RequestUseEffectCardC2S(sn, cardId, new List<long> { targetId });
                _worldPanel.UpdateCardUseCount(_native);
                // The displayed count is cosmetic. Only acknowledge the specific request;
                // the next native hand refresh is always authoritative.
                void OnFinished(RPCAsyncResult reply) {
                    try {
                        if (!_disposed && reply.errId == 0 && _worldSession && _worldWaiting && _worldTargetSn == sn &&
                            _roomId == requestRoomId && _roomTime == requestRoomTime)
                            _worldPanel.AcknowledgeUsedCard(guid);
                    } catch (Exception ex) { SdkLog.Warn("DirectTargetCast", ex.Message); }
                }
                // Only a finished server reply counts; an already-cleared RPC can also
                // have keepWaiting=false and the default errId=0 after a failed send.
                if (result != null && result.keepWaiting) result.OnFinished.AddOnce(OnFinished);
            } catch (Exception ex) {
                if (!sendStarted) {
                    try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                    if (!item.isDisposed) item.com_Card.visible = true;
                }
                SdkLog.Warn("DirectTargetCast", Lang.Get("log_world_card_failed") + ex.Message);
                ClearWorldTargetSelection();
            }
        }

        private bool KeepWaitingWithoutHand() {
            if (!_worldSession || !_worldWaiting || Time.unscaledTime >= _worldWaitUntil ||
                !SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance ||
                SimpleSingletonProvider<Core.Scene.SceneManager>.inst.currentType?.Value != Core.Scene.SceneType.Battle ||
                !SimpleSingletonProvider<GameLogicManager>.hasInstance) return false;
            var logic = SimpleSingletonProvider<GameLogicManager>.inst;
            var room = logic.room?.curRoomInfo;
            var self = logic.battle?.GetSelfPlayerData();
            return room != null && room.Id == _roomId && room.CreateTime == _roomTime &&
                logic.room.roomController.roomStateType == RoomStateType.RUNNING && self?.player != null &&
                logic.account != null && self.player.Id == logic.account.GetPlayerID() &&
                logic.battle.curPlayerId == self.player.Id && self.Property.HP.Value > 0 &&
                logic.action?.playerAction != PlayerActionEnum.MOVE;
        }

        // 关闭等待中的面板只隐藏界面，保留服务器确认状态；新一轮出牌权限到达后再清理旧会话。
        private void DismissWorldTargetSelection() {
            if (!_worldWaiting) { ClearWorldTargetSelection(); return; }
            _worldPanel.Hide();
            _worldHoverPreview.Hide();
            _worldLine.Hide();
            ClearWorldRetargetAim();
            _targeting.Clear();
            _preview.Hide();
            ClearBuildingPreview();
            LogWorldClick("waiting_panel_dismissed");
        }

        private void ClearWorldTargetSelection() {
            bool owned = _worldSession;
            _worldSession = false; _worldWaiting = false; _worldRetarget = false;
            _worldTargetCharacterId = 0; _worldTargetLand = null; _worldTargetSn = 0;
            _worldFromActionRow = false; _worldGroupLandId = null;
            _worldNextRefresh = 0f; _worldReadySince = -1f; _worldTargetAnchor = Vector2.zero;
            ClearWorldRetargetAim();
            _worldPanel.Hide(); _worldHoverPreview.Hide();
            _worldPanel.ResetCardLayout();
            if (owned) { _targeting.Clear(); _preview.Hide(); ClearBuildingPreview(); }
        }
    }
}
