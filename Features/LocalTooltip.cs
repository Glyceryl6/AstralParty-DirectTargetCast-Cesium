using System;
using FairyGUI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Small local tooltip that does not depend on UIConfig.tooltipsWin.</summary>
    internal sealed class LocalTooltip : IDisposable {
        private GComponent? _root;
        private GGraph? _outline;
        private GGraph? _background;
        private GTextField? _label;
        private string _message = string.Empty;
        private bool _visible;
        private int _fontSize = 20;
        private string? _measuredMessage;
        private int _measuredFontSize;
        private float _measuredRootWidth;
        private float _measuredRootHeight;

        internal void Show(string message, int fontSize = 20) {
            if (string.IsNullOrWhiteSpace(message)) { Hide(); return; }
            _fontSize = Mathf.Clamp(fontSize, 14, 34);
            Ensure();
            _message = message;
            _visible = true;
            if (_root != null) _root.visible = true;
            Layout();
        }

        internal void Tick(string? message = null) {
            if (!_visible) return;
            if (message != null) {
                if (string.IsNullOrWhiteSpace(message)) { Hide(); return; }
                _message = message;
            }
            Ensure();
            Layout();
        }

        internal void Hide() {
            _visible = false;
            if (_root != null && !_root.isDisposed) _root.visible = false;
        }

        private void Ensure() {
            var owner = GRoot.inst;
            if (owner == null) return;
            if (_root != null && !_root.isDisposed && ReferenceEquals(_root.parent, owner)) return;
            DisposeRoot();

            var root = new GComponent {
                name = "DirectTargetCast.LocalTooltip",
                touchable = false,
                opaque = false,
                visible = _visible
            };
            root.SetSize(120f, 40f);
            root.sortingOrder = 32760;

            var outline = new GGraph { touchable = false };
            outline.DrawRoundRect(120f, 40f, new Color(.015f, .018f, .026f, .98f),
                new[] { 6f, 6f, 6f, 6f });
            root.AddChild(outline);

            var background = new GGraph { touchable = false };
            background.DrawRoundRect(116f, 36f, new Color(.10f, .12f, .17f, .98f),
                new[] { 5f, 5f, 5f, 5f });
            background.SetXY(2f, 2f);
            root.AddChild(background);

            var label = new GTextField {
                name = "DirectTargetCast.LocalTooltipText",
                touchable = false,
                autoSize = AutoSizeType.None,
                singleLine = true,
                align = AlignType.Left,
                verticalAlign = VertAlignType.Middle,
                color = Color.white
            };
            TextFormat format = label.textFormat;
            format.size = _fontSize;
            format.bold = true;
            format.color = Color.white;
            label.textFormat = format;
            label.SetXY(12f, 3f);
            label.SetSize(96f, Mathf.Max(24f, _fontSize + 10f));
            root.AddChild(label);

            owner.AddChild(root);
            _root = root;
            _outline = outline;
            _background = background;
            _label = label;
        }

        private void Layout() {
            if (_root == null || _root.isDisposed || _label == null || _label.isDisposed) return;
            var owner = GRoot.inst;
            if (owner == null) return;

            // Measure actual glyphs with FairyGUI, not a Latin-character width
            // estimate. At 28px Chinese text was clipped before the target type.
            if (_measuredMessage != _message || _measuredFontSize != _fontSize ||
                _measuredRootWidth != owner.width || _measuredRootHeight != owner.height) {
                TextFormat format = _label.textFormat;
                format.size = _fontSize;
                format.bold = true;
                format.color = Color.white;
                _label.textFormat = format;
                // Start with an unconstrained native measurement. Some builds keep the
                // preceding fixed width while changing autoSize, so also allow one em per
                // CJK character (and a generous Latin estimate) as a lower bound.
                _label.singleLine = true;
                _label.autoSize = AutoSizeType.Both;
                _label.text = _message;
                float estimated = 8f;
                foreach (char c in _message) estimated += _fontSize * (c > 127 ? 1.1f : .72f);
                float naturalWidth = Mathf.Max(_label.textWidth + 8f, estimated);
                float maxWidth = Mathf.Max(32f, Mathf.Min(760f, owner.width - 8f));
                float measuredWidth = Mathf.Min(maxWidth, Mathf.Max(112f, naturalWidth + 24f));
                float labelWidth = Mathf.Max(8f, measuredWidth - 24f);

                // Set the real width before reassigning text. Keep native auto-height
                // enabled: switching back to None can clip wrapped text at the old height.
                _label.autoSize = AutoSizeType.None;
                _label.singleLine = false;
                _label.SetSize(labelWidth, Mathf.Max(32f, _fontSize + 12f));
                _label.autoSize = AutoSizeType.Height;
                _label.text = _message;
                float measuredHeight = Mathf.Max(_fontSize + 20f, Mathf.Max(_label.height, _label.textHeight) + 14f);
                _label.SetXY(12f, 7f);
                _root.SetSize(measuredWidth, measuredHeight);
                if (_outline != null && !_outline.isDisposed) _outline.DrawRoundRect(measuredWidth, measuredHeight,
                    new Color(.015f, .018f, .026f, .98f), new[] { 6f, 6f, 6f, 6f });
                if (_background != null && !_background.isDisposed) {
                    _background.SetXY(2f, 2f);
                    _background.DrawRoundRect(measuredWidth - 4f, measuredHeight - 4f,
                        new Color(.10f, .12f, .17f, .98f), new[] { 5f, 5f, 5f, 5f });
                }
                _measuredMessage = _message;
                _measuredFontSize = _fontSize;
                _measuredRootWidth = owner.width;
                _measuredRootHeight = owner.height;
            }
            float width = _root.width;
            float height = _root.height;

            Vector2 point = owner.GlobalToLocal(Stage.inst.touchPosition);
            float x = point.x + 14f;
            float y = point.y + 20f;
            if (x + width > owner.width - 4f) x = point.x - width - 12f;
            if (y + height > owner.height - 4f) y = point.y - height - 12f;
            _root.SetXY(Mathf.Clamp(x, 4f, Mathf.Max(4f, owner.width - width - 4f)),
                Mathf.Clamp(y, 4f, Mathf.Max(4f, owner.height - height - 4f)));
            _root.sortingOrder = 32760;
            _root.visible = _visible;
        }

        private void DisposeRoot() {
            var root = _root;
            _root = null;
            _outline = null;
            _background = null;
            _label = null;
            _measuredMessage = null;
            if (root != null && !root.isDisposed) {
                try { root.RemoveFromParent(); root.Dispose(); } catch (Exception) { }
            }
        }

        public void Dispose() {
            _visible = false;
            DisposeRoot();
            _message = string.Empty;
        }
    }
}
