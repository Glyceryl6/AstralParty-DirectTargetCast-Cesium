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

    internal sealed class TargetRules {
        internal readonly Dictionary<int, TargetRule> Skills = new Dictionary<int, TargetRule>();

        internal TargetRules() {
            if (!CesiumJson.TryDeserialize(CompiledRules.Json, out object raw) ||
                !(raw is Dictionary<string, object> root) || !root.TryGetValue("schemaVersion", out var v) ||
                !(v is double version) || version != 1) throw new FormatException("target_rules.json schemaVersion");
            LoadSkills(root);
        }

        private void LoadSkills(Dictionary<string, object> root) {
            if (!root.TryGetValue("skills", out var section) || !(section is Dictionary<string, object> entries))
                throw new FormatException("target_rules.json: skills");
            foreach (var pair in entries) {
                if (!int.TryParse(pair.Key, out int id) || id <= 0 ||
                    !(pair.Value is Dictionary<string, object> entry) || !entry.TryGetValue("target", out var t) ||
                    !(t is string type) || (type != "player" && type != "monster" && type != "enemy") ||
                    !entry.TryGetValue("countParam", out var c) || !(c is double count) ||
                    count < -1 || count > int.MaxValue || count != Math.Floor(count))
                    throw new FormatException("target_rules.json: skills/" + pair.Key);
                Skills.Add(id, new TargetRule {
                    Kind = type == "player" ? TargetKind.Player : type == "enemy" ? TargetKind.Enemy : TargetKind.Monster,
                    CountParam = (int)count
                });
            }
        }
    }
}
