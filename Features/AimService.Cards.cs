using System;
using System.Collections.Generic;
using Core.Mark;
using FairyGUI;
using GameLogic;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed partial class AimService {
        private readonly List<UIHandCard_Button_Card> _boundCards = new List<UIHandCard_Button_Card>();
        private UIHandCard_Button_Card? _dragCard, _lockedCard;
        private UIHandCardPanel? _dragView;
        private long _dragSn;
        private int _dragGuid;
        private Vector2 _dragOrigin;
        private Rect _handBounds;
        private bool _dragHasHandBounds, _dragVisualStarted;

        private bool GetCard(UIHandCard_Button_Card item, out Card? action, out TargetRule? rule) {
            action = null; rule = null;
            if (item.isDisposed || item.CardData == null || item.IsRelease || _native.Cards == null || !_native.Cards.Contains(item) ||
                !_native.CanAct(_attempted, allowCardPreview: true) || _native.Logic!.action.UsableCards == null ||
                !_native.Logic.action.UsableCards.Contains(item._config.Id) ||
                !_rules.Cards.TryGetValue(item._config.Id, out rule) || !rule.IsSingle(item._config.Params) ||
                !_native.Logic.card.cardActions.TryGetValue(item._config.Id, out action)) return false;
            // 20007 may require two players in PvP; never reduce it to one target.
            if (item._config.Id == 20007 && _native.Room!.IsPVP() && !_native.Room.IsCampaign()) return false;
            // 21018/21019 have normal single-target CardAction when present as actual hand cards.
            // Never intercept an outer choice card or any other choice-effect implementation.
            if (action is IChoiceEffectCard && item._config.Id != 21018 && item._config.Id != 21019) return false;
            return action.GetType().Name == "Card_" + item._config.Id;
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
                if (!_boundCards.Contains(item)) _boundCards.Add(item);
            }
            var dragged = _dragCard;
            if (dragged == null) return;
            if (!ReferenceEquals(GObject.draggingObject, dragged)) { CancelCardAim(); return; }
            UpdateCardAim(dragged);
        }

        private void OnCardStart(EventContext e) {
            if (!_cardsEnabled || _cardFault || _disposed || !(e.sender is UIHandCard_Button_Card item)) return;
            try {
                CancelCardAim(); ClearSkillAim();
                if (!_native.Refresh() || !GetCard(item, out _, out _)) return;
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
                item.CardScope(false);
                _native.CloseCardPreview();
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
            if (!IsSameCardAction(item) || !GetCard(item, out var action, out var rule)) { HideCardTarget(); return; }
            // The preview may have finished loading asynchronously after native CardScope(true).
            _native.CloseCardPreview();
            var targets = _native.CardTargets(action!);
            if (targets == null || InHand(Stage.inst.touchPosition)) { HideCardTarget(); return; }
            var point = CardAimVisual.AimPoint(item);
            long target = _targeting.Detect(_native, rule!.Kind, targets, item, true, point);
            _cardVisual.ShowPoint(point, target != 0);
            _preview.Update(_native, target, item._config.NameID, UIStringType.Card, item._config.Id, point);
        }
        private void HideCardTarget() { _targeting.Clear(); _preview.Hide(); _cardVisual.HidePoint(); }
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
                Include(art.LocalToGlobal(Vector2.zero), ref left, ref top, ref right, ref bottom);
                Include(art.LocalToGlobal(new Vector2(art.width, 0)), ref left, ref top, ref right, ref bottom);
                Include(art.LocalToGlobal(new Vector2(0, art.height)), ref left, ref top, ref right, ref bottom);
                Include(art.LocalToGlobal(new Vector2(art.width, art.height)), ref left, ref top, ref right, ref bottom);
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
            if (!(e.sender is UIHandCard_Button_Card item) || !ReferenceEquals(item, _dragCard)) return;
            bool retained = false, sendStarted = false;
            long sn = _dragSn;
            try {
                // Recompute with the identical arrow/reticle point used in the hover path.
                var point = CardAimVisual.AimPoint(item);
                _cardVisual.Restore();
                if (!_native.Refresh() || !IsSameCardAction(item)) {
                    // The original callback reads the CURRENT CardSN after an await. Do not
                    // let an interrupted drag act on a replacement card or a new operation.
                    item.onDragEnd.Retain(); _lockedCard = item; retained = true;
                    return;
                }
                if (!_cardsEnabled || _cardFault || !GetCard(item, out var action, out var rule) ||
                    !Input.GetMouseButtonUp(0) || InHand(Stage.inst.touchPosition)) {
                    MoveOutsideHotZone(item);
                    return;
                }
                _native.CloseCardPreview();
                var allowed = _native.CardTargets(action!);
                if (allowed == null) { MoveOutsideHotZone(item); return; }
                long target = _targeting.Detect(_native, rule!.Kind, allowed, item, false, point);
                if (target == 0) {
                    // Only on release without a legal target, let the normal drag-end open its
                    // selection/confirmation window. The invisible native rectangle is unchanged.
                    if (!MoveIntoHotZone(item)) MoveOutsideHotZone(item);
                    return;
                }
                _attempted = sn;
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
            finally { if (card != null) HideCardTarget(); }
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
        }
        private void ClearCards() {
            ReleaseCardDragLock(); CancelCardAim(resumeNativeDrag: true);
            foreach (var item in _boundCards) Unbind(item);
            _boundCards.Clear();
        }
    }
}
