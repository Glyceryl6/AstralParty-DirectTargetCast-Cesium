using System;
using CesiumLoader.SDK.Logging;
using FairyGUI;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Own instance of the stock mark-line effect; never enters mark mode.</summary>
    internal sealed class SkillAimLine : IDisposable {
        private UIExpressionWindow? _window;
        private GGraph? _graph;
        private LineRenderer? _line;
        private Material? _material;
        private Color _stockStartColor = Color.white, _stockEndColor = Color.white, _stockMaterialColor = Color.white;
        private bool _hasStockMaterialColor, _invalid, _wanted, _fault;
        private Vector2 _from, _to;

        internal void Update(GObject button) {
            if (_fault) return;
            try { Update(Targeting.ScreenPoint(button, button.width * .5f, button.height * .5f), Stage.inst.touchPosition); }
            catch (Exception ex) { Fault(ex); }
        }

        // A world selection connects two fixed UI/world projections rather than the mouse.
        internal void Update(Vector2 from, Vector2 to) {
            if (_fault) return;
            try {
                var win = UIManager.inst.expression?.contentPane as UIExpressionWindow;
                if (win == null || win.isDisposed || !win.onStage) { Hide(); return; }
                _from = win.GlobalToLocal(from);
                _to = win.GlobalToLocal(to);
                if (!ReferenceEquals(win, _window) || _graph == null || _graph.isDisposed) {
                    Dispose();
                    _window = win;
                    var stock = win.graph_Line;
                    _graph = new GGraph { name = "DirectTargetCastNativeAimLine", touchable = false };
                    _graph.SetSize(stock.width, stock.height);
                    _graph.SetPivot(stock.pivotX, stock.pivotY, stock.pivotAsAnchor);
                    _graph.SetXY(stock.x, stock.y);
                    _graph.SetScale(stock.scaleX, stock.scaleY);
                    // Same coordinate space and layer as ExpressionWindow's stock mark effect.
                    win.AddChildAt(_graph, win.GetChildIndex(stock) + 1);
                    _wanted = true;
                    Load(_graph);
                }
                _wanted = true;
                Draw();
            } catch (Exception ex) { Fault(ex); }
        }
        private async void Load(GGraph graph) {
            try {
                // Native ExpressionWindow.TryShowUILine uses this exact prefab.
                string? key = 1013.GetEffectDataConfigure()?.EffectName;
                if (string.IsNullOrEmpty(key)) throw new InvalidOperationException(Lang.Get("error_line_asset_missing"));
                var obj = await SimpleSingletonProvider<GameObjectManager>.inst.ShowGameObject(key!, graph);
                // The skill may have ended or a new scene may have replaced this graph while loading.
                if (!ReferenceEquals(graph, _graph) || graph.isDisposed) return;
                _line = obj == null ? null : obj.GetComponent<LineRenderer>();
                if (_line == null) throw new InvalidOperationException(Lang.Get("error_line_renderer_missing"));
                _stockStartColor = _line.startColor;
                _stockEndColor = _line.endColor;
                _material = _line.material;
                if (_material != null && _material.HasProperty("_Color")) {
                    _stockMaterialColor = _material.GetColor("_Color");
                    _hasStockMaterialColor = true;
                }
                graph.touchable = false;
                ApplyColor();
                Draw();
            } catch (Exception ex) { if (ReferenceEquals(graph, _graph)) Fault(ex); }
        }
        private void Draw() {
            if (_line == null || _graph == null || _graph.isDisposed) return;
            _graph.visible = _wanted;
            _line.enabled = _wanted;
            if (!_wanted) return;
            var a = new Vector3(_from.x, -_from.y, 0f);
            var b = new Vector3(_to.x, -_to.y, 0f);
            _line.SetPosition(0, a); _line.SetPosition(1, b);
            if (_material != null) _material.SetTextureScale(Shader.PropertyToID("_MainTex"), new Vector2((a - b).magnitude * .2f, 0f));
            ApplyColor();
        }
        internal void SetInvalid(bool invalid) {
            if (_invalid == invalid) return;
            _invalid = invalid;
            ApplyColor();
        }
        private void ApplyColor() {
            if (_line == null) return;
            if (_invalid) {
                var red = new Color(1f, .035f, .055f, 1f);
                _line.startColor = red;
                _line.endColor = red;
                if (_material != null && _material.HasProperty("_Color")) _material.SetColor("_Color", red);
            } else {
                _line.startColor = _stockStartColor;
                _line.endColor = _stockEndColor;
                if (_material != null && _hasStockMaterialColor) _material.SetColor("_Color", _stockMaterialColor);
            }
        }
        internal void Hide() {
            _wanted = false;
            _invalid = false;
            ApplyColor();
            if (_line != null) _line.enabled = false;
            if (_graph != null && !_graph.isDisposed) _graph.visible = false;
        }
        private void Fault(Exception ex) {
            _fault = true;
            try { Dispose(); } catch (Exception) { }
            SdkLog.Warn("DirectTargetCast", Lang.Get("log_line_unavailable") + ex.Message);
        }
        public void Dispose() {
            Hide();
            var graph = _graph; var material = _material;
            _graph = null; _window = null; _line = null; _material = null;
            _invalid = false; _hasStockMaterialColor = false;
            try {
                if (graph != null && !graph.isDisposed) {
                    try { if (SimpleSingletonProvider<GameObjectManager>.hasInstance) SimpleSingletonProvider<GameObjectManager>.inst.Stop(graph); }
                    finally { graph.RemoveFromParent(); graph.Dispose(); }
                }
            } finally { if (material != null) UnityEngine.Object.Destroy(material); }
        }
    }
}
