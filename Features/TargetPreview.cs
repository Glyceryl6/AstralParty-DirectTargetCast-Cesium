using System;
using System.Collections.Generic;
using System.Text;
using CesiumLoader.SDK.Logging;
using Core;
using Core.Unit;
using FairyGUI;
using FairyGUI.Utils;
using UI;
using Tools;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Separate instance of the stock mark preview; no chat/mark callbacks.</summary>
    internal sealed class TargetPreview : IDisposable {
        private UIExpression_Com_Preview? _hud;
        private GTextField? _label;
        private GTextField? _statusLabel;
        private GTextField? _impactLabel;
        private GObject? _background;
        private string? _lastText;
        private float _baseHudWidth, _baseHudHeight;
        private float _baseBackgroundX, _baseBackgroundY;
        private float _baseLabelX, _baseLabelY, _baseLabelWidth, _baseLabelHeight;
        private float _baseLabelRightPadding, _baseLabelBottomPadding;
        private readonly MonsterTargetInfoPreview _monsterInfo = new MonsterTargetInfoPreview();
        private bool _fault;

        internal void Update(NativeContext native, long targetId, int nameId, UIStringType nameType, int actionId,
            Vector2? aimPoint = null, bool showMonsterInfo = false, bool unavailable = false,
            string? impactText = null) {
            if (targetId == 0 || _fault) { Hide(); return; }
            try {
                var target = native.Logic?.battle.GetPlayerDataById(targetId);
                if (target?.player == null) { Hide(); return; }
                if (!EnsurePreview()) { _monsterInfo.Hide(); return; }
                string targetName = CharacterHandle.GetCharacterName(target.player.characterConfig.Id, target.characterType);
                if (target.characterType == CharacterType.Monster) targetName += " (" + target.player.Hero.MonsterIndex + ")";
                string formattedTarget = PlainName(string.IsNullOrWhiteSpace(targetName) ? targetId.ToString() : targetName);
                if (target.characterType != CharacterType.Monster) {
                    string nick = target.player.GetNick();
                    if (!string.IsNullOrWhiteSpace(nick)) {
                        string formattedNick = FormatNickname(nick, out bool hasText);
                        if (hasText) formattedTarget = formattedNick;
                    }
                }
                string actionName = nameId.GetLocal(nameType);
                if (string.IsNullOrWhiteSpace(actionName)) actionName = actionId.ToString();
                // Red is the default target color. An explicitly colored player nickname
                // may override it locally; all nickname tags are closed before the green action.
                string red = "[color=#FF6060]" + formattedTarget + "[/color]";
                string green = "[color=#72EB86]" + PlainName(actionName) + "[/color]";
                string text = GameSettings.GetDataForLanguage(
                    $"Use {green} on {red}", $"{red} に {green} を使用", $"给 {red} 使用 {green}",
                    $"對 {red} 使用 {green}", $"{red}에게 {green} 사용");
                if (string.IsNullOrEmpty(text)) text = $"给 {red} 使用 {green}";
                bool hasMonsterInfo = showMonsterInfo && target.characterType == CharacterType.Monster && _monsterInfo.Update(target, _hud!);
                if (!hasMonsterInfo) _monsterInfo.Hide();
                Show(text, aimPoint, hasMonsterInfo, unavailable, impactText);
            } catch (Exception ex) {
                _fault = true;
                try { Dispose(); } catch (Exception) { }
                SdkLog.Warn("DirectTargetCast", "原版目标提示暂不可用，不影响快捷施放：" + ex.Message);
            }
        }
        internal void ShowInstruction(string message, Vector2? aimPoint = null) {
            if (_fault || string.IsNullOrWhiteSpace(message)) { Hide(); return; }
            try {
                if (!EnsurePreview()) return;
                _monsterInfo.Hide();
                Show(PlainName(message), aimPoint, false, false, null);
            } catch (Exception ex) {
                _fault = true;
                try { Dispose(); } catch (Exception) { }
                SdkLog.Warn("DirectTargetCast", "目标操作提示暂不可用，不影响指向操作：" + ex.Message);
            }
        }

        internal void UpdateLand(UnitLand land, int nameId, int actionId, Vector2? aimPoint = null, bool unavailable = false) {
            if (land == null) { Hide(); return; }
            string targetName = "地块 (" + land.Id + ")";
            try {
                if (StaticConfigure.Land.InfoDict.TryGetValue((int)land.LandType, out var landConfig) && landConfig != null) {
                    string configuredName = landConfig.NameID.GetLocal(UIStringType.Land);
                    if (!string.IsNullOrWhiteSpace(configuredName)) targetName = configuredName + " (" + land.Id + ")";
                }
            } catch (Exception) { }
            UpdateLandText(targetName, nameId, actionId, aimPoint, unavailable);
        }

        internal void UpdateLand(int landId, int nameId, int actionId, Vector2? aimPoint = null, bool unavailable = false) {
            string targetName = GameSettings.GetDataForLanguage(
                $"Tile ({landId})", $"タイル ({landId})", $"地块 ({landId})", $"地塊 ({landId})", $"타일 ({landId})");
            if (string.IsNullOrWhiteSpace(targetName)) targetName = "地块 (" + landId + ")";
            UpdateLandText(targetName, nameId, actionId, aimPoint, unavailable);
        }

        private void UpdateLandText(string targetName, int nameId, int actionId, Vector2? aimPoint, bool unavailable) {
            if (_fault) { Hide(); return; }
            try {
                if (!EnsurePreview()) return;
                string actionName = nameId.GetLocal(UIStringType.Card);
                if (string.IsNullOrWhiteSpace(actionName)) actionName = actionId.ToString();
                string red = "[color=#FF6060]" + PlainName(targetName) + "[/color]";
                string green = "[color=#72EB86]" + PlainName(actionName) + "[/color]";
                string text = GameSettings.GetDataForLanguage(
                    $"Use {green} on {red}", $"{red} に {green} を使用", $"给 {red} 使用 {green}",
                    $"對 {red} 使用 {green}", $"{red}에게 {green} 사용");
                if (string.IsNullOrEmpty(text)) text = $"给 {red} 使用 {green}";
                _monsterInfo.Hide();
                Show(text, aimPoint, false, unavailable, null);
            } catch (Exception ex) {
                _fault = true;
                try { Dispose(); } catch (Exception) { }
                SdkLog.Warn("DirectTargetCast", "地块目标提示暂不可用，不影响快捷施放：" + ex.Message);
            }
        }
        private string PlainName(string name) {
            string value = name.Replace('[', '［').Replace(']', '］').Replace('\\', '＼')
                .Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            // Basic GTextField XML-encodes text before UBB; GRichTextField does not.
            // Only literal text is escaped. Validated formatting tags stay in UBB syntax.
            return _label is GRichTextField ? XMLUtils.EncodeString(value) : value;
        }
        private string FormatNickname(string nick, out bool hasText) {
            var result = new StringBuilder(nick.Length);
            var openTags = new List<string>();
            hasText = false;
            int pos = 0;
            while (pos < nick.Length) {
                int begin = nick.IndexOf('[', pos);
                if (begin < 0) { AppendLiteral(result, nick.Substring(pos), ref hasText); break; }
                if (begin > pos) AppendLiteral(result, nick.Substring(pos, begin - pos), ref hasText);
                int end = nick.IndexOf(']', begin + 1);
                if (end < 0) { AppendLiteral(result, nick.Substring(begin), ref hasText); break; }
                // Respect escaped brackets as literal text, never as injected formatting.
                if (begin > 0 && nick[begin - 1] == '\\') {
                    AppendLiteral(result, nick.Substring(begin, end - begin + 1), ref hasText);
                    pos = end + 1; continue;
                }
                string token = nick.Substring(begin + 1, end - begin - 1);
                bool closing = token.StartsWith("/", StringComparison.Ordinal);
                if (closing) token = token.Substring(1);
                int equals = token.IndexOf('=');
                string tag = (equals < 0 ? token : token.Substring(0, equals)).ToLowerInvariant();
                string attr = equals < 0 ? "" : token.Substring(equals + 1);
                pos = end + 1;
                // The local HUD is not a chat renderer. Do not allow nicknames to create
                // hyperlinks, images or change the HUD layout/font resource.
                if (tag == "img") {
                    if (!closing) {
                        int close = nick.IndexOf("[/img]", pos, StringComparison.OrdinalIgnoreCase);
                        if (close >= 0) pos = close + 6;
                    }
                    continue;
                }
                if (tag == "url" || tag == "align" || tag == "font") continue;
                bool simple = tag == "b" || tag == "i" || tag == "u" || tag == "strike" || tag == "sup" || tag == "sub";
                if (!simple && tag != "color" && tag != "size") {
                    AppendLiteral(result, nick.Substring(begin, end - begin + 1), ref hasText);
                    continue;
                }
                if (closing) {
                    if (openTags.Count == 0) continue;
                    string last = openTags[openTags.Count - 1];
                    if (last != tag && last != "!" + tag) continue;
                    openTags.RemoveAt(openTags.Count - 1);
                    if (last == tag) result.Append("[/").Append(tag).Append(']');
                    continue;
                }
                string? opening = simple && equals < 0 ? "[" + tag + "]" : null;
                if (tag == "color") {
                    string? color = SafeColors(attr);
                    if (color != null) opening = "[color=" + color + "]";
                } else if (tag == "size" && int.TryParse(attr, out int size)) {
                    // Preserve sensible font-size styling, but not a size that makes the
                    // entire target unreadable or forces the stock HUD to shrink severely.
                    int normal = Math.Max(1, _label!.textFormat.size);
                    size = Math.Max(Math.Max(1, normal * 4 / 5), Math.Min(size, Math.Max(normal, normal * 6 / 5)));
                    opening = "[size=" + size + "]";
                }
                // Track invalid recognized opening tags too, so their closing tags cannot
                // terminate a valid outer tag of the same name.
                openTags.Add(opening == null ? "!" + tag : tag);
                if (opening != null) result.Append(opening);
            }
            for (int i = openTags.Count - 1; i >= 0; i--)
                if (openTags[i][0] != '!') result.Append("[/").Append(openTags[i]).Append(']');
            return result.ToString();
        }
        private void AppendLiteral(StringBuilder result, string text, ref bool hasText) {
            if (!string.IsNullOrWhiteSpace(text)) hasText = true;
            result.Append(PlainName(text));
        }
        private static string? SafeColors(string value) {
            // The game's HtmlParser supports 1–4 comma-separated colors. Its 8-digit
            // notation is ARGB; normalize to opaque RGB to keep nicknames legible.
            string[] colors = value.Split(',');
            if (colors.Length < 1 || colors.Length > 4) return null;
            for (int i = 0; i < colors.Length; i++) {
                string c = colors[i].Trim();
                if ((c.Length != 7 && c.Length != 9) || c[0] != '#') return null;
                for (int j = 1; j < c.Length; j++) {
                    char h = c[j];
                    if (!(h >= '0' && h <= '9') && !(h >= 'a' && h <= 'f') && !(h >= 'A' && h <= 'F')) return null;
                }
                colors[i] = c.Length == 9 ? "#" + c.Substring(3) : c;
            }
            return string.Join(",", colors);
        }
        private bool EnsurePreview() {
            var root = GRoot.inst;
            if (root == null || root.width < 48f || root.height < 48f) { Hide(); return false; }
            if (_hud != null && !_hud.isDisposed && _hud.parent == root && _label != null && !_label.isDisposed && _statusLabel != null && !_statusLabel.isDisposed) return true;
            Dispose();
            var stock = (UIManager.inst.expression?.contentPane as UIExpressionWindow)?.com_ChatMenu?.com_Preview;
            if (stock == null || stock.isDisposed) return false; // Expression package not loaded yet.
            _hud = UIExpression_Com_Preview.CreateInstance();
            if (_hud == null || _hud.txt_Tip == null) throw new InvalidOperationException("缺少 Expression_Com_Preview 的 txt_Tip");
            _hud.name = "DirectTargetCastTargetPreview";
            _hud.touchable = false; _hud.opaque = false; _hud.sortingOrder = 3100;
            _label = _hud.txt_Tip;
            _background = _hud.GetChildAt(0);
            _baseHudWidth = _hud.width;
            _baseHudHeight = _hud.height;
            _baseBackgroundX = _background.x;
            _baseBackgroundY = _background.y;
            _baseLabelX = _label.x;
            _baseLabelY = _label.y;
            _baseLabelWidth = _label.width;
            _baseLabelHeight = _label.height;
            _baseLabelRightPadding = Mathf.Max(0f, _baseHudWidth - (_baseLabelX + _baseLabelWidth));
            _baseLabelBottomPadding = Mathf.Max(4f, _baseHudHeight - (_baseLabelY + _baseLabelHeight));
            // Exactly the same package text object, background, layout, font and relations as stock.
            // Explicitly enable UBB, which BattlePlayerMarkMessage also uses in the game.
            _label.UBBEnabled = true;
            _statusLabel = new GTextField {
                name = "DirectTargetCastUnavailable",
                touchable = false,
                autoSize = AutoSizeType.None,
                singleLine = true,
                align = AlignType.Center,
                verticalAlign = VertAlignType.Middle,
                color = new Color(1f, .30f, .32f, 1f)
            };
            var statusFormat = _label.textFormat;
            statusFormat.bold = true;
            statusFormat.color = new Color(1f, .30f, .32f, 1f);
            _statusLabel.textFormat = statusFormat;
            _statusLabel.UBBEnabled = true;
            _statusLabel.SetSize(_baseLabelWidth, Mathf.Max(18f, _baseLabelHeight * .72f));
            _statusLabel.visible = false;
            _hud.AddChild(_statusLabel);

            _impactLabel = new GTextField {
                name = "DirectTargetCastImpactPreview",
                touchable = false,
                autoSize = AutoSizeType.None,
                singleLine = true,
                align = AlignType.Center,
                verticalAlign = VertAlignType.Middle,
                color = Color.white
            };
            var impactFormat = _label.textFormat;
            impactFormat.bold = true;
            impactFormat.size = Mathf.Max(12, Mathf.RoundToInt(impactFormat.size * .88f));
            _impactLabel.textFormat = impactFormat;
            _impactLabel.UBBEnabled = true;
            _impactLabel.SetSize(_baseLabelWidth, Mathf.Max(18f, _baseLabelHeight * .72f));
            _impactLabel.visible = false;
            _hud.AddChild(_impactLabel);
            _hud.visible = false;
            root.AddChild(_hud);
            return true;
        }
        private void Show(string text, Vector2? aimPoint, bool showMonsterInfo, bool unavailable, string? impactText) {
            var root = GRoot.inst;
            if (_lastText != text) {
                _label!.text = text;
                _lastText = text;
            }

            // Put the original monster row inside the original rounded preview component.
            // Expanding the component and its background makes the frame wrap both sections.
            _hud!.SetScale(1f, 1f);
            Vector2 infoSize = showMonsterInfo
                ? _monsterInfo.Measure(Mathf.Max(1f, root.width - 24f),
                    Mathf.Max(1f, root.height - _baseLabelHeight - _baseLabelBottomPadding - 32f))
                : Vector2.zero;
            bool hasInfo = infoSize.y > 0f;
            float topPadding = hasInfo ? 8f : _baseLabelY;
            float infoGap = hasInfo ? 8f : 0f;
            float desiredWidth = hasInfo ? Mathf.Max(_baseHudWidth, infoSize.x + 16f) : _baseHudWidth;
            desiredWidth = Mathf.Min(desiredWidth, Mathf.Max(48f, root.width - 8f));
            float labelWidth = Mathf.Max(1f, desiredWidth - _baseLabelX - _baseLabelRightPadding);
            float labelY = hasInfo ? topPadding + infoSize.y + infoGap : _baseLabelY;
            bool hasImpact = !string.IsNullOrWhiteSpace(impactText);
            float impactHeight = hasImpact ? Mathf.Max(18f, _baseLabelHeight * .72f) : 0f;
            float impactGap = hasImpact ? 2f : 0f;
            float impactY = labelY + _baseLabelHeight + impactGap;
            float statusHeight = unavailable ? Mathf.Max(18f, _baseLabelHeight * .72f) : 0f;
            float statusGap = unavailable ? 2f : 0f;
            float statusY = impactY + impactHeight + statusGap;
            float desiredHeight = hasInfo || hasImpact || unavailable
                ? statusY + statusHeight + _baseLabelBottomPadding
                : _baseHudHeight;

            _hud.SetSize(desiredWidth, desiredHeight);
            if (_background != null && !_background.isDisposed) {
                _background.SetXY(_baseBackgroundX, _baseBackgroundY);
                _background.SetSize(desiredWidth, desiredHeight);
            }
            _label!.SetXY(_baseLabelX, labelY);
            _label.SetSize(labelWidth, _baseLabelHeight);
            if (_impactLabel != null && !_impactLabel.isDisposed) {
                _impactLabel.SetXY(_baseLabelX, impactY);
                _impactLabel.SetSize(labelWidth, impactHeight);
                _impactLabel.text = hasImpact ? impactText! : string.Empty;
                _impactLabel.visible = hasImpact;
            }
            if (_statusLabel != null && !_statusLabel.isDisposed) {
                _statusLabel.SetXY(_baseLabelX, statusY);
                _statusLabel.SetSize(labelWidth, statusHeight);
                _statusLabel.text = unavailable ? GameSettings.GetDataForLanguage("Unavailable", "使用できません", "不可用", "不可用", "사용할 수 없음") : string.Empty;
                _statusLabel.visible = unavailable;
            }
            if (hasInfo) _monsterInfo.Place(new Vector2((desiredWidth - infoSize.x) * .5f, topPadding));
            else _monsterInfo.Hide();

            float hudScale = Mathf.Min(1f, Mathf.Min((root.width - 8f) / Mathf.Max(1f, _hud.width),
                (root.height - 8f) / Mathf.Max(1f, _hud.height)));
            _hud.SetScale(hudScale, hudScale);
            float hudWidth = _hud.width * hudScale;
            float hudHeight = _hud.height * hudScale;
            var cursor = root.GlobalToLocal(aimPoint ?? Stage.inst.touchPosition);
            float hudX = Mathf.Clamp(cursor.x - hudWidth * .5f, 4f, Mathf.Max(4f, root.width - hudWidth - 4f));
            float hudY = cursor.y - hudHeight - 28f;
            if (hudY < 4f) hudY = cursor.y + 28f;
            hudY = Mathf.Clamp(hudY, 4f, Mathf.Max(4f, root.height - hudHeight - 4f));
            var currentTopLeft = root.GlobalToLocal(Targeting.ScreenPoint(_hud, 0f, 0f));
            _hud.SetXY(_hud.x + hudX - currentTopLeft.x, _hud.y + hudY - currentTopLeft.y);
            _hud.visible = true;
        }
        private void RestoreHudLayout() {
            if (_hud == null || _hud.isDisposed || _label == null || _label.isDisposed) return;
            _hud.SetScale(1f, 1f);
            _hud.SetSize(_baseHudWidth, _baseHudHeight);
            if (_background != null && !_background.isDisposed) {
                _background.SetXY(_baseBackgroundX, _baseBackgroundY);
                _background.SetSize(_baseHudWidth, _baseHudHeight);
            }
            _label.SetXY(_baseLabelX, _baseLabelY);
            _label.SetSize(_baseLabelWidth, _baseLabelHeight);
            if (_impactLabel != null && !_impactLabel.isDisposed) {
                _impactLabel.SetXY(_baseLabelX, _baseLabelY + _baseLabelHeight);
                _impactLabel.SetSize(_baseLabelWidth, Mathf.Max(18f, _baseLabelHeight * .72f));
                _impactLabel.visible = false;
                _impactLabel.text = string.Empty;
            }
            if (_statusLabel != null && !_statusLabel.isDisposed) {
                _statusLabel.SetXY(_baseLabelX, _baseLabelY + _baseLabelHeight);
                _statusLabel.SetSize(_baseLabelWidth, Mathf.Max(18f, _baseLabelHeight * .72f));
                _statusLabel.visible = false;
                _statusLabel.text = string.Empty;
            }
        }
        internal void Hide() {
            if (_hud != null && !_hud.isDisposed) _hud.visible = false;
            RestoreHudLayout();
            _monsterInfo.Hide();
        }
        public void Dispose() {
            var hud = _hud;
            _hud = null; _label = null; _statusLabel = null; _impactLabel = null; _background = null; _lastText = null;
            _monsterInfo.Dispose();
            if (hud != null && !hud.isDisposed) { hud.RemoveFromParent(); hud.Dispose(); }
        }
    }
}
