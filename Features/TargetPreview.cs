using System;
using CesiumLoader.SDK.Logging;
using Core;
using FairyGUI;
using FairyGUI.Utils;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Separate instance of the stock mark preview; no chat/mark callbacks.</summary>
    internal sealed class TargetPreview : IDisposable {
        private UIExpression_Com_Preview? _hud;
        private GTextField? _label;
        private string? _lastText;
        private bool _fault;

        internal void Update(NativeContext native, long targetId, int nameId, UIStringType nameType, int actionId, Vector2? aimPoint = null) {
            if (targetId == 0 || _fault) { Hide(); return; }
            try {
                var target = native.Logic?.battle.GetPlayerDataById(targetId);
                if (target?.player == null) { Hide(); return; }
                if (!EnsurePreview()) return;
                string targetName = CharacterHandle.GetCharacterName(target.player.characterConfig.Id, target.characterType);
                if (target.characterType == CharacterType.Monster) targetName += " (" + target.player.Hero.MonsterIndex + ")";
                else {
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
                _fault = true;
                try { Dispose(); } catch (Exception) { }
                SdkLog.Warn("DirectTargetCast", "原版目标提示暂不可用，不影响快捷施放：" + ex.Message);
            }
        }
        private string PlainName(string name) {
            string value = name.Replace('[', '［').Replace(']', '］').Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            // This game's basic GTextField XML-encodes input before UBB; GRichTextField doesn't.
            // Escape untrusted nicknames exactly once for whichever class the package uses.
            return _label is GRichTextField ? XMLUtils.EncodeString(value) : value;
        }
        private bool EnsurePreview() {
            var root = GRoot.inst;
            if (root == null || root.width < 48f || root.height < 48f) { Hide(); return false; }
            if (_hud != null && !_hud.isDisposed && _hud.parent == root && _label != null && !_label.isDisposed) return true;
            Dispose();
            var stock = (UIManager.inst.expression?.contentPane as UIExpressionWindow)?.com_ChatMenu?.com_Preview;
            if (stock == null || stock.isDisposed) return false; // Expression package not loaded yet.
            _hud = UIExpression_Com_Preview.CreateInstance();
            if (_hud == null || _hud.txt_Tip == null) throw new InvalidOperationException("缺少 Expression_Com_Preview 的 txt_Tip");
            _hud.name = "DirectTargetCastTargetPreview";
            _hud.touchable = false; _hud.opaque = false; _hud.sortingOrder = 3100;
            _label = _hud.txt_Tip;
            // Exactly the same package text object, background, layout, font and relations as stock.
            // Explicitly enable UBB, which BattlePlayerMarkMessage also uses in the game.
            _label.UBBEnabled = true;
            _hud.visible = false;
            root.AddChild(_hud);
            return true;
        }
        private void Show(string text, Vector2? aimPoint) {
            var root = GRoot.inst;
            if (_lastText != text) {
                _label!.text = text;
                _lastText = text;
            }
            // Preserve package geometry, including the rounded frame. Only scale the whole
            // component down if the available screen is smaller than its native size.
            float scale = Mathf.Min(1f, Mathf.Min((root.width - 8f) / Mathf.Max(1f, _hud!.width),
                (root.height - 8f) / Mathf.Max(1f, _hud.height)));
            _hud.SetScale(scale, scale);
            float width = _hud.width * scale, height = _hud.height * scale;
            var cursor = root.GlobalToLocal(aimPoint ?? Stage.inst.touchPosition);
            float x = Mathf.Clamp(cursor.x - width * .5f, 4f, Mathf.Max(4f, root.width - width - 4f));
            float y = cursor.y - height - 28f;
            if (y < 4f) y = cursor.y + 28f;
            y = Mathf.Clamp(y, 4f, Mathf.Max(4f, root.height - height - 4f));
            var currentTopLeft = root.GlobalToLocal(Targeting.ScreenPoint(_hud, 0, 0));
            _hud.SetXY(_hud.x + x - currentTopLeft.x, _hud.y + y - currentTopLeft.y);
            _hud.visible = true;
        }
        internal void Hide() { if (_hud != null && !_hud.isDisposed) _hud.visible = false; }
        public void Dispose() {
            var hud = _hud;
            _hud = null; _label = null; _lastText = null;
            if (hud != null && !hud.isDisposed) { hud.RemoveFromParent(); hud.Dispose(); }
        }
    }
}
