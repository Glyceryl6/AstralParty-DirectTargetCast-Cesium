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
        private UIHandCard_Button_Card? _panelCard;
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
        private Card? _panelAction;
        private long _panelSn;
        private int _panelGuid;
        private TargetKind _panelTargetKind;
        private bool _panelAim, _panelSelfConfirm, _panelBuilding, _panelFault;
        private int _panelLandRange = -1;
        private enum QuickCardKind { Unsupported, Target, Land, Self }
        private QuickCardKind _panelKind;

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

        private bool TryGetQuickCardKind(UIHandCard_Button_Card item, out QuickCardKind kind,
            out Card? action, out TargetKind targetKind, out bool building, out int range) {
            kind = QuickCardKind.Unsupported; action = null; targetKind = TargetKind.Player;
            building = false; range = -1;
            if (!TryGetCardAction(item, out action, requireUsable: false)) return false;
            if (action is IChoiceEffectCard && item._config.Id != 21018 && item._config.Id != 21019) {
                action = null; return false;
            }
            if (item._config.CardTargetType == CardTargetType.Self) {
                kind = QuickCardKind.Self;
                return true;
            }
            if (GetCard(item, out action, out targetKind, requireUsable: false)) {
                kind = QuickCardKind.Target;
                return true;
            }
            if (GetLandCard(item, out action, out building, out range, requireUsable: false)) {
                kind = QuickCardKind.Land;
                return true;
            }
            action = null;
            return false;
        }

        private bool IsQuickCardUsable(UIHandCard_Button_Card item) {
            if (!TryGetQuickCardKind(item, out var kind, out var action, out _, out bool building, out int range) || action == null)
                return false;
            if (!_native.CanAct(_attempted, allowCardPreview: true)) return false;
            var usable = _native.Logic?.action.UsableCards;
            if (usable == null || !usable.Contains(item._config.Id) || !action.VailStatus()) return false;
            if (kind == QuickCardKind.Self) return true;
            if (kind == QuickCardKind.Target) {
                var targets = _native.CardTargets(action);
                return targets != null && targets.Count > 0;
            }
            if (kind == QuickCardKind.Land) return HasQuickLand(range, building);
            return false;
        }

        private bool HasQuickLand(int range, bool building) {
            if (!SimpleSingletonProvider<LandManager>.hasInstance) return false;
            var origin = _native.Self?.CharacterInst?.standLand;
            if (origin == null) return false;
            var manager = SimpleSingletonProvider<LandManager>.inst;
            foreach (var land in manager.NodeDict.Values) {
                if (land == null || (range >= 0 && !manager.CheckDistance(origin.Id, land.Id, range, 0))) continue;
                if (!building) return true;
                if (!SimpleSingletonProvider<LandBuildingManager>.hasInstance) continue;
                var buildings = SimpleSingletonProvider<LandBuildingManager>.inst;
                var slot = buildings.GetLandBuildingByLandId(land.Id);
                if (buildings.CheckLandBuilding(land.Id) && slot != null && !slot.HasBuilding()) return true;
            }
            return false;
        }

        private void TickQuickCardPanel() {
            if (!_panelEnabled) { ClearQuickCardPanel(preserveExpanded: true); return; }
            if (_panelAim && (InputService.IsKeyDown(KeyCode.Escape) || InputService.IsMouseButtonPressed(1))) {
                ClearQuickCardSelection();
            }
            bool available = _cardsEnabled && !_cardFault && !_panelFault && _native.Cards != null;
            if (!available) { ClearQuickCardPanel(preserveExpanded: true); return; }

            if (_panelToggleShortcut.Valid && !_panelToggleShortcut.ConflictsWithGame &&
                _panelToggleShortcut.Pressed() && _lastPanelToggleFrame != Time.frameCount &&
                HasFocus() && !(GRoot.inst.focus is GTextInput) && UIManager.inst.setting?.isShowing != true) {
                _lastPanelToggleFrame = Time.frameCount;
                _cardPanel.ToggleExpanded();
            }

            // Keep the expanded preference while battle cut-ins and transparent overlays
            // temporarily cover the hand. The panel returns in the same state afterwards.
            bool visible = _dragCard == null && _handAimCard == null && GObject.draggingObject == null &&
                !GRoot.inst.hasModalWindow && !GRoot.inst.modalWaiting && !_native.IsQuickPanelBlocked &&
                !UIManager.inst.cardWindow.isShowing && !UIManager.inst.battleSelectMonster.isShowing &&
                !UIManager.inst.skill.isShowing;
            try {
                if (!visible && (_panelAim || _panelSelfConfirm)) ClearQuickCardSelection();
                _cardPanel.OnSelect = OnQuickCardSelected;
                _cardPanel.OnConfirm = ConfirmQuickSelfCard;
                bool confirmEnabled = _panelSelfConfirm && _panelCard != null && IsQuickCardUsable(_panelCard);
                _cardPanel.Tick(_native, visible, IsQuickCardUsable, _panelCard, confirmEnabled, _panelAim);
                _targeting.IgnoredUiObject = _cardPanel.Root;
                if (!_panelTouchBound) {
                    Stage.inst.onTouchEnd.AddCapture(OnQuickCardTouchEnd);
                    _panelTouchBound = true;
                }
                if (_panelAim && !_cardPanel.Expanded) ClearQuickCardSelection();
                if (_panelAim && visible) UpdateQuickCardAim();
            } catch (Exception ex) { FailQuickCardPanel(ex); }
        }

        private void OnQuickCardSelected(UIHandCard_Button_Card item) {
            try {
                if (!_native.Refresh() || !_native.CanAct(_attempted, allowCardPreview: true)) return;
                if (ReferenceEquals(item, _panelCard)) { ClearQuickCardSelection(); return; }
                if (!IsQuickCardUsable(item) || !TryGetQuickCardKind(item, out var kind, out var action,
                    out var targetKind, out bool building, out int range) || action == null) return;
                ClearQuickCardSelection();
                ClearHandCardAim();
                ClearSkillAim();
                _panelCard = item; _panelAction = action; _panelSn = _native.Sn;
                _panelGuid = item.CardData.Guid; _panelKind = kind; _panelTargetKind = targetKind;
                _panelBuilding = building; _panelLandRange = range;
                _panelSelfConfirm = kind == QuickCardKind.Self;
                if (!_panelSelfConfirm) {
                    _panelAim = true;
                    item.CardScope(true);
                    _native.CloseCardPreview();
                    _targeting.IgnoredUiObject = _cardPanel.Root;
                    UpdateQuickCardAim();
                }
            } catch (Exception ex) { FailQuickCardPanel(ex); }
        }

        private bool IsSameQuickCardAction() {
            var item = _panelCard;
            return item != null && !item.isDisposed && !item.IsRelease && item.CardData != null &&
                item.CardData.Guid == _panelGuid && _native.View != null && _native.Sn == _panelSn &&
                _native.Cards != null && _native.Cards.Contains(item) &&
                _native.Logic?.action.playerAction == PlayerActionEnum.CARD && _native.Room != null &&
                !_native.Room._finishSn.Contains(_panelSn);
        }

        private void UpdateQuickCardAim() {
            if (!_panelAim || _panelCard == null || _panelAction == null) return;
            if (!IsSameQuickCardAction()) { ClearQuickCardSelection(); return; }
            var usableCards = _native.Logic?.action.UsableCards;
            if (usableCards == null || !usableCards.Contains(_panelCard._config.Id) || !_panelAction.VailStatus()) {
                ClearQuickCardSelection(); return;
            }
            var anchor = _cardPanel.GetAnchor(_panelCard._config.Id);
            if (anchor == null) { ClearQuickCardSelection(); return; }
            _native.CloseCardPreview();
            _cardLine.Update(anchor);
            if (_panelKind == QuickCardKind.Target) {
                var allowed = _native.CardTargets(_panelAction);
                if (allowed == null) { _preview.ShowInstruction(CardAimPrompt(_panelTargetKind)); _targeting.Clear(); _cardLine.SetInvalid(false); return; }
                var hit = _targeting.DetectPanelTarget(_native, _panelTargetKind, allowed, true);
                _cardLine.SetInvalid(hit.Id != 0 && !hit.Valid);
                if (hit.Id == 0) _preview.ShowInstruction(CardAimPrompt(_panelTargetKind));
                else {
                    string? impactText = null;
                    if (hit.Valid) {
                        var targetData = _native.Logic?.battle.GetPlayerDataById(hit.Id);
                        if (targetData != null) impactText = CardImpactPreview.Build(_native, _panelAction, _panelCard, targetData);
                    }
                    _preview.Update(_native, hit.Id, _panelCard._config.NameID, UIStringType.Card,
                        _panelCard._config.Id, showMonsterInfo: false, unavailable: !hit.Valid, impactText: impactText);
                }
                ClearBuildingPreview();
            } else if (_panelKind == QuickCardKind.Land) {
                var land = _targeting.DetectPanelLand(_native, _panelLandRange, _panelBuilding, true, out bool valid);
                _cardLine.SetInvalid(land != null && !valid);
                UpdateBuildingPreview(_panelBuilding && valid ? _panelAction as Card_Building : null, valid ? land : null);
                if (land == null) _preview.ShowInstruction(LandAimPrompt(_panelBuilding));
                else _preview.UpdateLand(land, _panelCard._config.NameID, _panelCard._config.Id,
                    unavailable: !valid);
            }
        }

        private void OnQuickCardTouchEnd(EventContext e) {
            if (!_panelAim || e.inputEvent == null || e.inputEvent.button != 0 || _cardPanel.IsPointerOnControl) return;
            try {
                Stage.inst.CancelClick(e.inputEvent.touchId);
                FinishQuickCardAim();
            } catch (Exception ex) { FailQuickCardPanel(ex); }
        }

        private void FinishQuickCardAim() {
            if (!_panelAim || _panelCard == null || _panelAction == null) return;
            if (!_native.Refresh() || !IsSameQuickCardAction()) { ClearQuickCardSelection(); return; }
            if (_panelKind == QuickCardKind.Target) {
                var allowed = _native.CardTargets(_panelAction);
                var hit = _targeting.DetectPanelTarget(_native, _panelTargetKind, allowed, true);
                if (hit.Id == 0) { ClearQuickCardSelection(); return; }
                if (!hit.Valid) {
                    _preview.Update(_native, hit.Id, _panelCard._config.NameID, UIStringType.Card,
                        _panelCard._config.Id, showMonsterInfo: false, unavailable: true);
                    return; // Red highlight + unavailable tip remain until the player moves or cancels.
                }
                UseQuickCard(hit.Id, null, null);
                return;
            }
            if (_panelKind == QuickCardKind.Land) {
                var land = _targeting.DetectPanelLand(_native, _panelLandRange, _panelBuilding, true, out bool valid);
                if (land == null) { ClearQuickCardSelection(); return; }
                if (!valid) {
                    _preview.UpdateLand(land, _panelCard._config.NameID, _panelCard._config.Id, unavailable: true);
                    return;
                }
                List<int>? buildingIds = null;
                if (_panelBuilding && !TryGetBuildingIds(land, out buildingIds)) return;
                UseQuickCard(0, land, buildingIds);
            }
        }

        private void ConfirmQuickSelfCard() {
            try {
                if (!_panelSelfConfirm || _panelCard == null || !_native.Refresh() || !IsSameQuickCardAction() ||
                    !IsQuickCardUsable(_panelCard)) return;
                UseQuickCard(0, null, null);
            } catch (Exception ex) { FailQuickCardPanel(ex); }
        }

        private void UseQuickCard(long targetId, UnitLand? land, List<int>? buildingIds) {
            var item = _panelCard;
            if (item == null || item.CardData == null || !_native.Refresh() || !IsSameQuickCardAction()) {
                ClearQuickCardSelection(); return;
            }
            long sn = _panelSn;
            int guid = _panelGuid;
            int cardId = item._config.Id;
            TargetKind targetKind = _panelTargetKind;
            try {
                item.CardScope(false);
                ClearBuildingPreview();
                ClearQuickCardSelection();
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
                    if (targetKind == TargetKind.Player) _native.Logic.action.playerAction = PlayerActionEnum.NONE;
                } else {
                    _native.Logic!.card.RequestUseEffectCardC2S(sn, cardId);
                }
            } catch (Exception ex) {
                SdkLog.Warn("DirectTargetCast", "快捷卡牌使用失败，请检查原版操作状态：" + ex.Message);
                try { _native.RecoverBeforeSend(sn); } catch (Exception) { }
                throw;
            }
        }

        private void FailQuickCardPanel(Exception ex) {
            _panelFault = true;
            ClearQuickCardPanel();
            SdkLog.Warn("DirectTargetCast", "快捷效果牌面板暂不可用，不影响原版手牌拖动：" + ex.Message);
        }

        private void ClearQuickCardSelection() {
            var item = _panelCard;
            bool wasAiming = _panelAim;
            bool ownedAim = _panelAim || _panelSelfConfirm || item != null;
            _panelCard = null; _panelAction = null; _panelSn = 0; _panelGuid = 0;
            _panelKind = QuickCardKind.Unsupported; _panelTargetKind = TargetKind.Player;
            _panelBuilding = false; _panelLandRange = -1; _panelAim = false; _panelSelfConfirm = false;
            if (wasAiming && item != null && !item.isDisposed) {
                try { item.CardScope(false); } catch (Exception) { }
            }
            if (ownedAim) { _targeting.Clear(); _preview.Hide(); _cardLine.Hide(); ClearBuildingPreview(); }
        }

        private void ClearQuickCardPanel(bool preserveExpanded = false) {
            ClearQuickCardSelection();
            _cardPanel.Clear(preserveExpanded);
            _targeting.IgnoredUiObject = null;
            if (_panelTouchBound) {
                Stage.inst.onTouchEnd.RemoveCapture(OnQuickCardTouchEnd);
                _panelTouchBound = false;
            }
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
            TickQuickCardPanel();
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
                ClearQuickCardSelection();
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
            _targeting.IgnoredUiObject = _cardPanel.Root;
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
            if (_cardPanel.IsPointerOnControl) return;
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
                SdkLog.Warn("DirectTargetCast", "单击手牌放置建筑失败，请检查原版操作状态：" + ex.Message);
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
                SdkLog.Warn("DirectTargetCast", "单击手牌指向施放失败，请检查原版操作状态：" + ex.Message);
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
                return GameSettings.GetDataForLanguage("Click a valid player to use this card", "対象プレイヤーを左クリックしてカードを使用", "请左键点击可用的玩家，立即使用效果牌", "請左鍵點擊可用的玩家，立即使用效果牌", "사용 가능한 플레이어를 좌클릭하여 카드를 사용하세요");
            if (kind == TargetKind.Monster)
                return GameSettings.GetDataForLanguage("Click a valid monster to use this card", "対象モンスターを左クリックしてカードを使用", "请左键点击可用的怪物，立即使用效果牌", "請左鍵點擊可用的怪物，立即使用效果牌", "사용 가능한 몬스터를 좌클릭하여 카드를 사용하세요");
            return GameSettings.GetDataForLanguage("Click a valid enemy to use this card", "対象の敵を左クリックしてカードを使用", "请左键点击可用的玩家或怪物，立即使用效果牌", "請左鍵點擊可用的玩家或怪物，立即使用效果牌", "사용 가능한 적을 좌클릭하여 카드를 사용하세요");
        }

        private static string LandAimPrompt(bool building) => building
            ? GameSettings.GetDataForLanguage("Click an empty building tile to place", "建築可能なタイルを左クリック", "请左键点击可用的空建筑位，立即放置建筑", "請左鍵點擊可用的空建築位，立即放置建築", "건설 가능한 빈 타일을 좌클릭하세요")
            : GameSettings.GetDataForLanguage("Click a valid tile to use this card", "対象タイルを左クリックしてカードを使用", "请左键点击可用地块，立即使用效果牌", "請左鍵點擊可用地塊，立即使用效果牌", "사용 가능한 타일을 좌클릭하여 카드를 사용하세요");

        private void OnCardStart(EventContext e) {
            if (!_cardsEnabled || _cardFault || _disposed || !(e.sender is UIHandCard_Button_Card item)) return;
            try {
                CancelCardAim(); ClearHandCardAim(); ClearSkillAim(); ClearQuickCardSelection();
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
                if (IsMonsterPreviewCard(item)) {
                    // Keep the native pre-selection list visible while dragging. Its rows are
                    // also valid drop targets; dropping elsewhere still falls back to CardAction.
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
            bool keepMonsterPreview = IsMonsterPreviewCard(item);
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
            var targetHit = _targeting.DetectCardHit(_native, kind, targets, item, true, out var point);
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
                        SdkLog.Warn("DirectTargetCast", "建筑预览资源暂不可用：" + ex.Message);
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
                SdkLog.Warn("DirectTargetCast", "建筑预览暂不可用，不影响施放：" + ex.Message);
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

                if (playerTarget && IsMonsterPreviewCard(item)) {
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
                long target = _targeting.DetectCard(_native, playerKind, allowed, item, false, out _);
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
        private void ClearCards(bool preservePanelExpanded = false) {
            ReleaseCardDragLock(); CancelCardAim(resumeNativeDrag: true); ClearHandCardAim();
            ClearQuickCardPanel(preservePanelExpanded);
            _panelFault = false;
            foreach (var item in _boundCards) Unbind(item);
            _boundCards.Clear();
        }
    }
}
