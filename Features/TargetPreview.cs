using System;
using CesiumLoader.SDK.Logging;
using Core;
using FairyGUI;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Read-only, local preview of the pending target; never creates a mark message.</summary>
    internal sealed class TargetPreview : IDisposable {
        private GComponent? _hud;
        private GGraph? _background;
        private GTextField? _label;
        private string? _lastText;
        private float _lastWidth;
        private bool _fault;

        internal void Update(NativeContext native, long targetId, int nameId, UIStringType nameType, int actionId, Vector2? aimPoint = null) {
            if (targetId == 0 || _fault) { Hide(); return; }
            try {
                var target = native.Logic?.battle.GetPlayerDataById(targetId);
                if (target?.player == null) { Hide(); return; }
                string targetName = CharacterHandle.GetCharacterName(target.player.characterConfig.Id, target.characterType);
                if (target.characterType == CharacterType.Monster) {
                    targetName += " (" + target.player.Hero.MonsterIndex + ")";
                } else {
                    string nick = target.player.GetNick();
                    if (!string.IsNullOrWhiteSpace(nick)) targetName = nick;
                }
                if (string.IsNullOrWhiteSpace(targetName)) targetName = targetId.ToString();
                string actionName = nameId.GetLocal(nameType);
                if (string.IsNullOrWhiteSpace(actionName)) actionName = actionId.ToString();
                string red = "[color=#FF6060]" + PlainName(targetName) + "[/color]";
                string green = "[color=#72EB86]" + PlainName(actionName) + "[/color]";
                string text = GameSettings.GetDataForLanguage(
                    $"Use {green} on {red}", $"{red} に {green} を使用", $"给{red}使用{green}",
                    $"對{red}使用{green}", $"{red}에게 {green} 사용");
                if (string.IsNullOrEmpty(text)) text = $"给{red}使用{green}";
                Show(text, aimPoint);
            } catch (Exception ex) {
                // UI/translation failure must not disable or change the card/skill operation.
                _fault = true;
                try { Dispose(); } catch (Exception) { }
                SdkLog.Warn("DirectTargetCast", "目标提示暂不可用，不影响快捷施放：" + ex.Message);
            }
        }
        // The basic GTextField XML-encodes its input before parsing UBB. Neutralize
        // literal UBB brackets from player names as well; no markup from a nickname.
        private static string PlainName(string name) => name.Replace('[', '［').Replace(']', '］')
            .Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');

        private void Show(string text, Vector2? aimPoint) {
            var root = GRoot.inst;
            if (root == null || root.width < 48f || root.height < 48f) { Hide(); return; }
            if (_hud == null || _hud.isDisposed || _hud.parent != root) {
                Dispose();
                _hud = new GComponent { name = "DirectTargetCastTargetPreview", touchable = false, opaque = false, sortingOrder = 3100 };
                _background = new GGraph { touchable = false };
                _label = new GTextField { touchable = false, UBBEnabled = true };
                // Borrow the native marking preview's font and text size when loaded.
                var stock = (UIManager.inst.expression?.contentPane as UIExpressionWindow)?.com_ChatMenu?.com_Preview?.txt_Tip;
                var format = new TextFormat();
                if (stock != null && !stock.isDisposed) format.CopyFrom(stock.textFormat);
                else { format.font = UIConfig.defaultFont; format.size = 20; }
                format.size = Math.Max(16, format.size);
                format.color = Color.white; format.gradientColor = null; format.bold = true;
                format.align = AlignType.Center;
                _label.textFormat = format;
                _label.stroke = 1f; _label.strokeColor = new Color(0f, 0f, 0f, .9f);
                _hud.AddChild(_background); _hud.AddChild(_label);
                root.AddChild(_hud);
            }
            float maxWidth = Mathf.Max(24f, Mathf.Min(root.width - 36f, 680f));
            if (_lastText != text || Math.Abs(maxWidth - _lastWidth) > .1f) {
                _label!.SetTextAdaptiveMaxWidth(text, maxWidth);
                _label.SetXY(10f, 6f, true);
                float width = _label.width + 20f, height = _label.height + 12f;
                _hud!.SetSize(width, height);
                _background!.DrawRect(width, height, 1, new Color(.58f, .61f, .65f, .8f), new Color(.10f, .12f, .15f, .94f));
                _lastText = text; _lastWidth = maxWidth;
            }
            var cursor = root.GlobalToLocal(aimPoint ?? Stage.inst.touchPosition);
            // Above the current hover/aim cursor, clamped to the actual scaled UI.
            float x = Mathf.Clamp(cursor.x - _hud!.width * .5f, 4f, Mathf.Max(4f, root.width - _hud.width - 4f));
            float y = cursor.y - _hud.height - 30f;
            if (y < 4f) y = cursor.y + 30f;
            y = Mathf.Clamp(y, 4f, Mathf.Max(4f, root.height - _hud.height - 4f));
            _hud.SetXY(x, y, true); _hud.visible = true;
        }
        internal void Hide() { if (_hud != null && !_hud.isDisposed) _hud.visible = false; }
        public void Dispose() {
            var hud = _hud;
            _hud = null; _background = null; _label = null; _lastText = null; _lastWidth = 0;
            if (hud != null && !hud.isDisposed) { hud.RemoveFromParent(); hud.Dispose(); }
        }
    }
}
