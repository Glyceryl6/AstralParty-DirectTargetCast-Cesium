using System;
using CesiumLoader.SDK.Configuration;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Mods;
using DirectTargetCast.Features;

namespace DirectTargetCast {
    public sealed class DirectTargetCastMod : ModBase {
        private AimService? _service;
        private EffectCardResultSkip? _effectCardResultSkip;
        private ModConfig? _config;
        private bool _configurationReady;
        private bool _serviceFault;
        private bool _configWarned;

        public override string Name => "DirectTargetCast";
        public override string Version => "1.8.1";
        public override string Author => "Glyceryl6";
        public override string Description => Lang.Get("mod_description");

        public override void OnInitialize() {
            _effectCardResultSkip = new EffectCardResultSkip();
            try { _service = new AimService(new TargetRules()); }
            catch (Exception ex) {
                _serviceFault = true;
                SdkLog.Warn(Name, Lang.Get("log_init_failed") + ex.Message);
            }
            EnsureConfiguration();
        }

        private void EnsureConfiguration() {
            if (_configurationReady) return;
            try {
                var config = Config ?? (Context == null ? null : ModConfig.ForMod(Context));
                if (config == null) return;
                config.SetDefault("cards.enabled", true, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_cards_enabled"),
                    Lang.For("zh_tw", "config_cards_enabled"),
                    Lang.For("en_us", "config_cards_enabled")));
                config.SetDefault("skills.enabled", true, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_skills_enabled"),
                    Lang.For("zh_tw", "config_skills_enabled"),
                    Lang.For("en_us", "config_skills_enabled")));
                config.SetDefault("cards.drag.monster_direct.enabled", true, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_monster_direct_drag"),
                    Lang.For("zh_tw", "config_monster_direct_drag"),
                    Lang.For("en_us", "config_monster_direct_drag")));
                config.SetDefault("cards.drag.teammate_direct.enabled", false, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_teammate_direct_drag"),
                    Lang.For("zh_tw", "config_teammate_direct_drag"),
                    Lang.For("en_us", "config_teammate_direct_drag")));
                config.SetDefault("cards.drag.monster_preselect.enabled", true, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_monster_preselect"),
                    Lang.For("zh_tw", "config_monster_preselect"),
                    Lang.For("en_us", "config_monster_preselect")));
                config.SetDefault("cards.skip_effect_result_animation", true, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_skip_effect_result_animation"),
                    Lang.For("zh_tw", "config_skip_effect_result_animation"),
                    Lang.For("en_us", "config_skip_effect_result_animation")));
                config.SetDefault("cards.skip_teammate_effect_result_animation", true, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_skip_teammate_effect_result_animation"),
                    Lang.For("zh_tw", "config_skip_teammate_effect_result_animation"),
                    Lang.For("en_us", "config_skip_teammate_effect_result_animation")));
                config.SetDefault("target.map_players.enabled", true, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_map_player_targets"),
                    Lang.For("zh_tw", "config_map_player_targets"),
                    Lang.For("en_us", "config_map_player_targets")));
                config.SetDefault("debug.world_selection", false, ConfigDoc.Of(
                    Lang.For("zh_cn", "config_world_diagnostics"),
                    Lang.For("zh_tw", "config_world_diagnostics"),
                    Lang.For("en_us", "config_world_diagnostics")));
                config.SaveIfDirty();
                _config = config;
                ReloadConfiguration();
                _configurationReady = true;
            } catch (Exception ex) {
                if (!_configWarned) {
                    _configWarned = true;
                    SdkLog.Warn(Name, Lang.Get("log_config_failed") + ex.Message);
                }
            }
        }

        private void ReloadConfiguration() {
            if (_config == null) return;
            _effectCardResultSkip?.Configure(
                _config.GetBool("cards.skip_effect_result_animation", true),
                _config.GetBool("cards.skip_teammate_effect_result_animation", true));
            if (_service == null) return;
            _service.Configure(
                _config.GetBool("cards.enabled", true),
                _config.GetBool("skills.enabled", true),
                _config.GetBool("cards.drag.monster_direct.enabled", true),
                _config.GetBool("cards.drag.teammate_direct.enabled", false),
                _config.GetBool("cards.drag.monster_preselect.enabled", true),
                _config.GetBool("debug.world_selection", false),
                _config.GetBool("target.map_players.enabled", true));
        }

        public override void OnConfigChanged() {
            EnsureConfiguration();
            ReloadConfiguration();
        }

        public override void OnUpdate() {
            if (!_configurationReady) {
                EnsureConfiguration();
                if (!_configurationReady) return;
            }
            try { _effectCardResultSkip?.Tick(); }
            catch (Exception ex) { SdkLog.Warn(Name, "效果牌快速结算功能出现异常：" + ex.Message); }
            if (_service == null || _serviceFault) return;
            try { _service.Tick(); }
            catch (Exception ex) {
                _serviceFault = true;
                SdkLog.Warn(Name, Lang.Get("log_cast_paused") + ex.Message);
                try { _service.Dispose(); }
                catch (Exception cleanup) { SdkLog.Warn(Name, cleanup.Message); }
                _service = null;
            }
        }

        public override void OnUnload() {
            try { _service?.Dispose(); }
            finally {
                _effectCardResultSkip?.Dispose();
                _effectCardResultSkip = null;
                _service = null;
                _config = null;
                _configurationReady = false;
            }
        }
    }
}
