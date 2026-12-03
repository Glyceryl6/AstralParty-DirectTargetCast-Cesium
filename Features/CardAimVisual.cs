using System;
using FairyGUI;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Temporary drag appearance only. Keep the native arrow and release rectangle.</summary>
    internal sealed class CardAimVisual : IDisposable {
        private UIHandCardPanel? _view;
        private GObject? _art;
        private DisplayObject? _zone;
        private float _artAlpha, _fadedAlpha, _zoneAlpha;
        private bool _zoneTouchable;

        internal void Begin(UIHandCardPanel view, UIHandCard_Button_Card card) {
            Restore();
            _view = view;
            // Run after HandCardPanel.DragStartEvent. Preserve geometry for native fallback.
            view.launchHotZone.selectedIndex = 0;
            _zone = view.hotZone.displayObject;
            _zoneAlpha = _zone.alpha;
            _zoneTouchable = _zone.touchable;
            _art = card.com_Card;
            _artAlpha = _art.alpha;
            _fadedAlpha = _artAlpha * .82f;
            KeepHidden();
        }
        internal void KeepHidden() {
            if (_view == null || _view.isDisposed) return;
            if (_view.launchHotZone.selectedIndex != 0) _view.launchHotZone.selectedIndex = 0;
            if (_zone != null && !_zone.isDisposed) { _zone.alpha = 0f; _zone.touchable = false; }
            if (_art != null && !_art.isDisposed) _art.alpha = _fadedAlpha;
        }
        internal void Restore(bool resumeNativeDrag = false) {
            var view = _view; var zone = _zone; var art = _art;
            _view = null; _zone = null; _art = null;
            if (art != null && !art.isDisposed && Mathf.Approximately(art.alpha, _fadedAlpha)) art.alpha = _artAlpha;
            if (zone != null && !zone.isDisposed) { zone.alpha = _zoneAlpha; zone.touchable = _zoneTouchable; }
            if (view != null && !view.isDisposed) view.launchHotZone.selectedIndex = resumeNativeDrag ? 1 : 0;
        }
        public void Dispose() => Restore();
    }
}
