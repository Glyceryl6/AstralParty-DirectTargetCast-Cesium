using System;
using System.Reflection;
using CesiumLoader.SDK.Logging;
using FairyGUI;
using GameLogic;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Read-only copy of the stock monster-selection row, shown above the local aim tip.</summary>
    internal sealed class MonsterTargetInfoPreview : IDisposable {
        private static readonly MethodInfo? RefreshItem = typeof(BattleMonsterWindow).GetMethod(
            "RefreshMonsterItem", BindingFlags.Instance | BindingFlags.NonPublic);

        private UIButton_MonsterItem? _item;
        private long _targetId;
        private int _lastRefreshFrame = -1000;
        private bool _fault;

        internal bool Update(BattlePlayerData target) {
            if (_fault || target?.player == null || target.characterType != CharacterType.Monster) {
                Hide();
                return false;
            }
            try {
                EnsureItem();
                if (_targetId != target.player.Id || Time.frameCount - _lastRefreshFrame >= 6) {
                    _item!.data = target.player.Id;
                    _item.list_buff.numItems = 0;
                    // Use the same private renderer as BattleSelectMonsterWindow, including
                    // HP/Max HP, ATK/DEF, monster state and the stock buff-icon list.
                    RefreshItem!.Invoke(UIManager.inst.battleSelectMonster, new object[] { _item, target, true });
                    _item.list_buff.EnsureBoundsCorrect();
                    DisableInput(_item);
                    _targetId = target.player.Id;
                    _lastRefreshFrame = Time.frameCount;
                }
                _item!.visible = true;
                return true;
            } catch (Exception ex) {
                _fault = true;
                Hide();
                string message = ex is TargetInvocationException tie && tie.InnerException != null
                    ? tie.InnerException.Message : ex.Message;
                SdkLog.Warn("DirectTargetCast", "怪物信息预览暂不可用，不影响卡牌瞄准：" + message);
                return false;
            }
        }

        private void EnsureItem() {
            var root = GRoot.inst;
            if (_item != null && !_item.isDisposed && _item.parent == root) return;
            DisposeItem();
            if (RefreshItem == null) throw new MissingMethodException("BattleMonsterWindow.RefreshMonsterItem");
            _item = UIButton_MonsterItem.CreateInstance();
            if (_item == null) throw new InvalidOperationException("无法创建原版怪物信息组件");
            _item.name = "DirectTargetCastMonsterInfoPreview";
            _item.SetSize(_item.sourceWidth, _item.sourceHeight);
            _item.touchable = false;
            _item.opaque = false;
            _item.sortingOrder = 3101;
            root.AddChild(_item);
        }

        internal Vector2 Measure(float maxWidth, float maxHeight) {
            if (_item == null || _item.isDisposed || !_item.visible || _item.width <= 0f || _item.height <= 0f)
                return Vector2.zero;
            float scale = Mathf.Min(1f, Mathf.Min(maxWidth / _item.width, maxHeight / _item.height));
            if (scale <= 0f) return Vector2.zero;
            _item.SetScale(scale, scale);
            return new Vector2(_item.width * scale, _item.height * scale);
        }

        internal void Place(Vector2 topLeft) {
            if (_item == null || _item.isDisposed) return;
            var root = GRoot.inst;
            var currentTopLeft = root.GlobalToLocal(Targeting.ScreenPoint(_item, 0f, 0f));
            _item.SetXY(_item.x + topLeft.x - currentTopLeft.x, _item.y + topLeft.y - currentTopLeft.y);
            _item.visible = true;
        }

        private static void DisableInput(GObject obj) {
            obj.touchable = false;
            if (obj is GComponent component) {
                for (int i = 0; i < component.numChildren; i++) DisableInput(component.GetChildAt(i));
            }
        }

        internal void Hide() {
            if (_item != null && !_item.isDisposed) _item.visible = false;
            _targetId = 0;
            _lastRefreshFrame = -1000;
        }

        private void DisposeItem() {
            var item = _item;
            _item = null;
            if (item != null && !item.isDisposed) {
                item.RemoveFromParent();
                item.Dispose();
            }
        }

        public void Dispose() {
            DisposeItem();
            _targetId = 0;
            _lastRefreshFrame = -1000;
        }
    }
}
