using System;
using System.Collections.Generic;
using System.Reflection;
using Core;
using Core.Mark;
using Core.Unit;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Inputs;
using FairyGUI;
using GameLogic;
using Google.Protobuf.Collections;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed partial class AimService {
        private readonly List<UIHandCard_Button_Card> _boundCards = new List<UIHandCard_Button_Card>();
        private readonly SkillAimLine _cardLine = new SkillAimLine();
        private UIHandCard_Button_Card? _dragCard, _lockedCard;
        private UIHandCardPanel? _dragView;
        private long _dragSn;
        private int _dragGuid;
        private Vector2 _dragOrigin;
        private Rect _handBounds;
        private bool _dragHasHandBounds, _dragVisualStarted;
        private Card_Building? _buildingPreviewCard;
        private LandBuilding? _buildingPreviewLand;
        private LandBuilding? _shownBuildingPreview;
        private bool _buildingPreviewLoading;
        private int _buildingPreviewGeneration;
        private UIHandCard_Button_Card? _handAimCard;
        private Card? _handAimAction;
        private TargetKind _handAimKind;
        private long _handAimSn;
        private int _handAimGuid;
        private bool _handAimBuilding;
        private int _handAimLandRange = -1;
        private bool _handAimTouchBound;
        private int _handAimStartFrame = -1;
        private int _lastDragEndFrame = -1;
        private static readonly FieldInfo? HandSlotPosition = typeof(UIHandCard_Button_Card).GetField(
            "CustomPosition", BindingFlags.Instance | BindingFlags.NonPublic);
        private long _worldTargetMonsterId;
        private UnitLand? _worldTargetLand;
        private long _worldTargetSn;
        private Vector2 _worldTargetAnchor;

        private bool TryGetCardAction(UIHandCard_Button_Card item, out Card? action, bool requireUsable = true) {
            action = null;
            if (item == null || item.isDisposed || item.CardData == null || item.IsRelease || _native.Cards == null || !_native.Cards.Contains(item) ||
                !_native.CanAct(_attempted, allowCardPreview: true) ||
                (requireUsable && (_native.Logic!.action.UsableCards == null || !_native.Logic.action.UsableCards.Contains(item._config.Id))) ||
                !_native.Logic!.card.cardActions.TryGetValue(item._config.Id, out action)) return false;
            return action != null && action.GetType().Name == "Card_" + item._config.Id;
        }

        private bool GetCard(UIHandCard_Button_Card item, out Card? action, out TargetKind kind, bool requireUsable = true) {
            action = null; kind = TargetKind.Player;
            if (!TryGetCardAction(item, out action, requireUsable)) return false;

            var config = item._config;
            if (config.CardType != CardType.Effect || config.CardTargetType != CardTargetType.Target) {
                action = null; return false;
            }
            // 20007 may require two players in PvP; never reduce it to one target.
            if (config.Id == 20007 && _native.Room!.IsPVP() && !_native.Room.IsCampaign()) {
                action = null; return false;
            }
            // 21018/21019 have normal single-target CardAction when present as actual hand cards.
            // Never intercept an outer choice card or any other choice-effect implementation.
            if (action is IChoiceEffectCard && config.Id != 21018 && config.Id != 21019) {
                action = null; return false;
            }

            // Card.GetTargetPlayers uses these same two flags to include/exclude Hero and Monster.
            // The native candidate list remains authoritative for team, life and range checks.
            bool includesPlayers = config.IsContainPlayer;
            bool includesMonsters = config.IsContainMonster;
            if (!includesPlayers && !includesMonsters) { action = null; return false; }
            kind = includesPlayers && includesMonsters ? TargetKind.Enemy :
                includesMonsters ? TargetKind.Monster : TargetKind.Player;
            return true;
        }

        private bool GetLandCard(UIHandCard_Button_Card item, out Card? action, out bool building, out int range, bool requireUsable = true) {
            action = null; building = false; range = -1;
            if (!TryGetCardAction(item, out action, requireUsable)) return false;

            var config = item._config;
            building = config.CardType == CardType.Build && action is Card_Building;
            bool effectLand = config.CardType == CardType.Effect &&
                config.CardTargetType == CardTargetType.Land && !(action is Card_Building);
            if (!building && !effectLand) { action = null; return false; }
            if (action is IChoiceEffectCard) { action = null; building = false; return false; }

            // Two current land effects ask for more than one tile; keep their native multi-select flow.
            if (!building && !IsSingleLandTarget(item)) { action = null; return false; }
            // Card_Building always selects one empty building slot and has no distance limit.
            if (building) return true;

            // Current ordinary land-effect cards use Params[0] as their range and select one tile.
            // Their CardAddDistance bonus matches the original CardAction implementation.
            var selfProperty = _native.Self?.Property;
            if (config.Params.Count < 1 || selfProperty == null) {
                action = null; return false;
            }
            range = config.Params[0] + selfProperty.CardAddDistance.Value;
            return true;
        }

        private static bool IsSingleLandTarget(UIHandCard_Button_Card item) {
            var config = item._config;
            if ((config.Id == 20004 || config.Id == 20018) && config.Params.Count > 1)
                return config.Params[1] == 1;
            return true;
        }

        private void TickCards() {
            // CardPool.SetDragEvent replaces all listeners on refresh. Reapply both capture and
            // post-native callbacks; Add/AddCapture deduplicate in this game's EventBridge.
            for (int i = _boundCards.Count - 1; i >= 0; i--) {
                var item = _boundCards[i];
                if (item.isDisposed || !_native.Cards!.Contains(item)) { Unbind(item); _boundCards.RemoveAt(i); }
            }
            foreach (var item in _native.Cards!) {
                if (item.isDisposed) continue;
                item.onDragStart.AddCapture(OnCardStart);
                item.onDragStart.Add(OnCardStarted);
                item.onDragMove.Add(OnCardMove);
                item.onDragEnd.AddCapture(OnCardEnd);
                item.onClick.AddCapture(OnHandCardClick);
                if (!_boundCards.Contains(item)) _boundCards.Add(item);
            }
            if (!_worldClickBound) {
                Stage.inst.onTouchEnd.AddCapture(OnWorldTargetTouchEnd);
                _worldClickBound = true;
            }
            if (_handAimCard != null) { UpdateHandCardClickAim(); return; }
            var dragged = _dragCard;
            if (dragged == null) return;
            if (!ReferenceEquals(GObject.draggingObject, dragged)) { CancelCardAim(); return; }
            UpdateCardAim(dragged);
        }

        private void OnHandCardClick(EventContext e) {
            if (!_cardsEnabled || _cardFault || _disposed || !(e.sender is UIHandCard_Button_Card item) ||
                _dragCard != null || GObject.draggingObject != null || Time.frameCount <= _lastDragEndFrame + 1) return;
            try {
                if (_handAimCard != null) {
                    if (ReferenceEquals(_handAimCard, item)) { ClearHandCardAim(); return; }
                    ClearHandCardAim();
                }
                if (!_native.Refresh()) return;
                Card? action;
                TargetKind kind = TargetKind.Player;
                bool buildingAim = false;
                int landRange = -1;
                if (!GetCard(item, out action, out kind) || action == null) {
                    // Building cards use the same click-to-aim interaction as player/monster
                    // effects, but their target is an empty building slot rather than a player.
                    if (!GetLandCard(item, out action, out buildingAim, out landRange) ||
                        !buildingAim || !(action is Card_Building)) return;
                }
                e.StopPropagation();
                ClearWorldTargetSelection();
                ClearSkillAim();
                StartHandCardAim(item, action!, kind, buildingAim, landRange);
            } catch (Exception ex) { FailCard(ex); }
        }

        private void StartHandCardAim(UIHandCard_Button_Card item, Card action, TargetKind kind,
            bool buildingAim = false, int landRange = -1) {
            if (item == null || item.isDisposed || item.CardData == null) return;
            _handAimCard = item;
            _handAimAction = action;
            _handAimKind = kind;
            _handAimBuilding = buildingAim;
            _handAimLandRange = landRange;
            _handAimSn = _native.Sn;
            _handAimGuid = item.CardData.Guid;
            // UpdateCardList calls RendererCard/ZoomOutCard before assigning the new
            // CustomPosition. A pooled card can therefore still have an XY tween to
            // an old/default slot. Settle only the selected card at its current native
            // slot, rather than stacking another hover tween on top of it.
            if (!SettleHandCard(item)) item.CardScope(false);
            _native.CloseCardPreview();
            _handAimStartFrame = Time.frameCount;
            Stage.inst.onTouchEnd.AddCapture(OnHandCardAimTouchEnd);
            _handAimTouchBound = true;
            UpdateHandCardClickAim();
        }

        private static void StopHandCardMotion(UIHandCard_Button_Card item) {
            GTween.Kill(item, TweenPropType.XY, false);
            GTween.Kill(item, TweenPropType.Rotation, false);
        }

        private static bool SettleHandCard(UIHandCard_Button_Card item) {
            // Optional private field: if the game changes it, leave the normal hover
            // animation alone. Never move a recycled or still-unlaid-out card to (0,0).
            Vector2 slot;
            try {
                if (item.IsRelease || item.parent == null || !item.onStage ||
                    !(HandSlotPosition?.GetValue(item) is Vector2 position) ||
                    float.IsNaN(position.x) || float.IsNaN(position.y) ||
                    float.IsInfinity(position.x) || float.IsInfinity(position.y) ||
                    position.sqrMagnitude < 1f || position.y <= 0f) return false;
                slot = position;
            } catch (Exception) { return false; }
            StopHandCardMotion(item);
            item.ZoomOutCard(); // Restore the stock scale/rotation, scope and card info.
            // ZoomOutCard creates two more tweens. Apply their final pose immediately;
            // a click-to-aim operation should not send the card flying across the screen.
            StopHandCardMotion(item);
            item.SetXY(slot.x, slot.y);
            item.rotation = item.CustomRotation;
            // PlayTransition normally releases this hover lock in its completion
            // callback. We have completed the native layout pose in its place.
            item.onRollOver.Release();
            item.InvalidateBatchingState();
            return true;
        }

        private bool IsSameHandCardAction() {
            var item = _handAimCard;
            return item != null && !item.isDisposed && !item.IsRelease && item.CardData != null &&
                item.CardData.Guid == _handAimGuid && _native.View != null && _native.Sn == _handAimSn &&
                _native.Cards != null && _native.Cards.Contains(item) &&
                _native.Logic?.action.playerAction == PlayerActionEnum.CARD && _native.Room != null &&
                !_native.Room._finishSn.Contains(_handAimSn);
        }

        private void UpdateHandCardClickAim() {
            var item = _handAimCard;
            var action = _handAimAction;
            if (item == null || action == null) return;
            if (InputService.IsKeyDown(KeyCode.Escape) || InputService.IsMouseButtonPressed(1)) {
                ClearHandCardAim();
                return;
            }
            if (!_native.Refresh() || !IsSameHandCardAction() || !_native.CanAct(_attempted, allowCardPreview: true)) {
                ClearHandCardAim();
                return;
            }
            var usable = _native.Logic?.action.UsableCards;
            if (usable == null || !usable.Contains(item._config.Id) || !action.VailStatus()) {
                ClearHandCardAim();
                return;
            }
            _native.CloseCardPreview();
            _cardLine.Update(item);
            if (_handAimBuilding) {
                var land = _targeting.DetectPanelLand(_native, _handAimLandRange, true, true, out bool landValid);
                _cardLine.SetInvalid(land != null && !landValid);
                if (land == null) {
                    ClearBuildingPreview();
                    _preview.ShowInstruction(LandAimPrompt(true));
                } else {
                    UpdateBuildingPreview(landValid ? action as Card_Building : null, landValid ? land : null);
                    _preview.UpdateLand(land, item._config.NameID, item._config.Id, unavailable: !landValid);
                }
                return;
            }
            var allowed = _native.CardTargets(action);
            if (allowed == null) {
                _preview.ShowInstruction(CardAimPrompt(_handAimKind));
                _cardLine.SetInvalid(false);
                _targeting.Clear();
                return;
            }
            var hit = _targeting.DetectPanelTarget(_native, _handAimKind, allowed, true);
            _cardLine.SetInvalid(hit.Id != 0 && !hit.Valid);
            if (hit.Id == 0) {
                _preview.ShowInstruction(CardAimPrompt(_handAimKind));
                return;
            }
            string? impactText = null;
            if (hit.Valid) {
                var targetData = _native.Logic?.battle.GetPlayerDataById(hit.Id);
                if (targetData != null) impactText = CardImpactPreview.Build(_native, action, item, targetData);
            }
            _preview.Update(_native, hit.Id, item._config.NameID, UIStringType.Card, item._config.Id,
                showMonsterInfo: false, unavailable: !hit.Valid, impactText: impactText);
        }

        private void OnHandCardAimTouchEnd(EventContext e) {
            if (_handAimCard == null || e.inputEvent == null || e.inputEvent.button != 0 ||
                Time.frameCount <= _handAimStartFrame) return;
            if (_worldPanel.ContainsPointer) return;
            try {
                Stage.inst.CancelClick(e.inputEvent.touchId);
                FinishHandCardAim();
            } catch (Exception ex) { FailCard(ex); }
        }

        private void FinishHandCardAim() {
            var item = _handAimCard;
            var action = _handAimAction;
            if (item == null || action == null) return;
            if (!_native.Refresh() || !IsSameHandCardAction() || !_native.CanAct(_attempted, allowCardPreview: true)) {
                ClearHandCardAim();
                return;
            }
            if (_handAimBuilding) {
                var land = _targeting.DetectPanelLand(_native, _handAimLandRange, true, true, out bool landValid);
                if (land == null) { ClearHandCardAim(); return; }
                if (!landValid || !TryGetBuildingIds(land, out var buildingIds)) {
                    UpdateHandCardClickAim();
                    return;
                }
                UseHandBuildingClickTarget(land, buildingIds!);
                return;
            }
            var allowed = _native.CardTargets(action);
            if (allowed == null) { ClearHandCardAim(); return; }
            var hit = _targeting.DetectPanelTarget(_native, _handAimKind, allowed, true);
            if (hit.Id == 0) { ClearHandCardAim(); return; }
            if (!hit.Valid) {
                UpdateHandCardClickAim();
                return;
            }
            UseHandCardClickTarget(hit.Id);
        }

        private void UseHandBuildingClickTarget(UnitLand land, List<int> buildingIds) {
            var item = _handAimCard;
            if (item == null || item.CardData == null || !_native.Refresh() || !IsSameHandCardAction()) {
                ClearHandCardAim();
                return;
            }
            long sn = _handAimSn;
            int guid = _handAimGuid;
            int cardId = item._config.Id;
            bool moved = false;
            try {
                item.CardScope(false);
                StopHandCardMotion(item);
                ClearHandCardAim(restoreCard: false);
                ClearBuildingPreview();
                _attempted = sn;
                MarkInputConsume.Consume();
                if (_native.View != null) _native.View.launchHotZone.selectedIndex = 0;
                _native.Forbid();
                _native.Self!.cardContainer.PreUseCardGuid = guid;
                item.com_Card.visible = false;
                _native.MoveUsedCard(item);
                moved = true;
                _native.Logic!.card.RequestUseEffectCardC2S(sn, cardId, null,
                    new List<int> { land.Id }, 0, buildingIds);
            } catch (Exception ex) {
                try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                if (!moved && item != null && !item.isDisposed) item.com_Card.visible = true;
                SdkLog.Warn("DirectTargetCast", Lang.Get("log_building_click_failed") + ex.Message);
                ClearHandCardAim(restoreCard: !moved);
            }
        }

        private void UseHandCardClickTarget(long targetId) {
            var item = _handAimCard;
            if (item == null || item.CardData == null || !_native.Refresh() || !IsSameHandCardAction()) {
                ClearHandCardAim();
                return;
            }
            long sn = _handAimSn;
            int guid = _handAimGuid;
            int cardId = item._config.Id;
            TargetKind kind = _handAimKind;
            bool moved = false;
            try {
                item.CardScope(false);
                StopHandCardMotion(item);
                ClearHandCardAim(restoreCard: false);
                _attempted = sn;
                MarkInputConsume.Consume();
                if (_native.View != null) _native.View.launchHotZone.selectedIndex = 0;
                _native.Forbid();
                _native.Self!.cardContainer.PreUseCardGuid = guid;
                item.com_Card.visible = false;
                _native.MoveUsedCard(item);
                moved = true;
                _native.Logic!.card.RequestUseEffectCardC2S(sn, cardId, new List<long> { targetId });
                if (kind == TargetKind.Player) _native.Logic.action.playerAction = PlayerActionEnum.NONE;
            } catch (Exception ex) {
                try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                if (!moved && item != null && !item.isDisposed) item.com_Card.visible = true;
                SdkLog.Warn("DirectTargetCast", Lang.Get("log_card_click_failed") + ex.Message);
                ClearHandCardAim(restoreCard: !moved);
            }
        }

        private void ClearHandCardAim(bool restoreCard = true) {
            var item = _handAimCard;
            int guid = _handAimGuid;
            bool ownedAim = item != null || _handAimTouchBound;
            _handAimCard = null; _handAimAction = null; _handAimSn = 0; _handAimGuid = 0; _handAimStartFrame = -1;
            _handAimBuilding = false; _handAimLandRange = -1;
            if (_handAimTouchBound) {
                Stage.inst.onTouchEnd.RemoveCapture(OnHandCardAimTouchEnd);
                _handAimTouchBound = false;
            }
            if (!ownedAim) return;
            _cardLine.Hide();
            _targeting.Clear();
            _preview.Hide();
            ClearBuildingPreview();
            if (restoreCard && item != null && !item.isDisposed && !item.IsRelease &&
                item.CardData != null && item.CardData.Guid == guid && item.onStage) {
                // No extra ZoomOutCard on cancel: native roll-out already restores it.
                try { item.CardScope(false); } catch (Exception) { }
            }
        }

        private static string CardAimPrompt(TargetKind kind) {
            if (kind == TargetKind.Player)
                return Lang.Get("card_aim_player");
            if (kind == TargetKind.Monster)
                return Lang.Get("card_aim_monster");
            return Lang.Get("card_aim_enemy");
        }

        private static string LandAimPrompt(bool building) => building
            ? Lang.Get("card_aim_building")
            : Lang.Get("card_aim_land");

        private void OnCardStart(EventContext e) {
            if (!_cardsEnabled || _cardFault || _disposed || !(e.sender is UIHandCard_Button_Card item)) return;
            try {
                CancelCardAim(); ClearHandCardAim(); ClearSkillAim(); ClearWorldTargetSelection();
                if (!_native.Refresh()) return;
                if (!GetCard(item, out _, out _) && !GetLandCard(item, out _, out _, out _)) return;
                _dragCard = item; _dragView = _native.View; _dragSn = _native.Sn;
                _dragGuid = item.CardData.Guid; _dragOrigin = item.xy;
                CaptureHandBounds();
            } catch (Exception ex) { FailCard(ex); }
        }
        private void OnCardStarted(EventContext e) {
            if (!(e.sender is UIHandCard_Button_Card item) || !ReferenceEquals(item, _dragCard) || _dragView == null) return;
            try {
                // Native callback has just opened the hot zone. Immediately turn it off, even
                // before the first frame of actual drag motion. The arrow remains the original effect.
                _cardVisual.Begin(_dragView, item);
                _dragVisualStarted = true;
                if (_monsterPreselectEnabled && IsMonsterPreviewCard(item)) {
                    // The native monster pre-selection list is independently configurable.
                    // Its rows remain exact targets; map targeting is controlled separately.
                    if (!UIManager.inst.battlePreMonster.isShowing) item.CardScope(true);
                } else {
                    item.CardScope(false);
                    _native.CloseCardPreview();
                }
            } catch (Exception ex) { FailCard(ex); }
        }
        private void OnCardMove(EventContext e) {
            if (!(e.sender is UIHandCard_Button_Card item) || !ReferenceEquals(item, _dragCard)) return;
            try {
                if (_native.Refresh()) UpdateCardAim(item);
                else HideCardTarget();
            } catch (Exception ex) { FailCard(ex); }
        }
        private void UpdateCardAim(UIHandCard_Button_Card item) {
            if (!_dragVisualStarted) return;
            _cardVisual.KeepHidden();
            if (!IsSameCardAction(item)) { HideCardTarget(); return; }
            // The preview may have finished loading asynchronously after native CardScope(true).
            // Monster-target cards keep BattlePreMonsterWindow open during the drag; all other
            // cards continue to close the native hover preview as before.
            bool keepMonsterPreview = _monsterPreselectEnabled && IsMonsterPreviewCard(item);
            if (!keepMonsterPreview) _native.CloseCardPreview();
            if (GetLandCard(item, out var landAction, out bool building, out int range)) {
                _native.CloseCardPreview();
                UnitLand? land = null;
                bool landValid = false;
                if (!InHand(Stage.inst.touchPosition))
                    land = _targeting.DetectPanelLand(_native, range, building, true, out landValid);
                if (land == null) {
                    _targeting.Clear();
                    _preview.ShowInstruction(LandAimPrompt(building));
                    ClearBuildingPreview();
                } else {
                    UpdateBuildingPreview(building && landValid ? landAction as Card_Building : null, landValid ? land : null);
                    _preview.UpdateLand(land, item._config.NameID, item._config.Id, unavailable: !landValid);
                }
                return;
            }
            ClearBuildingPreview();
            if (!GetCard(item, out var action, out TargetKind kind)) { _native.CloseCardPreview(); HideCardTarget(); return; }
            var targets = _native.CardTargets(action!);
            if (targets == null || InHand(Stage.inst.touchPosition)) { HideCardTarget(); return; }
            if (keepMonsterPreview && TryGetPreMonsterTarget(targets, out long previewTarget, out bool previewValid)) {
                _targeting.SetPreviewMonsterHover(_native, previewTarget, previewValid);
                string? previewImpact = null;
                var previewData = _native.Logic?.battle.GetPlayerDataById(previewTarget);
                if (previewValid && previewData != null) previewImpact = CardImpactPreview.Build(_native, action!, item, previewData);
                _preview.Update(_native, previewTarget, item._config.NameID, UIStringType.Card,
                    item._config.Id, showMonsterInfo: false, unavailable: !previewValid, impactText: previewImpact);
                return;
            }
            if (keepMonsterPreview) _targeting.Clear();
            var targetHit = _targeting.DetectCardHit(_native, kind, targets, item, true, out var point,
                allowMonster: _monsterDirectDragEnabled);
            string? impactText = null;
            if (targetHit.Valid && targetHit.Id != 0) {
                var targetData = _native.Logic?.battle.GetPlayerDataById(targetHit.Id);
                if (targetData != null) impactText = CardImpactPreview.Build(_native, action!, item, targetData);
            }
            if (targetHit.Id == 0) _preview.ShowInstruction(CardAimPrompt(kind));
            else _preview.Update(_native, targetHit.Id, item._config.NameID, UIStringType.Card, item._config.Id,
                point, showMonsterInfo: targetHit.Valid, unavailable: !targetHit.Valid, impactText: impactText);
        }
        private static bool IsMonsterPreviewCard(UIHandCard_Button_Card item) {
            if (item == null || item.isDisposed || item._config == null) return false;
            return item._config.CardType == CardType.Effect && item._config.CardTargetType == CardTargetType.Target &&
                item._config.IsContainMonster;
        }

        private void OnWorldTargetTouchEnd(EventContext e) {
            if (e.inputEvent == null || e.inputEvent.button != 0 || !_cardsEnabled || _cardFault || _disposed ||
                _dragCard != null || _handAimCard != null || _aimSkill != null || GObject.draggingObject != null)
                return;
            if (_worldPanel.ContainsPointer) return;
            try {
                if (!_native.Refresh() || !_native.CanAct(_attempted)) {
                    ClearWorldTargetSelection();
                    return;
                }

                Vector2 point = Stage.inst.touchPosition;
                if (IsPointerOnHandUi(point)) {
                    ClearWorldTargetSelection();
                    return;
                }
                var hit = _targeting.DetectPanelTarget(_native, TargetKind.Enemy, null, false);
                if (hit.Id != 0) {
                    var target = _native.Logic?.battle.GetPlayerDataById(hit.Id);
                    if (target?.characterType == CharacterType.Monster && target.player != null && target.CharacterInst != null) {
                        var cards = CollectMonsterTargetCards(hit.Id);
                        if (cards.Count == 0) { ClearWorldTargetSelection(); return; }
                        _worldTargetMonsterId = hit.Id;
                        _worldTargetLand = null;
                        _worldTargetSn = _native.Sn;
                        _worldTargetAnchor = point;
                        _targeting.SetPreviewMonsterHover(_native, hit.Id, true);
                        _preview.Hide();
                        bool showSkill = CanUseSkillOnMonster(hit.Id, out _);
                        string name = CharacterHandle.GetCharacterName(target.player!.characterConfig.Id, target.characterType);
                        name = (string.IsNullOrWhiteSpace(name) ? hit.Id.ToString() : name) +
                            " (" + target.player.Hero.MonsterIndex + ")";
                        ShowWorldTargetPanel(cards, name, showSkill, point);
                        MarkInputConsume.Consume();
                        Stage.inst.CancelClick(e.inputEvent.touchId);
                        return;
                    }
                    // A click on a player or another character is not a land click.
                    ClearWorldTargetSelection();
                    return;
                }

                var land = _targeting.DetectPanelLand(_native, -1, false, false, out bool landValid);
                if (land != null && landValid) {
                    var cards = CollectLandTargetCards(land);
                    if (cards.Count == 0) { ClearWorldTargetSelection(); return; }
                    _worldTargetMonsterId = 0;
                    _worldTargetLand = land;
                    _worldTargetSn = _native.Sn;
                    _worldTargetAnchor = point;
                    _targeting.Clear();
                    _targeting.HighlightLand(land);
                    _preview.Hide();
                    ShowWorldTargetPanel(cards, LandTargetName(land), false, point);
                    MarkInputConsume.Consume();
                    Stage.inst.CancelClick(e.inputEvent.touchId);
                    return;
                }
                ClearWorldTargetSelection();
            } catch (Exception ex) {
                FailWorldTargetSelection(ex);
            }
        }

        private bool IsPointerOnHandUi(Vector2 point) {
            if (Targeting.Contains(_native.View?.container_Card, point) ||
                Targeting.Contains(_native.View?.btn_Move, point) ||
                Targeting.Contains(_native.View?.com_Skill?.btn_Skill, point)) return true;
            if (_native.Cards != null) {
                foreach (var item in _native.Cards)
                    if (item != null && !item.isDisposed && Targeting.Contains(item, point)) return true;
            }
            return false;
        }

        private void TickWorldTargetSelection() {
            if (!_worldPanel.Visible) return;
            if (!_native.Refresh() || _native.Sn != _worldTargetSn || _native.Logic?.action?.playerAction != PlayerActionEnum.CARD ||
                _native.Self?.Property?.HP.Value <= 0 || _native.Room == null || _native.Room._finishSn.Contains(_worldTargetSn) ||
                !_native.View!.container_Card.touchable || GRoot.inst.hasModalWindow || GRoot.inst.modalWaiting ||
                GRoot.inst.hasAnyPopup || UIManager.inst.cardWindow.isShowing || UIManager.inst.battleSelectMonster.isShowing ||
                (!_native.Room.IsCampaign() && OperationTimer.GetOperateTimer(_worldTargetSn) == null)) {
                ClearWorldTargetSelection();
                return;
            }
            if (_worldTargetMonsterId != 0) {
                var target = _native.Logic?.battle.GetPlayerDataById(_worldTargetMonsterId);
                if (target?.characterType != CharacterType.Monster || target.player == null || target.CharacterInst == null) {
                    ClearWorldTargetSelection(); return;
                }
                _targeting.SetPreviewMonsterHover(_native, _worldTargetMonsterId, true);
            } else if (_worldTargetLand != null) {
                _targeting.HighlightLand(_worldTargetLand);
            } else ClearWorldTargetSelection();
        }

        private List<UIHandCard_Button_Card> CollectMonsterTargetCards(long targetId) {
            var result = new List<UIHandCard_Button_Card>();
            if (targetId == 0 || _native.Cards == null) return result;
            foreach (var item in _native.Cards) {
                if (item == null || item.isDisposed || item.IsRelease || item.CardData == null ||
                    !GetCard(item, out var action, out _) || action == null || action is IChoiceEffectCard || !action.VailStatus()) continue;
                var allowed = _native.CardTargets(action);
                if (allowed != null && allowed.Contains(targetId)) result.Add(item);
            }
            return result;
        }

        private List<UIHandCard_Button_Card> CollectLandTargetCards(UnitLand land) {
            var result = new List<UIHandCard_Button_Card>();
            if (land == null || _native.Cards == null) return result;
            foreach (var item in _native.Cards) {
                if (item == null || item.isDisposed || item.IsRelease || item.CardData == null ||
                    !GetLandCard(item, out var action, out bool building, out int range) || action == null ||
                    !action.VailStatus() || !IsLandInRange(land, range)) continue;
                if (building && !TryGetBuildingIds(land, out _)) continue;
                result.Add(item);
            }
            return result;
        }

        private bool IsLandInRange(UnitLand land, int range) {
            if (!SimpleSingletonProvider<LandManager>.hasInstance) return false;
            if (range < 0) return true;
            var origin = _native.Self?.CharacterInst?.standLand;
            return origin != null && SimpleSingletonProvider<LandManager>.inst.CheckDistance(origin.Id, land.Id, range, 0);
        }

        private string LandTargetName(UnitLand land) {
            string name = Lang.Format("target_land_name", land.Id);
            try {
                if (StaticConfigure.Land.InfoDict.TryGetValue((int)land.LandType, out var config) && config != null) {
                    string configured = config.NameID.GetLocal(UIStringType.Land);
                    if (!string.IsNullOrWhiteSpace(configured)) name = configured + " (" + land.Id + ")";
                }
            } catch (Exception) { }
            return name.Replace('[', '［').Replace(']', '］');
        }

        private void ShowWorldTargetPanel(List<UIHandCard_Button_Card> cards, string targetName,
            bool showSkill, Vector2 point) {
            string redName = "[color=#FF6060]" + targetName.Replace('[', '［').Replace(']', '］') + "[/color]";
            string title = Lang.Format("target_action_list_title", redName);
            if (!_worldPanel.Show(_native, title, cards, showSkill,
                OnWorldTargetCardSelected, UseWorldTargetSkill, point))
                throw new InvalidOperationException(Lang.Get("error_world_selection_create"));
        }

        private void OnWorldTargetCardSelected(UIHandCard_Button_Card item) {
            if (item == null || item.isDisposed || item.IsRelease || item.CardData == null ||
                !_native.Refresh() || !_native.CanAct(_attempted) || _native.Sn != _worldTargetSn) {
                ClearWorldTargetSelection(); return;
            }
            long targetId = _worldTargetMonsterId;
            UnitLand? land = _worldTargetLand;
            if (targetId != 0) {
                var target = _native.Logic?.battle.GetPlayerDataById(targetId);
                if (target?.characterType != CharacterType.Monster || target.player == null || target.CharacterInst == null ||
                    !GetCard(item, out var action, out _) || action == null || action is IChoiceEffectCard || !action.VailStatus()) {
                    ClearWorldTargetSelection(); return;
                }
                var allowed = _native.CardTargets(action);
                if (allowed == null || !allowed.Contains(targetId)) { ClearWorldTargetSelection(); return; }
                UseWorldTargetCard(item, targetId, null, null);
                return;
            }
            if (land != null && GetLandCard(item, out var landAction, out bool building, out int range) &&
                landAction != null && landAction.VailStatus() && IsLandInRange(land, range)) {
                List<int>? buildingIds = null;
                if (building && !TryGetBuildingIds(land, out buildingIds)) { ClearWorldTargetSelection(); return; }
                UseWorldTargetCard(item, 0, land, buildingIds);
                return;
            }
            ClearWorldTargetSelection();
        }

        private void UseWorldTargetCard(UIHandCard_Button_Card item, long targetId, UnitLand? land, List<int>? buildingIds) {
            if (item.CardData == null || !_native.Refresh() || !_native.CanAct(_attempted) ||
                _native.Cards == null || !_native.Cards.Contains(item)) { ClearWorldTargetSelection(); return; }
            long sn = _native.Sn;
            int guid = item.CardData.Guid;
            int cardId = item._config.Id;
            bool sent = false;
            try {
                item.CardScope(false);
                _native.CloseCardPreview();
                StopHandCardMotion(item);
                ClearWorldTargetSelection();
                _attempted = sn;
                MarkInputConsume.Consume();
                if (_native.View != null) _native.View.launchHotZone.selectedIndex = 0;
                _native.Forbid();
                _native.Self!.cardContainer.PreUseCardGuid = guid;
                item.com_Card.visible = false;
                _native.MoveUsedCard(item);
                if (land != null) {
                    _native.Logic!.card.RequestUseEffectCardC2S(sn, cardId, null,
                        new List<int> { land.Id }, 0, buildingIds);
                } else if (targetId != 0) {
                    _native.Logic!.card.RequestUseEffectCardC2S(sn, cardId, new List<long> { targetId });
                } else throw new InvalidOperationException(Lang.Get("error_world_selection_target_lost"));
                sent = true;
            } catch (Exception ex) {
                if (!sent) {
                    try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                    if (!item.isDisposed) item.com_Card.visible = true;
                }
                SdkLog.Warn("DirectTargetCast", Lang.Get("log_world_card_failed") + ex.Message);
                ClearWorldTargetSelection();
            }
        }

        private void ClearWorldTargetSelection() {
            _worldTargetMonsterId = 0;
            _worldTargetLand = null;
            _worldTargetSn = 0;
            _worldTargetAnchor = Vector2.zero;
            _worldPanel.Hide();
            _targeting.Clear();
            _preview.Hide();
            ClearBuildingPreview();
        }

        // Returns true only when the pointer is over an actual row in the native
        // BattlePreMonsterWindow list. The preview list is read-only (targetCount=0),
        // so use its displayed item bounds instead of enabling its click handlers.
        private bool TryGetPreMonsterTarget(RepeatedField<long>? allowed, out long targetId, out bool valid) {
            targetId = 0;
            valid = false;
            if (!UIManager.hasInstance) return false;
            var preview = UIManager.inst.battlePreMonster;
            if (preview == null || preview.isDisposed || !preview.isShowing ||
                !(preview.contentPane is UIBattlePreMonsterWindow view) || view.list_Monster == null) return false;
            Vector2 point = Stage.inst.touchPosition;
            if (!Targeting.Contains(view.list_Monster, point)) return false;
            for (int i = view.list_Monster.numChildren - 1; i >= 0; i--) {
                if (!(view.list_Monster.GetChildAt(i) is UIButton_MonsterItem row) || !Targeting.Contains(row, point)) continue;
                long id = row.data is long value ? value : row.data is int number ? number : 0L;
                if (id == 0L) return false;
                var data = _native.Logic?.battle.GetPlayerDataById(id);
                if (data?.characterType != CharacterType.Monster) return false;
                targetId = id;
                valid = data.CharacterInst != null && allowed != null && allowed.Contains(id);
                return true;
            }
            return false;
        }

        private bool IsPointerInsidePreMonsterWindow() {
            if (!UIManager.hasInstance) return false;
            var preview = UIManager.inst.battlePreMonster;
            return preview != null && !preview.isDisposed && preview.isShowing &&
                preview.contentPane != null && Targeting.Contains(preview.contentPane, Stage.inst.touchPosition);
        }

        private void SubmitDraggedTarget(UIHandCard_Button_Card item, long sn, long targetId,
            TargetKind kind, ref bool retained, ref bool sendStarted) {
            _attempted = sn;
            item.onDragEnd.Retain(); _lockedCard = item; retained = true;
            MarkInputConsume.Consume();
            _native.View!.launchHotZone.selectedIndex = 0;
            item.CardScope(false);
            _native.CloseCardPreview();
            _native.Forbid();
            _native.Self!.cardContainer.PreUseCardGuid = _dragGuid;
            item.com_Card.visible = false;
            _native.MoveUsedCard(item);
            sendStarted = true;
            _native.Logic!.card.RequestUseEffectCardC2S(sn, item._config.Id, new List<long> { targetId });
            if (kind == TargetKind.Player) _native.Logic.action.playerAction = PlayerActionEnum.NONE;
        }

        private void HideCardTarget() { _targeting.Clear(); _preview.Hide(); ClearBuildingPreview(); }

        private void UpdateBuildingPreview(Card_Building? action, UnitLand? land) {
            LandBuilding? slot = null;
            if (action != null && land != null && SimpleSingletonProvider<LandBuildingManager>.hasInstance) {
                var manager = SimpleSingletonProvider<LandBuildingManager>.inst;
                if (manager.CheckLandBuilding(land.Id)) {
                    var candidate = manager.GetLandBuildingByLandId(land.Id);
                    if (candidate != null && !candidate.HasBuilding()) slot = candidate;
                }
            }
            if (ReferenceEquals(action, _buildingPreviewCard) && slot == _buildingPreviewLand) return;
            _buildingPreviewCard = action;
            _buildingPreviewLand = slot;
            ++_buildingPreviewGeneration;
            HideShownBuildingPreview();
            if (!_buildingPreviewLoading && action != null && slot != null) RefreshBuildingPreview();
        }

        private async void RefreshBuildingPreview() {
            _buildingPreviewLoading = true;
            try {
                // The stock ShowLandBuildingPreview wrapper is fire-and-forget.
                // Await its underlying method so a late asset load cannot leave a
                // ghost on the previous land or create several previews on one slot.
                while (_buildingPreviewCard != null && _buildingPreviewLand != null) {
                    var action = _buildingPreviewCard;
                    var slot = _buildingPreviewLand;
                    int generation = _buildingPreviewGeneration;
                    var config = action.GetBuildingInfoConfigure();
                    if (config == null || slot.HasBuilding()) break;
                    try { await slot.ShowBuildingPreview(config.Id); }
                    catch (Exception ex) {
                        try { if (slot != null) slot.HideBuildingPreview(); } catch (Exception) { }
                        SdkLog.Warn("DirectTargetCast", Lang.Get("log_building_asset_unavailable") + ex.Message);
                        if (generation == _buildingPreviewGeneration) break;
                        continue;
                    }
                    if (slot != null && generation == _buildingPreviewGeneration && slot == _buildingPreviewLand) {
                        _shownBuildingPreview = slot;
                        break;
                    }
                    // Selection changed or ended while loading. Release this stale
                    // model, then load only the most recent requested target.
                    try { if (slot != null) slot.HideBuildingPreview(); } catch (Exception) { }
                }
            } catch (Exception ex) {
                SdkLog.Warn("DirectTargetCast", Lang.Get("log_building_preview_unavailable") + ex.Message);
            } finally { _buildingPreviewLoading = false; }
        }

        private void HideShownBuildingPreview() {
            var slot = _shownBuildingPreview;
            _shownBuildingPreview = null;
            try { if (slot != null) slot.HideBuildingPreview(); } catch (Exception) { }
        }

        private void ClearBuildingPreview() {
            if (_buildingPreviewCard != null || _buildingPreviewLand != null) ++_buildingPreviewGeneration;
            _buildingPreviewCard = null;
            _buildingPreviewLand = null;
            HideShownBuildingPreview();
        }

        private bool TryGetBuildingIds(UnitLand land, out List<int>? buildingIds) {
            buildingIds = null;
            if (!SimpleSingletonProvider<LandBuildingManager>.hasInstance) return false;
            var manager = SimpleSingletonProvider<LandBuildingManager>.inst;
            if (!manager.CheckLandBuilding(land.Id)) return false;
            var slot = manager.GetLandBuildingByLandId(land.Id);
            if (slot == null || slot.HasBuilding()) return false;
            var ids = manager.GetLandBuildingIds(land.Id);
            if (ids == null || ids.Count == 0) return false;
            buildingIds = new List<int>(ids);
            return true;
        }
        private bool IsSameCardAction(UIHandCard_Button_Card item) => !item.isDisposed && !item.IsRelease &&
            item.CardData != null && ReferenceEquals(_native.View, _dragView) && _native.Sn == _dragSn &&
            item.CardData.Guid == _dragGuid && _native.Cards != null && _native.Cards.Contains(item) &&
            _native.Logic?.action?.playerAction == PlayerActionEnum.CARD && _native.Room != null && !_native.Room._finishSn.Contains(_dragSn);

        private void CaptureHandBounds() {
            // container_Card may span the whole screen. The real hand is the rendered card fan,
            // captured before this card moves. Use all four corners to include rotated cards.
            var root = GRoot.inst.LocalToGlobal(new Rect(0, 0, GRoot.inst.width, GRoot.inst.height));
            float left = float.PositiveInfinity, top = float.PositiveInfinity;
            float right = float.NegativeInfinity, bottom = float.NegativeInfinity;
            foreach (var card in _native.Cards!) {
                if (card.isDisposed || card.IsRelease || !card.onStage || !card.visible || !card.com_Card.visible) continue;
                var art = card.com_Card;
                Include(Targeting.ScreenPoint(art, 0, 0), ref left, ref top, ref right, ref bottom);
                Include(Targeting.ScreenPoint(art, art.width, 0), ref left, ref top, ref right, ref bottom);
                Include(Targeting.ScreenPoint(art, 0, art.height), ref left, ref top, ref right, ref bottom);
                Include(Targeting.ScreenPoint(art, art.width, art.height), ref left, ref top, ref right, ref bottom);
            }
            float pad = root.height * .015f;
            if (float.IsInfinity(left) || right < root.xMin || left > root.xMax || bottom < root.yMin || top > root.yMax) {
                var hand = _dragView!.container_Card;
                var rect = hand.LocalToGlobal(new Rect(0, 0, hand.width, hand.height));
                left = rect.xMin; top = rect.yMin; right = rect.xMax; bottom = rect.yMax;
            }
            _handBounds = Rect.MinMaxRect(Mathf.Max(root.xMin, left - pad),
                Mathf.Max(root.yMin + root.height * .67f, top - pad),
                Mathf.Min(root.xMax, right + pad), root.yMax);
            _dragHasHandBounds = _handBounds.width > 0 && _handBounds.height > 0;
        }
        private static void Include(Vector2 p, ref float left, ref float top, ref float right, ref float bottom) {
            if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsInfinity(p.x) || float.IsInfinity(p.y)) return;
            left = Mathf.Min(left, p.x); top = Mathf.Min(top, p.y); right = Mathf.Max(right, p.x); bottom = Mathf.Max(bottom, p.y);
        }
        private bool InHand(Vector2 screen) => _dragHasHandBounds && _handBounds.Contains(screen);

        private void OnCardEnd(EventContext e) {
            _lastDragEndFrame = Time.frameCount;
            if (!(e.sender is UIHandCard_Button_Card item) || !ReferenceEquals(item, _dragCard)) return;
            bool retained = false, sendStarted = false;
            long sn = _dragSn;
            try {
                // Recompute the cursor and target using the same rules as the hover path.
                _cardVisual.Restore();
                if (!_native.Refresh() || !IsSameCardAction(item)) {
                    // The original callback reads the CURRENT CardSN after an await. Do not
                    // let an interrupted drag act on a replacement card or a new operation.
                    item.onDragEnd.Retain(); _lockedCard = item; retained = true;
                    return;
                }

                Card? action = null;
                TargetKind playerKind = TargetKind.Player;
                bool landBuilding = false;
                int landRange = -1;
                bool playerTarget = GetCard(item, out action, out playerKind);
                bool landTarget = !playerTarget && GetLandCard(item, out action, out landBuilding, out landRange);
                if (!_cardsEnabled || _cardFault || (!playerTarget && !landTarget) ||
                    !UnityEngine.Input.GetMouseButtonUp(0) || InHand(Stage.inst.touchPosition)) {
                    MoveOutsideHotZone(item);
                    return;
                }

                if (playerTarget && _monsterPreselectEnabled && IsMonsterPreviewCard(item)) {
                    var previewAllowed = _native.CardTargets(action!);
                    bool previewRowHit = TryGetPreMonsterTarget(previewAllowed, out long previewTarget, out bool previewValid);
                    if (previewRowHit) {
                        if (previewTarget != 0L && previewValid)
                            SubmitDraggedTarget(item, sn, previewTarget, playerKind, ref retained, ref sendStarted);
                        else
                            MoveOutsideHotZone(item);
                        return;
                    }
                    if (IsPointerInsidePreMonsterWindow()) {
                        _native.CloseCardPreview();
                        if (!MoveIntoHotZone(item)) MoveOutsideHotZone(item);
                        return;
                    }
                }

                _native.CloseCardPreview();
                if (landTarget) {
                    var land = _targeting.DetectPanelLand(_native, landRange, landBuilding, false, out bool landValid);
                    if (land == null || !landValid) {
                        if (!MoveIntoHotZone(item)) MoveOutsideHotZone(item);
                        return;
                    }
                    List<int>? buildingIds = null;
                    if (landBuilding && !TryGetBuildingIds(land, out buildingIds)) {
                        if (!MoveIntoHotZone(item)) MoveOutsideHotZone(item);
                        return;
                    }

                    _attempted = sn;
                    item.onDragEnd.Retain(); _lockedCard = item; retained = true;
                    MarkInputConsume.Consume();
                    _native.View!.launchHotZone.selectedIndex = 0;
                    item.CardScope(false);
                    ClearBuildingPreview();
                    _native.Forbid();
                    _native.Self!.cardContainer.PreUseCardGuid = _dragGuid;
                    item.com_Card.visible = false;
                    _native.MoveUsedCard(item);
                    sendStarted = true;
                    _native.Logic!.card.RequestUseEffectCardC2S(sn, item._config.Id, null,
                        new List<int> { land.Id }, 0, buildingIds);
                    return;
                }

                var allowed = _native.CardTargets(action!);
                if (allowed == null) { MoveOutsideHotZone(item); return; }
                long target = _targeting.DetectCard(_native, playerKind, allowed, item, false, out _,
                    allowMonster: _monsterDirectDragEnabled);
                if (target == 0) {
                    // Only on release without a legal target, let the normal drag-end open its
                    // selection/confirmation window. The invisible native rectangle is unchanged.
                    if (!MoveIntoHotZone(item)) MoveOutsideHotZone(item);
                    return;
                }
                SubmitDraggedTarget(item, sn, target, playerKind, ref retained, ref sendStarted);
            } catch (Exception ex) {
                if (!retained && !item.isDisposed) {
                    try { MoveOutsideHotZone(item); } catch (Exception) { item.onDragEnd.Retain(); _lockedCard = item; retained = true; }
                }
                if (retained && !sendStarted) {
                    try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                }
                FailCard(ex);
            } finally { CancelCardAim(); }
        }
        private bool MoveIntoHotZone(UIHandCard_Button_Card item) {
            var zone = _dragView?.hotZone;
            if (zone == null || zone.isDisposed || zone.actualWidth <= 0f || zone.actualHeight <= 0f || item.parent == null) return false;
            var root = GRoot.inst;
            var origin = root.GlobalToLocal(zone.LocalToGlobal(Vector2.zero));
            MoveOrigin(item, root.LocalToGlobal(origin + new Vector2(zone.actualWidth * .5f, zone.actualHeight * .5f)));
            return true;
        }
        private void MoveOutsideHotZone(UIHandCard_Button_Card item) {
            var zone = _dragView?.hotZone;
            if (zone == null || zone.isDisposed || item.parent == null) { item.xy = _dragOrigin; return; }
            var root = GRoot.inst;
            var origin = root.GlobalToLocal(zone.LocalToGlobal(Vector2.zero));
            MoveOrigin(item, root.LocalToGlobal(origin - new Vector2(16f, 16f)));
        }
        private static void MoveOrigin(UIHandCard_Button_Card item, Vector2 screen) {
            // Match native DragEnd's LocalToGlobal(Vector2.zero) check even with a scaled/pivoted card.
            var parent = item.parent;
            var delta = parent.GlobalToLocal(screen) - parent.GlobalToLocal(item.LocalToGlobal(Vector2.zero));
            item.SetXY(item.x + delta.x, item.y + delta.y);
        }
        private void CancelCardAim(bool resumeNativeDrag = false) {
            var card = _dragCard;
            bool resume = resumeNativeDrag && card != null && ReferenceEquals(GObject.draggingObject, card);
            _dragCard = null; _dragView = null; _dragSn = 0; _dragHasHandBounds = false; _dragVisualStarted = false;
            try { _cardVisual.Restore(resume); }
            finally {
                if (card != null) {
                    if (IsMonsterPreviewCard(card)) {
                        try { card.CardScope(false); } catch (Exception) { }
                        try { _native.CloseCardPreview(); } catch (Exception) { }
                    }
                    HideCardTarget();
                }
            }
        }
        private void ReleaseCardDragLock() {
            if (_lockedCard == null) return;
            if (!_lockedCard.isDisposed) {
                if (_lockedCard.onDragEnd.isDispatching) return;
                _lockedCard.onDragEnd.Release();
            }
            _lockedCard = null;
        }
        private void Unbind(UIHandCard_Button_Card item) {
            if (item.isDisposed || ReferenceEquals(item, _lockedCard)) return;
            item.onDragStart.RemoveCapture(OnCardStart); item.onDragStart.Remove(OnCardStarted);
            item.onDragMove.Remove(OnCardMove); item.onDragEnd.RemoveCapture(OnCardEnd);
            item.onClick.RemoveCapture(OnHandCardClick);
        }
        private void ClearCards() {
            ReleaseCardDragLock(); CancelCardAim(resumeNativeDrag: true); ClearHandCardAim();
            ClearWorldTargetSelection();
            if (_worldClickBound) {
                try { Stage.inst.onTouchEnd.RemoveCapture(OnWorldTargetTouchEnd); } catch (Exception) { }
                _worldClickBound = false;
            }
            foreach (var item in _boundCards) Unbind(item);
            _boundCards.Clear();
        }
    }
}
