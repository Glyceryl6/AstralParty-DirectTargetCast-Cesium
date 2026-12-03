using System;
using System.Collections.Generic;
using CesiumLoader.SDK.Inputs;
using Core.Mark;
using FairyGUI;
using GameLogic;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed partial class AimService {
        private readonly List<UIHandCard_Button_Card> _boundCards = new List<UIHandCard_Button_Card>();
        private UIHandCard_Button_Card? _dragCard, _lockedCard;
        private long _dragSn;
        private int _dragGuid;
        private Vector2 _dragOrigin;
        private Rect _handBounds;
        private bool _dragHasHandBounds;

        private bool GetCard(UIHandCard_Button_Card item, out Card? action, out TargetRule? rule) {
            action = null; rule = null;
            if (item.isDisposed || item.CardData == null || item.IsRelease || _native.Cards == null || !_native.Cards.Contains(item) ||
                !_native.CanAct(_attempted) || _native.Logic!.action.UsableCards == null ||
                !_native.Logic.action.UsableCards.Contains(item._config.Id) ||
                !_rules.Cards.TryGetValue(item._config.Id, out rule) || !rule.IsSingle(item._config.Params) ||
                !_native.Logic.card.cardActions.TryGetValue(item._config.Id, out action) || action is IChoiceEffectCard) return false;
            // The table is intentionally restricted to the exact classes inspected for this game version.
            return action.GetType().Name == "Card_" + item._config.Id;
        }
        private void TickCards() {
            // CardPool.SetDragEvent replaces the native listeners during hand refresh; capture hooks must be reapplied.
            for (int i = _boundCards.Count - 1; i >= 0; i--) {
                var item = _boundCards[i];
                if (item.isDisposed || !_native.Cards!.Contains(item)) { Unbind(item); _boundCards.RemoveAt(i); }
            }
            foreach (var item in _native.Cards!) {
                if (item.isDisposed) continue;
                item.onDragStart.AddCapture(OnCardStart);
                item.onDragEnd.AddCapture(OnCardEnd);
                if (!_boundCards.Contains(item)) _boundCards.Add(item);
            }
            var dragged = _dragCard;
            if (dragged == null) return;
            if (!ReferenceEquals(GObject.draggingObject, dragged) || !GetCard(dragged, out var action, out var rule) ||
                _native.Sn != _dragSn || dragged.CardData.Guid != _dragGuid) {
                CancelCardAim(); return;
            }
            var targets = _native.CardTargets(action!);
            if (targets == null || InHand(Stage.inst.touchPosition)) { _targeting.Clear(); _preview.Hide(); }
            else {
                long target = _targeting.Detect(_native, rule!.Kind, targets, dragged, true);
                _preview.Update(_native, target, dragged._config.NameID, UIStringType.Card, dragged._config.Id);
            }
        }
        private void OnCardStart(EventContext e) {
            if (!_cardsEnabled || _cardFault || _disposed || !(e.sender is UIHandCard_Button_Card item)) return;
            try {
                CancelCardAim(); ClearSkillAim();
                if (!_native.Refresh() || !GetCard(item, out _, out _)) return;
                _dragCard = item; _dragSn = _native.Sn; _dragGuid = item.CardData.Guid; _dragOrigin = item.xy;
                var hand = _native.View!.container_Card;
                _handBounds = hand.LocalToGlobal(new Rect(0, 0, hand.width, hand.height));
                // Include the lower hand area but not any full-screen transparent container above it.
                var root = GRoot.inst.LocalToGlobal(new Rect(0, 0, GRoot.inst.width, GRoot.inst.height));
                _handBounds.yMin = Mathf.Max(_handBounds.yMin, root.yMin + root.height * .67f);
                _dragHasHandBounds = _handBounds.width > 0 && _handBounds.height > 0;
            } catch (Exception ex) { FailCard(ex); }
        }
        private bool InHand(Vector2 screen) => _dragHasHandBounds && _handBounds.Contains(screen);
        private void OnCardEnd(EventContext e) {
            if (!(e.sender is UIHandCard_Button_Card item) || !ReferenceEquals(item, _dragCard)) return;
            bool retained = false, sendStarted = false;
            long sn = _dragSn;
            try {
                if (!_cardsEnabled || _cardFault || !_native.Refresh() || _native.Sn != _dragSn ||
                    item.CardData.Guid != _dragGuid || !GetCard(item, out var action, out var rule)) return;
                if (InputService.IsMouseButtonHeld(0) || InHand(Stage.inst.touchPosition)) {
                    // Native DragEnd tests the card origin rather than the pointer. Return it to its hand position.
                    MoveOutsideHotZone(item);
                    return;
                }
                var allowed = _native.CardTargets(action!);
                if (allowed == null) return;
                long target = _targeting.Detect(_native, rule!.Kind, allowed, item, false);
                if (target == 0) {
                    // Send nothing here; move the card origin into the original hot zone and let its normal drag-end run.
                    var zone = _native.View!.hotZone;
                    if (zone.width <= 0 || zone.height <= 0 || item.parent == null) return;
                    var p = item.parent.GlobalToLocal(zone.LocalToGlobal(new Vector2(zone.width * .5f, zone.height * .5f)));
                    item.SetXY(p.x, p.y, true);
                    return;
                }
                // From here on suppress the vanilla callback, even if a native invocation throws. Never retry a send.
                _attempted = _dragSn;
                item.onDragEnd.Retain(); _lockedCard = item; retained = true;
                MarkInputConsume.Consume();
                _native.View!.launchHotZone.selectedIndex = 0;
                item.CardScope(false);
                _native.Forbid();
                _native.Self!.cardContainer.PreUseCardGuid = _dragGuid;
                item.com_Card.visible = false;
                _native.MoveUsedCard(item);
                sendStarted = true;
                _native.Logic!.card.RequestUseEffectCardC2S(sn, item._config.Id, new List<long> { target });
                if (rule.Kind == TargetKind.Player) _native.Logic.action.playerAction = PlayerActionEnum.NONE;
            } catch (Exception ex) {
                FailCard(ex);
                // If already retained, do not allow the original callback to send again.
                if (!retained && !item.isDisposed) MoveOutsideHotZone(item);
                if (retained && !sendStarted) {
                    try { _native.RecoverBeforeSend(sn); } catch (Exception) { /* Do not disturb a changed action. */ }
                }
            } finally { CancelCardAim(); }
        }
        private void MoveOutsideHotZone(UIHandCard_Button_Card item) {
            var zone = _native.View?.hotZone;
            if (zone == null || item.parent == null) { item.xy = _dragOrigin; return; }
            // Native DragEnd only submits when the card origin is strictly inside this rectangle.
            var p = item.parent.GlobalToLocal(zone.LocalToGlobal(new Vector2(-16f, -16f)));
            item.SetXY(p.x, p.y, true);
        }
        private void CancelCardAim() { if (_dragCard != null) { _targeting.Clear(); _preview.Hide(); } _dragCard = null; _dragSn = 0; _dragHasHandBounds = false; }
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
            item.onDragStart.RemoveCapture(OnCardStart); item.onDragEnd.RemoveCapture(OnCardEnd);
        }
        private void ClearCards() {
            ReleaseCardDragLock(); CancelCardAim();
            foreach (var item in _boundCards) Unbind(item);
            _boundCards.Clear();
        }
    }
}
