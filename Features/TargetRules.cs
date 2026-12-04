using System;
using System.Collections.Generic;
using CesiumLoader.SDK.Configuration;

namespace DirectTargetCast.Features {
    internal enum TargetKind { Player, Monster, Enemy }

    internal sealed class TargetRule {
        internal TargetKind Kind;
        internal int CountParam;
        internal bool IsSingle(IList<int> parameters) => CountParam == -1 ||
            (CountParam >= 0 && parameters != null && CountParam < parameters.Count && parameters[CountParam] == 1);
    }

    internal sealed class LandTargetRule {
        internal int CountParam;
        internal int RangeParam;
        internal bool AddCardDistance;
        internal bool Building;

        internal bool IsSingle(IList<int> parameters) => CountParam == -1 ||
            (CountParam >= 0 && parameters != null && CountParam < parameters.Count && parameters[CountParam] == 1);

        internal int GetRange(IList<int> parameters, int cardDistanceBonus) {
            if (RangeParam < 0) return -1;
            if (parameters == null || RangeParam >= parameters.Count) throw new FormatException("地块卡牌缺少距离参数");
            return parameters[RangeParam] + (AddCardDistance ? cardDistanceBonus : 0);
        }
    }

    internal sealed class TargetRules {
        internal readonly Dictionary<int, TargetRule> Cards = new Dictionary<int, TargetRule>();
        internal readonly Dictionary<int, TargetRule> Skills = new Dictionary<int, TargetRule>();
        internal readonly Dictionary<int, LandTargetRule> LandCards = new Dictionary<int, LandTargetRule>();

        internal TargetRules() {
            if (!CesiumJson.TryDeserialize(CompiledRules.Json, out object raw) ||
                !(raw is Dictionary<string, object> root) || !root.TryGetValue("schemaVersion", out var v) ||
                !(v is double version) || version != 1) throw new FormatException("target_rules.json schemaVersion");
            Load(root, "cards", Cards);
            Load(root, "skills", Skills);
            LoadLandCards(root);
        }

        private static void Load(Dictionary<string, object> root, string key, Dictionary<int, TargetRule> result) {
            if (!root.TryGetValue(key, out var section) || !(section is Dictionary<string, object> entries))
                throw new FormatException("target_rules.json: " + key);
            foreach (var pair in entries) {
                if (!int.TryParse(pair.Key, out int id) || id <= 0 ||
                    !(pair.Value is Dictionary<string, object> entry) || !entry.TryGetValue("target", out var t) ||
                    !(t is string type) || (type != "player" && type != "monster" && (type != "enemy" || key != "skills")) ||
                    !entry.TryGetValue("countParam", out var c) || !(c is double count) ||
                    count < -1 || count > int.MaxValue || count != Math.Floor(count))
                    throw new FormatException("target_rules.json: " + key + "/" + pair.Key);
                result.Add(id, new TargetRule { Kind = type == "player" ? TargetKind.Player : type == "enemy" ? TargetKind.Enemy : TargetKind.Monster, CountParam = (int)count });
            }
        }

        private void LoadLandCards(Dictionary<string, object> root) {
            if (!root.TryGetValue("landCards", out var section) || !(section is Dictionary<string, object> entries))
                throw new FormatException("target_rules.json: landCards");
            foreach (var pair in entries) {
                if (!int.TryParse(pair.Key, out int id) || id <= 0 ||
                    !(pair.Value is Dictionary<string, object> entry) ||
                    !TryInt(entry, "countParam", out int countParam) || countParam < -1 ||
                    !TryInt(entry, "rangeParam", out int rangeParam) || rangeParam < -1 ||
                    !entry.TryGetValue("addCardDistance", out var addValue) || !(addValue is bool addCardDistance) ||
                    !entry.TryGetValue("building", out var buildingValue) || !(buildingValue is bool building))
                    throw new FormatException("target_rules.json: landCards/" + pair.Key);
                if (building && (rangeParam != -1 || addCardDistance))
                    throw new FormatException("target_rules.json: building range/" + pair.Key);
                LandCards.Add(id, new LandTargetRule {
                    CountParam = countParam,
                    RangeParam = rangeParam,
                    AddCardDistance = addCardDistance,
                    Building = building
                });
            }
        }

        private static bool TryInt(Dictionary<string, object> entry, string key, out int value) {
            value = 0;
            if (!entry.TryGetValue(key, out var raw) || !(raw is double number) ||
                number < -1 || number > int.MaxValue || number != Math.Floor(number)) return false;
            value = (int)number;
            return true;
        }
    }
}
