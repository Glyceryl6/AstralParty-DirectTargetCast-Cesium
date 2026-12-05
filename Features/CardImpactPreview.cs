using System;
using System.Text.RegularExpressions;
using GameLogic;
using UI;

namespace DirectTargetCast.Features {
    /// <summary>
    /// Estimates the immediate HP change from the live card description and the target's
    /// current combat state. This is display-only; the server remains authoritative.
    /// </summary>
    internal static class CardImpactPreview {
        private static readonly Regex DamageToken = new Regex(
            @"damage\s*=\s*(?:\[[^\]]+\]\s*)*([+-]?\d+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex HealToken = new Regex(
            @"\b(?:heal|healing|cure|recover|recovery|restore)\s*=\s*(?:\[[^\]]+\]\s*)*([+-]?\d+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex HpChangeToken = new Regex(
            @"\b(?:hp|health)\s*=\s*(?:\[[^\]]+\]\s*)*([+-]?\d+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ChineseDamage = new Regex(
            @"(?:造成|受到|使(?:目标)?受到|对目标造成)\s*(\d+)\s*(?:点)?\s*(?:伤害)",
            RegexOptions.CultureInvariant);
        private static readonly Regex ChineseHeal = new Regex(
            @"(?:回复|恢复|治疗|治愈)\s*(?:目标|自身|队友|友方)?\s*(\d+)\s*(?:点)?\s*(?:生命值?|HP|血量)?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ChineseHealAfterName = new Regex(
            @"(?:回复|恢复|治疗|治愈)\s*(?:目标|自身|队友|友方)?\s*(?:生命值?|HP|血量)\s*[：:]?\s*(\d+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private const int NinjaThrowingDarts = 50045;
        private const int PiercingGun = 50039;
        private const int MarkBuff = 10006;
        private const int ReverseScale = 10261101;
        private const int FragileCore = 10141101;
        private const int Ashes = 10531201;
        private const int StabilizationCore = 10551101;

        internal static string? Build(NativeContext native, Card action,
            UIHandCard_Button_Card handCard, BattlePlayerData target) {
            try {
                var self = native?.Self;
                if (self?.player == null || target?.player == null || action == null ||
                    handCard?.CardData == null) return null;

                bool isMonster = target.characterType == CharacterType.Monster;
                bool isFriendlyPlayer = target.characterType == CharacterType.Hero &&
                    target.player.TeamId == self.player.TeamId;
                if (!isMonster && !isFriendlyPlayer) return null;

                string description = action.CardDescription(self.player.Id, handCard.CardData) ?? string.Empty;
                int damage = ExtractValue(description, DamageToken, ChineseDamage);
                int healing = ExtractPositiveValue(description, HealToken, HpChangeToken, ChineseHeal, ChineseHealAfterName);

                // Card 21006 performs its selected-player healing with Params[1]. Its
                // localized description does not expose a numeric {heal=} token.
                if (healing <= 0 && handCard._config.Id == 21006 && handCard._config.Params.Count > 1)
                    healing = Math.Max(0, handCard._config.Params[1]);

                if (isMonster && damage > 0) {
                    // Mark is the native property buff registered as config ID 10006.
                    var markProperty = target.Property.MarkCount;
                    int markStacks = markProperty.buffId == MarkBuff
                        ? Math.Max(0, markProperty.property.Value) : 0;
                    int chipBonus = 0;
                    if (HasRelic(self, NinjaThrowingDarts)) chipBonus += markStacks;
                    if (HasRelic(self, PiercingGun)) chipBonus += Math.Max(0, target.Property.DEF.Value);

                    // Mark itself contributes one extra damage whenever at least one
                    // mark is present, independently of the number of mark stacks.
                    int markBonus = markStacks > 0 ? 1 : 0;
                    int fragileBonus = GetBuffProgress(target, FragileCore);
                    int mitigation = GetBuffProgress(target, ReverseScale) * 2 +
                        GetBuffProgress(target, Ashes) + GetBuffProgress(target, StabilizationCore);
                    int estimatedDamage = Math.Max(0, damage + chipBonus + markBonus + fragileBonus - mitigation);
                    return "[color=#FF7777]预计伤害：" + estimatedDamage + "[/color]";
                }

                if (isFriendlyPlayer && healing > 0) {
                    int missingHp = Math.Max(0, target.Property.maxHP - target.Property.HP.Value);
                    int estimatedHealing = Math.Min(healing, missingHp);
                    return "[color=#72EB86]" + Lang.Format("impact_healing", estimatedHealing) + "[/color]";
                }
            } catch (Exception) {
                // A missing description token or optional runtime field must never
                // interrupt the original card targeting / use flow.
            }
            return null;
        }

        private static int ExtractValue(string description, params Regex[] patterns) {
            foreach (var pattern in patterns) {
                var matches = pattern.Matches(description);
                if (matches.Count == 0) continue;
                int total = 0;
                foreach (Match match in matches) {
                    if (match.Groups.Count < 2 || !int.TryParse(match.Groups[1].Value, out int value)) continue;
                    total += Math.Abs(value);
                }
                if (total > 0) return total;
            }
            return 0;
        }

        private static int ExtractPositiveValue(string description, params Regex[] patterns) {
            foreach (var pattern in patterns) {
                var matches = pattern.Matches(description);
                if (matches.Count == 0) continue;
                int total = 0;
                foreach (Match match in matches) {
                    if (match.Groups.Count < 2 || !int.TryParse(match.Groups[1].Value, out int value)) continue;
                    if (value > 0) total += value;
                }
                if (total > 0) return total;
            }
            return 0;
        }

        private static bool HasRelic(BattlePlayerData player, int relicId) {
            var selected = player.player?.SelectedRelics;
            return selected != null && selected.TryGetValue(relicId, out bool active) && active;
        }

        private static int GetBuffProgress(BattlePlayerData target, int buffId) {
            var buff = target.buffContainer?.GetBuff(buffId);
            return Math.Max(0, buff?.Progress ?? 0);
        }
    }
}
