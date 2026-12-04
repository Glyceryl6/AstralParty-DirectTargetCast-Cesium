using System;
using System.Collections.Generic;
using CesiumLoader.SDK.Configuration;
using CesiumLoader.SDK.Inputs;
using CesiumLoader.SDK.Logging;
using Core;
using DirectTargetCast.Input;
using FairyGUI;
using UI;
using UnityEngine;

namespace DirectTargetCast.Framework.Settings {
    // Native settings group adapted from SmartScreenshots (Glyceryl6).
    // Separate config, common group naming/reflow; no dependency on another Mod.
    internal sealed class NativeHotkeyGroup : IDisposable {
        internal const string Key = "skills.shortcut";
        internal const string PanelToggleKey = "cards.panel.toggleShortcut";
        private const string GroupName = "Cesium.NativeHotkeys.direct-target-cast";
        private readonly ModConfig _config;
        private readonly Action _changed;
        private UISetting_Com_BindingList? _group;
        private UISetting_Com_BindingView? _view;
        private UISetting_Com_ButtonBind? _capture;
        private string? _captureKey;
        private readonly Dictionary<UISetting_Com_ButtonBind, string> _rowKeys = new Dictionary<UISetting_Com_ButtonBind, string>();
        private bool _ignoreCaptureFrame, _stageBound, _warned;
        private KeyCode[]? _keys;

        internal NativeHotkeyGroup(ModConfig config, Action changed) { _config = config; _changed = changed; }
        internal bool Capturing => _capture != null;
        internal static string Local(string cn, string tc, string en, string jp, string kr) {
            string text = GameSettings.GetDataForLanguage(en, jp, cn, tc, kr);
            return string.IsNullOrEmpty(text) ? cn : text;
        }

