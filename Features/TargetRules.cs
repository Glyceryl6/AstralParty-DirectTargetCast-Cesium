using System;
using System.Collections.Generic;
using CesiumLoader.SDK.Configuration;
using Google.Protobuf.Collections;

namespace DirectTargetCast.Features {
    internal enum TargetKind { Player, Monster, Enemy }

    internal sealed class TargetRule {
        internal TargetKind Kind;
        internal int CountParam;
        internal bool IsSingle(RepeatedField<int> parameters) => CountParam == -1 ||
            (CountParam >= 0 && parameters != null && CountParam < parameters.Count && parameters[CountParam] == 1);
    }

    internal sealed class TargetRules {
        internal readonly Dictionary<int, TargetRule> Cards = new Dictionary<int, TargetRule>();
        internal readonly Dictionary<int, TargetRule> Skills = new Dictionary<int, TargetRule>();

        internal TargetRules() {
            if (!CesiumJson.TryDeserialize(CompiledRules.Json, out object raw) ||
                !(raw is Dictionary<string, object> root) || !root.TryGetValue("schemaVersion", out var v) ||
                !(v is double version) || version != 1) throw new FormatException("target_rules.json schemaVersion");
            Load(root, "cards", Cards);
            Load(root, "skills", Skills);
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
    }
}
