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
        private bool _wanted, _fault;
        private Vector2 _from, _to;

        internal void Update(GObject button) {
            if (_fault) return;
            try {
                var win = UIManager.inst.expression?.contentPane as UIExpressionWindow;
                if (win == null || win.isDisposed || !win.onStage) { Hide(); return; }
                _from = win.GlobalToLocal(button.LocalToGlobal(new Vector2(button.width * .5f, button.height * .5f)));
                _to = win.GlobalToLocal(Stage.inst.touchPosition);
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
                if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("未找到 1013 号标记连线特效");
                var obj = await SimpleSingletonProvider<GameObjectManager>.inst.ShowGameObject(key!, graph);
                // The skill may have ended or a new scene may have replaced this graph while loading.
                if (!ReferenceEquals(graph, _graph) || graph.isDisposed) return;
                _line = obj == null ? null : obj.GetComponent<LineRenderer>();
                if (_line == null) throw new InvalidOperationException("标记连线特效缺少 LineRenderer");
                _material = _line.material;
                graph.touchable = false;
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
        }
        internal void Hide() {
            _wanted = false;
            if (_line != null) _line.enabled = false;
            if (_graph != null && !_graph.isDisposed) _graph.visible = false;
        }
        private void Fault(Exception ex) {
            _fault = true;
            try { Dispose(); } catch (Exception) { }
            SdkLog.Warn("DirectTargetCast", "原版标记连线暂不可用，仍可瞄准和施放：" + ex.Message);
        }
        public void Dispose() {
            Hide();
            var graph = _graph; var material = _material;
            _graph = null; _window = null; _line = null; _material = null;
            try {
                if (graph != null && !graph.isDisposed) {
                    try { if (SimpleSingletonProvider<GameObjectManager>.hasInstance) SimpleSingletonProvider<GameObjectManager>.inst.Stop(graph); }
                    finally { graph.RemoveFromParent(); graph.Dispose(); }
                }
            } finally { if (material != null) UnityEngine.Object.Destroy(material); }
        }
    }
}
