using System;
using CesiumLoader.SDK.Configuration;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Mods;
using DirectTargetCast.Features;
using UnityEngine;

namespace DirectTargetCast {
    public sealed class DirectTargetCastMod : ModBase {
        private AimService? _service;
        private ModConfig? _config;
        public override string Name => "DirectTargetCast";
        public override string Version => "1.0.0";
        public override string Author => "Glyceryl6";
        public override string Description => "效果牌与主动技能直接指向目标施放。";

        public override void OnInitialize() {
            try {
                _config = Config;
                if (_config == null) return;
                _config.SetDefault("cards.enabled", true, ConfigDoc.Of("启用效果牌指向施放。", "啟用效果牌指向施放。", "Enable card targeting."));
                _config.SetDefault("skills.enabled", true, ConfigDoc.Of("启用主动技能指向施放。", "啟用主動技能指向施放。", "Enable skill targeting."));
                _config.SetDefault("skills.shortcutKey", (int)KeyCode.G, ConfigDoc.Of("瞄准技能快捷键（Unity KeyCode 数值，103=G，0=关闭）；与游戏键位冲突时不生效。", "瞄準技能快捷鍵（Unity KeyCode 數值，103=G，0=關閉）；與遊戲鍵位衝突時不生效。", "Skill aim Unity KeyCode number (103=G, 0=off). Conflicting native keys are ignored."));
                _config.SaveIfDirty();
                _service = new AimService(new TargetRules());
                OnConfigChanged();
            } catch (Exception ex) { SdkLog.Warn(Name, "初始化失败，保留原版操作：" + ex.Message); }
        }
        public override void OnConfigChanged() {
            if (_config == null || _service == null) return;
            var parsed = (KeyCode)_config.GetInt("skills.shortcutKey", (int)KeyCode.G);
            _service.Configure(_config.GetBool("cards.enabled", true), _config.GetBool("skills.enabled", true), parsed);
        }
        public override void OnUpdate() {
            if (_service == null) return;
            try { _service.Tick(); }
            catch (Exception ex) {
                SdkLog.Warn(Name, "快捷施放已暂停，保留原版操作：" + ex.Message);
                try { _service.Dispose(); } catch (Exception cleanup) { SdkLog.Warn(Name, cleanup.Message); }
                _service = null;
            }
        }
        public override void OnUnload() {
            try { _service?.Dispose(); } finally { _service = null; _config = null; }
        }
    }
}