        internal void Tick() {
            if (!UIManager.hasInstance) { Clear(); return; }
            var setting = UIManager.inst.setting;
            if (setting == null || !setting.isShowing || !(setting.contentPane is UISettingWindow pane)) { Clear(); return; }
            if (pane.tab == null || pane.tab.selectedIndex != 5) { CancelCapture(); return; }
            var view = pane.com_Button?.bindingView;
            if (view == null || view.isDisposed) { Clear(); return; }
            if (_group == null || _group.isDisposed || _group.parent != view) {
                Clear();
                if (!TryCreate(view)) return;
            }
            Reflow(view);
            // A native shortcut edit must take precedence over our capture.
            if (pane.com_ButtonBinding_Win != null && pane.com_ButtonBinding_Win.visible) { CancelCapture(); return; }
            if (Capturing) CaptureInput(); else RefreshRow();
        }
        private bool TryCreate(UISetting_Com_BindingView view) {
            if (UIPackage.GetByName("Setting") == null) return false;
            try {
                _group = UISetting_Com_BindingList.CreateInstance();
                if (_group == null) return false;
                _view = view;
                _group.name = GroupName;
                _group.lable_title.title = Local("效果牌与技能指向施放", "效果牌與技能指向施放", "Direct Target Casting", "カード・スキル直接指定", "카드 및 스킬 직접 지정");
                _group.SetSize(view.com_other.width, _group.height);
                GList list = _group.binding_List;
                list.itemRenderer = RenderRow;
                list.numItems = 2;
                list.ResizeToFit();
                float height = Math.Max(_group.height, list.y + list.height + 42f);
                _group.SetSize(view.com_other.width, height);
                _group.bg.SetSize(_group.bg.width, Math.Max(1f, height - _group.bg.y));
                view.AddChild(_group);
                Reflow(view, true);
                Stage.inst.onTouchBegin.AddCapture(OnOutsidePress);
                _stageBound = true;
                return true;
            } catch (Exception ex) {
                Clear();
                if (!_warned) { _warned = true; SdkLog.Warn("DirectTargetCast", "原版按键分组无法显示：" + ex.Message); }
                return false;
            }
        }
        private void RenderRow(int index, GObject target) {
            if (!(target is UISetting_Com_BindingItem row)) return;
            string key = index == 0 ? Key : PanelToggleKey;
            row.txt_option.text = index == 0
                ? Local("技能瞄准", "技能瞄準", "Aim skill", "スキル照準", "스킬 조준")
                : Local("快捷手牌栏展开/收起", "快捷手牌欄展開/收合", "Toggle quick-card panel", "クイックカード欄の開閉", "빠른 카드 패널 전환");
            _rowKeys[row.binding_Item] = key;
            row.binding_Item.title.text = _config.GetString(key, index == 0 ? "G" : "F8");
            row.binding_Item.onClick.Set(OnRowClicked);
        }
        private void OnRowClicked(EventContext context) {
            if (!(context.sender is UISetting_Com_ButtonBind button) || !_rowKeys.TryGetValue(button, out var key)) return;
            _capture = button;
            _captureKey = key;
            _ignoreCaptureFrame = true;
            button.title.text = Local("按键（退格清除，Esc取消）", "按鍵（退格清除，Esc取消）", "Press key (Backspace clears, Esc cancels)", "キー入力 (Backspaceで解除、Escで取消)", "키 입력 (Backspace 해제, Esc 취소)");
        }
        private void OnOutsidePress(EventContext context) {
            // Cancel before another settings row starts capturing; never consume the click.
            if (_capture != null && _capture.displayObject != Stage.inst.touchTarget &&
                !(_capture.displayObject is Container container && container.IsAncestorOf(Stage.inst.touchTarget))) CancelCapture();
        }
        private void CaptureInput() {
            if (_ignoreCaptureFrame) { _ignoreCaptureFrame = false; return; }
            if (InputService.IsKeyDown(KeyCode.Escape)) { CancelCapture(); return; }
            if (InputService.IsKeyDown(KeyCode.Backspace)) { SaveCapture("None"); return; }
            if (_keys == null) {
                var keys = new List<KeyCode>();
                foreach (KeyCode key in Enum.GetValues(typeof(KeyCode))) if (HotkeyChord.IsSupportedPrimary(key)) keys.Add(key);
                _keys = keys.ToArray();
            }
            foreach (KeyCode key in _keys) {
                if (!InputService.IsKeyDown(key)) continue;
                if (GameSettings.GetKeyBoardType(key) != 0) {
                    _capture!.title.text = Local("原版键位已占用，请重选", "原版鍵位已占用，請重選", "Native key in use; choose another", "使用中のキーです", "이미 사용 중인 키입니다");
                    return;
                }
                string value = (Held(KeyCode.LeftControl, KeyCode.RightControl) ? "Ctrl+" : "") +
                    (Held(KeyCode.LeftShift, KeyCode.RightShift) ? "Shift+" : "") +
                    (Held(KeyCode.LeftAlt, KeyCode.RightAlt) ? "Alt+" : "") + HotkeyChord.DisplayKey(key);
                SaveCapture(value);
                return;
            }
        }
        private void SaveCapture(string value) {
            string? key = _captureKey;
            _capture = null;
            _captureKey = null;
            if (string.IsNullOrEmpty(key)) return;
            _config.Set(key, value);
            _config.Save();
            _changed(); // In-process save does not always trigger the SDK change notification.
            RefreshRow();
        }
        private void RefreshRow() {
            var list = _group?.binding_List;
            if (list == null || list.isDisposed) return;
            for (int i = 0; i < list.numChildren; i++) {
                if (!(list.GetChildAt(i) is UISetting_Com_BindingItem row) ||
                    !_rowKeys.TryGetValue(row.binding_Item, out var key)) continue;
                string value = _config.GetString(key, key == Key ? "G" : "F8");
                var chord = HotkeyChord.Parse(value);
                if (chord.ConflictsWithGame) value += Local("（冲突）", "（衝突）", " (conflict)", " (競合)", " (충돌)");
                if (row.binding_Item.title.text != value) row.binding_Item.title.text = value;
            }
        }
        private static bool Held(KeyCode left, KeyCode right) => InputService.IsKeyHeld(left) || InputService.IsKeyHeld(right);
        private static float Bottom(GObject obj) => obj.y + obj.height;
        private static void Reflow(UISetting_Com_BindingView view, bool force = false) {
            var groups = new List<GObject>();
            for (int i = 0; i < view.numChildren; i++) {
                GObject child = view.GetChildAt(i);
                if (child == null || child.isDisposed || child.name == null) continue;
                if (child.name.StartsWith("Cesium.NativeHotkeys.", StringComparison.Ordinal) ||
                    child.name.StartsWith("AstralProbe.Hotkeys.", StringComparison.Ordinal)) groups.Add(child);
            }
            groups.Sort((a, b) => StringComparer.Ordinal.Compare(a.name, b.name));
            float bottom = Math.Max(Math.Max(Bottom(view.com_camera), Bottom(view.com_game)), Math.Max(Bottom(view.com_video), Bottom(view.com_other)));
            bool moved = false;
            foreach (GObject group in groups) {
                float y = bottom + 16f;
                if (Math.Abs(group.x - view.com_other.x) > .1f || Math.Abs(group.y - y) > .1f) {
                    group.SetXY(view.com_other.x, y); moved = true;
                }
                bottom = y + group.height;
            }
            if (moved || force) view.EnsureBoundsCorrect();
        }
        private void CancelCapture() {
            if (_capture == null) return;
            _capture = null; _captureKey = null; _ignoreCaptureFrame = false;
            RefreshRow();
        }
        internal void Clear() {
            _capture = null; _captureKey = null; _rowKeys.Clear(); _ignoreCaptureFrame = false;
            if (_stageBound) { Stage.inst.onTouchBegin.RemoveCapture(OnOutsidePress); _stageBound = false; }
            var view = _view; _view = null;
            if (_group != null && !_group.isDisposed) { _group.RemoveFromParent(); _group.Dispose(); }
            _group = null;
            if (view != null && !view.isDisposed) Reflow(view, true);
        }
        public void Dispose() => Clear();
    }
}
