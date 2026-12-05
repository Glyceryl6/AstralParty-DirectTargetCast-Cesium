using System;
using System.Collections.Generic;
using System.Globalization;
using CesiumLoader.SDK.Configuration;
using Core;

namespace DirectTargetCast {
    // Minecraft-style flat translation keys. JSON is compiled into strings at build
    // time and parsed once using the same SDK parser as target_rules.json. This avoids
    // manifest resource stream / filesystem differences on IL2CPP + HybridCLR.
    internal static class Lang {
        private static readonly Dictionary<string, object> Zh = Parse(CompiledLanguages.zh_cn);
        private static readonly Dictionary<string, object> Tw = Parse(CompiledLanguages.zh_tw);
        private static readonly Dictionary<string, object> En = Parse(CompiledLanguages.en_us);
        private static readonly Dictionary<string, object> Ja = Parse(CompiledLanguages.ja_jp);
        private static readonly Dictionary<string, object> Ko = Parse(CompiledLanguages.ko_kr);

        internal static string Code {
            get {
                switch (GameSettings.languageType) {
                    case LanguageType.TraditionalChinese: return "zh_tw";
                    case LanguageType.English: return "en_us";
                    case LanguageType.Japanese: return "ja_jp";
                    case LanguageType.Korean: return "ko_kr";
                    default: return "zh_cn";
                }
            }
        }
        private static Dictionary<string, object> Parse(string json) {
            try {
                if (CesiumJson.TryDeserialize(json, out object raw) && raw is Dictionary<string, object> map)
                    return map;
            } catch (Exception) { }
            return new Dictionary<string, object>();
        }
        private static Dictionary<string, object> Select(string language) {
            switch (language) {
                case "zh_tw": return Tw;
                case "en_us": return En;
                case "ja_jp": return Ja;
                case "ko_kr": return Ko;
                default: return Zh;
            }
        }
        private static string? Find(Dictionary<string, object> map, string key) =>
            map.TryGetValue(key, out var raw) && raw is string value && !string.IsNullOrWhiteSpace(value) ? value : null;
        internal static string For(string language, string key) => Find(Select(language), key) ?? Find(Zh, key) ?? Find(En, key) ?? key;
        internal static string Get(string key) => For(Code, key);
        internal static string Format(string key, params object[] args) {
            try { return string.Format(CultureInfo.InvariantCulture, Get(key), args); }
            catch (FormatException) {
                try { return string.Format(CultureInfo.InvariantCulture, For("zh_cn", key), args); }
                catch (FormatException) { return key; }
            }
        }
    }
}
