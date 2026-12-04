using System;
using CesiumLoader.SDK.Configuration;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Mods;
using DirectTargetCast.Features;
using DirectTargetCast.Framework.Settings;
using DirectTargetCast.Input;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DirectTargetCast {
    public sealed class DirectTargetCastMod : ModBase {
        private AimService? _service;
        private ModConfig? _config;
        private NativeHotkeyGroup? _hotkeys;
        private bool _configurationReady;
        private bool _serviceFault;
        private bool _settingsFault;
        private bool _configWarned;
        public override string Name => "DirectTargetCast";
        public override string Version => "1.4.5";
        public override string Author => "Glyceryl6";
        public override string Description => "效果牌按目标对象分类，快捷施放效果牌与主动技能。";

        public override void OnInitialize() {
            try { _service = new AimService(new TargetRules()); }
            catch (Exception ex) { _serviceFault = true; SdkLog.Warn(Name, "初始化失败，保留原版操作：" + ex.Message); }
            EnsureConfiguration();
        }
        private void EnsureConfiguration() {
            if (_configurationReady) return;
            try {
                // Use the SDK-owned ModConfig; retry if the context is not ready yet.
                var config = Config ?? (Context == null ? null : ModConfig.ForMod(Context));
                if (config == null) return;
                config.SetDefault("cards.enabled", true, ConfigDoc.Of("启用效果牌指向施放。", "啟用效果牌指向施放。", "Enable card targeting."));
                config.SetDefault("skills.enabled", true, ConfigDoc.Of("启用主动技能指向施放。", "啟用主動技能指向施放。", "Enable skill targeting."));
                config.SetDefault("cards.panel.enabled", true, ConfigDoc.Of("显示快捷效果牌面板。关闭后仍可使用原版手牌指向施放。", "顯示快捷效果牌面板。關閉後仍可使用原版手牌指向施放。", "Show the quick-card panel. Native hand-card targeting remains available when disabled."));
                // Older config.json files may be copied into the renamed Mod directory.
                var legacy = (KeyCode)config.GetInt("skills.shortcutKey", (int)KeyCode.B);
                string migrated = legacy == KeyCode.None ? "None" : HotkeyChord.IsSupportedPrimary(legacy) ? HotkeyChord.DisplayKey(legacy) : "G";
                config.SetDefault(NativeHotkeyGroup.Key, migrated, ConfigDoc.Of("技能瞄准快捷键，在游戏按键设置中修改（支持组合键、None）。", "技能瞄準快捷鍵，在遊戲按鍵設定中修改（支援組合鍵、None）。", "Skill aim shortcut; edit in the game's keyboard settings (chords and None supported)."));
                config.SetDefault(NativeHotkeyGroup.PanelToggleKey, "F8", ConfigDoc.Of("快捷手牌栏展开/收起快捷键，在游戏按键设置中修改。", "快捷手牌欄展開/收合快捷鍵，在遊戲按鍵設定中修改。", "Quick-card panel expand/collapse shortcut; edit in the game's keyboard settings."));
                config.SaveIfDirty();
                _config = config;
                ReloadConfiguration();
                _hotkeys = new NativeHotkeyGroup(config, ReloadConfiguration);
                _configurationReady = true;
            } catch (Exception ex) {
                if (!_configWarned) { _configWarned = true; SdkLog.Warn(Name, "SDK 配置初始化失败：" + ex.Message); }
            }
        }
        private void ReloadConfiguration() {
            if (_config == null || _service == null) return;
            _service.Configure(_config.GetBool("cards.enabled", true), _config.GetBool("skills.enabled", true),
                _config.GetString(NativeHotkeyGroup.Key, "G"), _config.GetBool("cards.panel.enabled", true),
                _config.GetString(NativeHotkeyGroup.PanelToggleKey, "F8"));
        }
        public override void OnConfigChanged() {
            EnsureConfiguration();
            ReloadConfiguration();
        }
        public override void OnUpdate() {
            if (!_configurationReady) { EnsureConfiguration(); if (!_configurationReady) return; }
            if (!_settingsFault && _hotkeys != null) {
                try { _hotkeys.Tick(); }
                catch (Exception ex) {
                    _settingsFault = true;
                    SdkLog.Warn(Name, "按键设置暂不可用，可通过 Mod 配置修改：" + ex.Message);
                    try { _hotkeys.Dispose(); } catch (Exception) { }
                    _hotkeys = null;
                }
            }
            if (_service == null || _serviceFault) return;
            try { _service.Tick(); }
            catch (Exception ex) {
                _serviceFault = true;
                SdkLog.Warn(Name, "快捷施放已暂停，保留原版操作：" + ex.Message);
                try { _service.Dispose(); } catch (Exception cleanup) { SdkLog.Warn(Name, cleanup.Message); }
                _service = null;
            }
        }
        private void ClearSettings() {
            try { _hotkeys?.Clear(); } catch (Exception ex) { SdkLog.Warn(Name, "按键设置清理失败：" + ex.Message); }
        }
        public override void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ClearSettings();
        public override void OnSceneUnloaded(Scene scene) => ClearSettings();
        public override void OnUnload() {
            ClearSettings(); _hotkeys = null;
            try { _service?.Dispose(); } finally { _service = null; _config = null; _configurationReady = false; }
        }
    }
}
