using System;
using CesiumLoader.SDK.Logging;
using Core;
using Core.Unit;
using FairyGUI;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Own copies of the native land hover effect and land information pane.
    /// Native PlatformFrame mouse-exit callbacks cannot hide these copies.</summary>
    internal sealed class LandAimVisual : IDisposable {
        private static readonly Color InvalidColor = new Color(1f, .16f, .18f, 1f);
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private UnitLand? _land;
        private bool _valid;
        private int _generation;
        private float _hoverSince;
        private Effect? _effect;
        private Renderer? _renderer;
        private MaterialPropertyBlock? _savedBlock;
        private UIBattleLandTipWindow? _tip;
        private UIPackage? _tipPackage;
        private bool _loadingTip, _tipFault, _effectFault;
        private int _tipGeneration = -1;

        internal void Update(UnitLand? land, bool valid) {
            if (land == null) { Clear(); return; }
            if (_land != land) {
                Clear();
                _land = land;
                _hoverSince = Time.unscaledTime;
                _valid = valid;
                if (!_effectFault) LoadEffect(land, _generation);
                ApplyInvalidColor();
            } else if (_valid != valid) {
                // Validity changes never restart the hover effect or the tip timer.
                RestoreColor();
                _valid = valid;
                ApplyInvalidColor();
            }
            // The real PlatformFrame tooltip waits one second. Use the same delay,
            // with no delayed hide: the selection owns its own lifetime.
            if (Time.unscaledTime - _hoverSince >= 1f) UpdateTip();
        }

        private async void LoadEffect(UnitLand land, int generation) {
            Effect? effect = null;
            try {
                // Same native effect ID and call used by PlatformFrame.ShowLandSelectedEffect.
                effect = await land.PlayById(8000100, Vector3.zero, Quaternion.identity);
                if (generation != _generation || _land != land || land == null) return;
                _effect = effect;
                effect = null;
            } catch (Exception ex) {
                if (generation == _generation) {
                    _effectFault = true;
                    SdkLog.Warn("DirectTargetCast", Lang.Get("log_land_effect_unavailable") + ex.Message);
                }
            } finally { ReleaseEffect(effect); }
        }

        private void ApplyInvalidColor() {
            if (_valid || _land == null) return;
            var frame = _land.GetComponentInChildren<PlatformFrame>();
            var renderer = frame?.Stamp == null ? null : frame.Stamp.GetComponent<Renderer>();
            if (renderer == null) return;
            var saved = new MaterialPropertyBlock();
            var red = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(saved);
            renderer.GetPropertyBlock(red);
            _renderer = renderer; _savedBlock = saved;
            red.SetColor(EmissionColorId, InvalidColor);
            red.SetColor(Shader.PropertyToID("_Color"), InvalidColor);
            renderer.SetPropertyBlock(red);
        }

        private void RestoreColor() {
            var renderer = _renderer; var block = _savedBlock;
            _renderer = null; _savedBlock = null;
            try { if (renderer != null && block != null) renderer.SetPropertyBlock(block); } catch (Exception) { }
        }

        private void UpdateTip() {
            if (_tipFault || _land == null) return;
            try {
                var root = GRoot.inst;
                if (root == null) return;
                var package = UIPackage.GetByName("BattleLandTip");
                if (package == null) {
                    if (!_loadingTip) LoadTipPackage();
                    return;
                }
                if (_loadingTip) return;
                if (_tip == null || _tip.isDisposed || !ReferenceEquals(_tip.parent, root) ||
                    !ReferenceEquals(package, _tipPackage)) {
                    DisposeTip();
                    _tip = UIBattleLandTipWindow.CreateInstance();
                    if (_tip == null) throw new InvalidOperationException(Lang.Get("error_land_tip_create"));
                    _tipPackage = package;
                    _tip.name = "DirectTargetCast.LandAimTip";
                    _tip.visible = false;
                    _tip.sortingOrder = 3099;
                    DisableInput(_tip);
                    root.AddChild(_tip);
                }
                if (_tipGeneration != _generation) {
                    if (!StaticConfigure.Land.InfoDict.TryGetValue((int)_land.LandType, out var config) ||
                        !(_tip.com_land is UICom_LandCard card)) { _tip.visible = false; return; }
                    // Same fields as BattleLandTipWindow.ShowLandTips. No Window.Show,
                    // focus changes, popup-stack operations or native hover callbacks.
                    _tip.showType.selectedIndex = 0;
                    card.loader_FrontCard.url = config.LandIcon;
                    card.txt_Name.text = config.NameID.GetLocal(UIStringType.Land);
                    card.txt_Content.text = config.DescriptionID.GetLocal(UIStringType.Land);
                    DisableInput(_tip);
                    _tipGeneration = _generation;
                }
                if (_tip.width != root.width || _tip.height != root.height) _tip.SetSize(root.width, root.height);
                _tip.SetXY(0f, 0f);
                _tip.visible = true;
            } catch (Exception ex) { TipFault(ex); }
        }

        private async void LoadTipPackage() {
            _loadingTip = true;
            int generation = _generation;
            try {
                // The native BaseWindow uses AddPackageAsync as well. Do not remove
                // the shared package; the stock land tooltip also owns its lifetime.
                await UIPackage.AddPackageAsync("BattleLandTip", string.Empty);
            } catch (Exception ex) {
                if (generation == _generation) TipFault(ex);
            } finally { _loadingTip = false; }
        }

        private static void DisableInput(GObject obj) {
            obj.touchable = false;
            if (obj is GComponent component) {
                component.opaque = false;
                for (int i = 0; i < component.numChildren; i++) DisableInput(component.GetChildAt(i));
            }
        }

        private void TipFault(Exception ex) {
            _tipFault = true;
            DisposeTip();
            SdkLog.Warn("DirectTargetCast", Lang.Get("log_land_tip_unavailable") + ex.Message);
        }

        private static void ReleaseEffect(Effect? effect) {
            try { if (effect != null && effect.IsActive) effect.ReleaseEffect(); } catch (Exception) { }
        }

        internal void Clear() {
            if (_land == null && _effect == null && _renderer == null && _tipGeneration == -1) return;
            ++_generation;
            _land = null;
            _tipGeneration = -1;
            var effect = _effect; _effect = null;
            ReleaseEffect(effect);
            RestoreColor();
            if (_tip != null && !_tip.isDisposed) _tip.visible = false;
        }

        private void DisposeTip() {
            var tip = _tip;
            _tip = null; _tipPackage = null; _tipGeneration = -1;
            if (tip != null && !tip.isDisposed) { tip.RemoveFromParent(); tip.Dispose(); }
        }

        public void Dispose() {
            Clear();
            ++_generation;
            DisposeTip();
            _tipFault = false; _effectFault = false;
        }
    }
}
