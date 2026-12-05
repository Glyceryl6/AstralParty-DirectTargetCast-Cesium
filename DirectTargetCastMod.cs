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
        public override string Version => "1.5.1";
        public override string Author => "Glyceryl6";
        public override string Description => Lang.Get("mod_description");

        public override void OnInitialize() {
            try { _service = new AimService(new TargetRules()); }
            catch (Exception ex) { _serviceFault = true; SdkLog.Warn(Name, Lang.Get("log_init_failed") + ex.Message); }
            EnsureConfiguration();
        }
        private void EnsureConfiguration() {
            if (_configurationReady) return;
            try {
                // Use the SDK-owned ModConfig; retry if the context is not ready yet.
                var config = Config ?? (Context == null ? null : ModConfig.ForMod(Context));
                if (config == null) return;
                config.SetDefault("cards.enabled", true, ConfigDoc.Of(Lang.For("zh_cn", "config_cards_enabled"), Lang.For("zh_tw", "config_cards_enabled"), Lang.For("en_us", "config_cards_enabled")));
                config.SetDefault("skills.enabled", true, ConfigDoc.Of(Lang.For("zh_cn", "config_skills_enabled"), Lang.For("zh_tw", "config_skills_enabled"), Lang.For("en_us", "config_skills_enabled")));
                config.SetDefault("cards.panel.enabled", true, ConfigDoc.Of(Lang.For("zh_cn", "config_card_panel_enabled"), Lang.For("zh_tw", "config_card_panel_enabled"), Lang.For("en_us", "config_card_panel_enabled")));
                config.SetDefault("cards.drag.monster_direct.enabled", true, ConfigDoc.Of(Lang.For("zh_cn", "config_monster_direct_drag"), Lang.For("zh_tw", "config_monster_direct_drag"), Lang.For("en_us", "config_monster_direct_drag")));
                config.SetDefault("cards.drag.monster_preselect.enabled", true, ConfigDoc.Of(Lang.For("zh_cn", "config_monster_preselect"), Lang.For("zh_tw", "config_monster_preselect"), Lang.For("en_us", "config_monster_preselect")));
                // Older config.json files may be copied into the renamed Mod directory.
                var legacy = (KeyCode)config.GetInt("skills.shortcutKey", (int)KeyCode.B);
                string migrated = legacy == KeyCode.None ? "None" : HotkeyChord.IsSupportedPrimary(legacy) ? HotkeyChord.DisplayKey(legacy) : "G";
                config.SetDefault(NativeHotkeyGroup.Key, migrated, ConfigDoc.Of(Lang.For("zh_cn", "config_skill_shortcut"), Lang.For("zh_tw", "config_skill_shortcut"), Lang.For("en_us", "config_skill_shortcut")));
                config.SetDefault(NativeHotkeyGroup.PanelToggleKey, "F8", ConfigDoc.Of(Lang.For("zh_cn", "config_panel_shortcut"), Lang.For("zh_tw", "config_panel_shortcut"), Lang.For("en_us", "config_panel_shortcut")));
                config.SaveIfDirty();
                _config = config;
                ReloadConfiguration();
                _hotkeys = new NativeHotkeyGroup(config, ReloadConfiguration);
                _configurationReady = true;
            } catch (Exception ex) {
                if (!_configWarned) { _configWarned = true; SdkLog.Warn(Name, Lang.Get("log_config_failed") + ex.Message); }
            }
        }
        private void ReloadConfiguration() {
            if (_config == null || _service == null) return;
            _service.Configure(_config.GetBool("cards.enabled", true), _config.GetBool("skills.enabled", true),
                _config.GetString(NativeHotkeyGroup.Key, "G"), _config.GetBool("cards.panel.enabled", true),
                _config.GetString(NativeHotkeyGroup.PanelToggleKey, "F8"),
                _config.GetBool("cards.drag.monster_direct.enabled", true),
                _config.GetBool("cards.drag.monster_preselect.enabled", true));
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
                    SdkLog.Warn(Name, Lang.Get("log_hotkey_unavailable") + ex.Message);
                    try { _hotkeys.Dispose(); } catch (Exception) { }
                    _hotkeys = null;
                }
            }
            if (_service == null || _serviceFault) return;
            try { _service.Tick(); }
            catch (Exception ex) {
                _serviceFault = true;
                SdkLog.Warn(Name, Lang.Get("log_cast_paused") + ex.Message);
                try { _service.Dispose(); } catch (Exception cleanup) { SdkLog.Warn(Name, cleanup.Message); }
                _service = null;
            }
        }
        private void ClearSettings() {
            try { _hotkeys?.Clear(); } catch (Exception ex) { SdkLog.Warn(Name, Lang.Get("log_hotkey_cleanup_failed") + ex.Message); }
        }
        public override void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ClearSettings();
        public override void OnSceneUnloaded(Scene scene) => ClearSettings();
        public override void OnUnload() {
            ClearSettings(); _hotkeys = null;
            try { _service?.Dispose(); } finally { _service = null; _config = null; _configurationReady = false; }
        }
    }
}
