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

        internal void Show(string message, int fontSize = 20) {
            if (string.IsNullOrWhiteSpace(message)) { Hide(); return; }
            _fontSize = Mathf.Clamp(fontSize, 14, 34);
            Ensure();
            _message = message;
            _visible = true;
            if (_root != null) _root.visible = true;
            Layout();
        }

        internal void Tick() {
            if (!_visible) return;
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

            float width = Mathf.Clamp(_message.Length * _fontSize * .58f + 30f, 112f, 520f);
            float height = Mathf.Max(40f, _fontSize + 20f);
            _root.SetSize(width, height);
            if (_outline != null && !_outline.isDisposed) _outline.DrawRoundRect(width, height,
                new Color(.015f, .018f, .026f, .98f), new[] { 6f, 6f, 6f, 6f });
            if (_background != null && !_background.isDisposed) {
                _background.SetXY(2f, 2f);
                _background.DrawRoundRect(width - 4f, height - 4f,
                    new Color(.10f, .12f, .17f, .98f), new[] { 5f, 5f, 5f, 5f });
            }
            _label.text = _message;
            _label.color = Color.white;
            TextFormat format = _label.textFormat;
            format.size = _fontSize;
            format.bold = true;
            format.color = Color.white;
            _label.textFormat = format;
            _label.SetXY(12f, 3f);
            _label.SetSize(width - 24f, height - 6f);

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
