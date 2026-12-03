using System;
using FairyGUI;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Local visual state only. The native drag and the native fallback rectangle stay intact.</summary>
    internal sealed class CardAimVisual : IDisposable {
        private UIHandCardPanel? _view;
        private GObject? _art;
        private DisplayObject? _zone;
        private float _artAlpha, _fadedAlpha, _zoneAlpha;
        private bool _zoneTouchable;
        private GGraph? _point;
        private bool? _lastValid;
        private static readonly Vector2[] Diamond = {
            new Vector2(7f, 0f), new Vector2(14f, 7f), new Vector2(7f, 14f), new Vector2(0f, 7f)
        };

        internal void Begin(UIHandCardPanel view, UIHandCard_Button_Card card) {
            Restore();
            _view = view;
            // Run after HandCardPanel.DragStartEvent: it sets page 1 and calls DisplayCard.
            view.launchHotZone.selectedIndex = 0;
            _zone = view.hotZone.displayObject;
            _zoneAlpha = _zone.alpha;
            _zoneTouchable = _zone.touchable;
            _art = card.com_Card;
            _artAlpha = _art.alpha;
            _fadedAlpha = _artAlpha * .45f;
            KeepHidden();
        }

        internal void KeepHidden() {
            if (_view == null || _view.isDisposed) return;
            // Keep dimensions/transform unchanged: native DragEnd still needs its original rectangle.
            if (_view.launchHotZone.selectedIndex != 0) _view.launchHotZone.selectedIndex = 0;
            if (_zone != null && !_zone.isDisposed) { _zone.alpha = 0f; _zone.touchable = false; }
            // The native effectGuide is a sibling of com_Card; don't dim or resize it.
            if (_art != null && !_art.isDisposed) _art.alpha = _fadedAlpha;
        }

        internal static Vector2 AimPoint(UIHandCard_Button_Card card) {
            // effect 22 is attached to this graph by GameObjectManager.ShowEffectInUI.
            // Use the actual graph origin, not a guessed particle bound or the mouse/card centre.
            // The asset animation itself is not part of the hot-update source.
            var art = card.com_Card;
            Vector2 fallback = art.LocalToGlobal(new Vector2(art.width * .5f, -12f));
            Vector2 result = fallback;
            var guide = card.effectGuide;
            if (guide != null && !guide.isDisposed && guide.onStage && guide.visible &&
                guide.displayObject is GoWrapper wrap && wrap.wrapTarget != null && wrap.gameObject.activeInHierarchy) {
                var anchor = wrap.LocalToGlobal(Vector2.zero);
                // Only use the guide when its origin is near the top of this card.
                var top = art.LocalToGlobal(new Vector2(art.width * .5f, 0f));
                var bottom = art.LocalToGlobal(new Vector2(art.width * .5f, art.height));
                float span = Mathf.Max(24f, (bottom - top).magnitude);
                if (Finite(anchor) && anchor.y <= top.y + span * .2f && (anchor - top).magnitude <= span)
                    result = anchor;
            }
            if (!Finite(result)) result = Stage.inst.touchPosition;
            // Keep the visible point usable at the edges of the screen as the card is dragged off it.
            return new Vector2(Mathf.Clamp(result.x, 0f, Mathf.Max(0f, Screen.width - 1f)),
                Mathf.Clamp(result.y, 0f, Mathf.Max(0f, Screen.height - 1f)));
        }
        private static bool Finite(Vector2 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsInfinity(p.x) && !float.IsInfinity(p.y);

        internal void ShowPoint(Vector2 screen, bool valid) {
            var root = GRoot.inst;
            if (_point == null || _point.isDisposed || _point.parent != root) {
                DisposePoint();
                _point = new GGraph { name = "DirectTargetCastCardAimPoint", touchable = false, sortingOrder = 3050 };
                root.AddChild(_point);
                _lastValid = null;
            }
            if (_lastValid != valid) {
                _point.DrawPolygon(14f, 14f, Diamond, valid ? new Color(.45f, 1f, .48f, 1f) : new Color(1f, .84f, .38f, 1f), 1.5f, Color.black);
                _lastValid = valid;
            }
            var p = root.GlobalToLocal(screen);
            _point.SetXY(p.x - 7f, p.y - 7f, true);
            _point.visible = true;
        }
        internal void HidePoint() { if (_point != null && !_point.isDisposed) _point.visible = false; }

        internal void Restore(bool resumeNativeDrag = false) {
            var view = _view; var zone = _zone; var art = _art;
            _view = null; _zone = null; _art = null;
            HidePoint();
            // Restore our temporary edits before the original DragEnd or a card-pool refresh.
            if (art != null && !art.isDisposed && Mathf.Approximately(art.alpha, _fadedAlpha)) art.alpha = _artAlpha;
            if (zone != null && !zone.isDisposed) { zone.alpha = _zoneAlpha; zone.touchable = _zoneTouchable; }
            if (view != null && !view.isDisposed) view.launchHotZone.selectedIndex = resumeNativeDrag ? 1 : 0;
        }
        private void DisposePoint() {
            var point = _point; _point = null; _lastValid = null;
            if (point != null && !point.isDisposed) { point.RemoveFromParent(); point.Dispose(); }
        }
        public void Dispose() { try { Restore(); } finally { DisposePoint(); } }
    }
}
