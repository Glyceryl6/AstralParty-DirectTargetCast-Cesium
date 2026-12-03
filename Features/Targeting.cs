using System;
using Core.Mark;
using Core.Scene;
using Core.Unit;
using FairyGUI;
using GameLogic;
using Google.Protobuf.Collections;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed class Targeting {
        private UIBattleInfo_Button_PlayerInfo? _row;
        private CharacterAnimator? _actor;
        private bool _oldRow;
        private bool _oldActor;
        private readonly int _mask = LayerMask.GetMask("Character", "MapLand");

        internal static bool Contains(GObject? obj, Vector2 screen) {
            if (obj == null || obj.isDisposed || !obj.onStage) return false;
            for (GObject? node = obj; node != null; node = node.parent)
                if (!node.visible || node.displayObject == null || !node.displayObject.visible) return false;
            var p = obj.GlobalToLocal(screen);
            return p.x >= 0 && p.y >= 0 && p.x <= obj.width && p.y <= obj.height;
        }

        private static bool Within(GObject? ancestor, GObject? node) {
            if (ancestor == null) return false;
            for (; node != null; node = node.parent) if (ReferenceEquals(ancestor, node)) return true;
            return false;
        }

        private static UIBattleInfo_Button_PlayerInfo? RowAt(NativeContext native, Vector2 point) {
            // The action list contains exactly these four real player rows. Do not guess rectangles.
            var list = native.BattleInfoView?.com_BattlePlayer?.com_Container;
            if (list == null) return null;
            // Reverse construction order is front-to-back for overlapping rows.
            if (Contains(list.com_Player_1, point)) return list.com_Player_1;
            if (Contains(list.com_Player_2, point)) return list.com_Player_2;
            if (Contains(list.com_Player_3, point)) return list.com_Player_3;
            if (Contains(list.com_Player_4, point)) return list.com_Player_4;
            return null;
        }

        internal long Detect(NativeContext native, TargetKind kind, RepeatedField<long> allowed, GObject? dragged, bool show, Vector2? aimPoint = null) {
            UIBattleInfo_Button_PlayerInfo? row = null;
            CharacterAnimator? actor = null;
            long id = 0;
            var stage = Stage.inst;
            var screen = aimPoint ?? stage.touchPosition;
            bool cardAim = dragged != null;
            // Exclude the entire hand UI from this one hit test, not just the card itself.
            // Full-screen CardHotZone/container_Card can cover the action list. Keep real mouse
            // capture and all normal UI properties unchanged outside this synchronous query.
            var display = cardAim ? native.View?.displayObject : null;
            bool touchable = display != null && display.touchable;
            GObject? hit;
            var savedScreen = HitTestContext.screenPoint;
            var savedWorld = HitTestContext.worldPoint;
            var savedDirection = HitTestContext.direction;
            var savedCamera = HitTestContext.camera;
            bool savedForTouch = HitTestContext.forTouch;
            try {
                if (display != null) display.touchable = false;
                HitTestContext.ClearRaycastHitCache();
                var raw = stage.HitTest(screen, true);
                hit = raw == null ? null : GRoot.inst.DisplayObjectToGObject(raw);
            } finally {
                if (display != null && !display.isDisposed) display.touchable = touchable;
                HitTestContext.ClearRaycastHitCache();
                HitTestContext.screenPoint = savedScreen; HitTestContext.worldPoint = savedWorld;
                HitTestContext.direction = savedDirection; HitTestContext.camera = savedCamera;
                HitTestContext.forTouch = savedForTouch;
            }
            // Do not aim through actual movement/skill controls or a modal/interactive overlay.
            bool blocked = cardAim && (Contains(native.View?.btn_Move, screen) || Contains(native.View?.com_Skill?.btn_Skill, screen));
            if (!blocked) {
                for (GObject? node = hit; node != null; node = node.parent) {
                    if (node is UIBattleInfo_Button_PlayerInfo entry) { row = entry; blocked = true; break; }
                    if (node is GButton || node is GTextInput || node is Window || node is UIHandCard_Button_Card ||
                        node == native.View?.com_Skill) blocked = true;
                }
            }
            // Some native list decorations are hit instead of the row. Only use row geometry
            // when the hit belongs to the battle-info panel or is an ancestor/empty stage;
            // do not select a player behind unrelated controls or popups.
            if (!blocked && row == null && (hit == null || Within(native.BattleInfoView, hit) || Within(hit, native.BattleInfoView))) {
                row = RowAt(native, screen);
                if (row != null) blocked = true;
            }
            if (row != null && kind != TargetKind.Monster) id = row.PlayerData?.player?.Id ?? 0L;
            if (!blocked && id == 0 && BattleSceneController.inst?.mainCamera != null) {
                // Stage uses a top-left origin, Unity camera uses a bottom-left origin.
                // Use the exact same aim point as the list, not Input.mousePosition for cards.
                var ray = BattleSceneController.inst.mainCamera.ScreenPointToRay(new Vector3(screen.x, Screen.height - screen.y, 0f));
                if (Physics.Raycast(ray, out RaycastHit info, 999f, _mask)) {
                    actor = info.collider.GetComponentInChildren<IMarkTarget>() as CharacterAnimator;
                    if (actor != null) id = actor.owner?.player?.Id ?? 0L;
                }
            }
            var target = id != 0 ? native.Logic?.battle.GetPlayerDataById(id) : null;
            bool valid = target?.player != null && allowed.Contains(id) &&
                (kind == TargetKind.Player ? target.characterType == CharacterType.Hero :
                 kind == TargetKind.Monster ? target.characterType == CharacterType.Monster :
                 target.characterType == CharacterType.Hero || target.characterType == CharacterType.Monster);
            if (row != null && (!Contains(row, screen) || !ReferenceEquals(row.PlayerData, target))) valid = false;
            if (actor != null && (target?.CharacterInst == null || target.CharacterInst.characterAnimator != actor)) valid = false;
            if (!valid) { id = 0; row = null; actor = null; }
            if (show) SetHover(row, actor);
            return id;
        }

        private void SetHover(UIBattleInfo_Button_PlayerInfo? row, CharacterAnimator? actor) {
            if (ReferenceEquals(row, _row) && actor == _actor) return;
            Clear();
            _row = row; _actor = actor;
            if (_row != null && !_row.isDisposed && _row.image_Hover != null) {
                _oldRow = _row.image_Hover.visible;
                _row.image_Hover.visible = true;
            }
            if (_actor != null) { _oldActor = _actor.Marked; _actor.Marked = true; }
        }
        internal void Clear() {
            var row = _row; var actor = _actor;
            _row = null; _actor = null;
            try { if (row != null && !row.isDisposed && row.image_Hover != null) row.image_Hover.visible = _oldRow; } catch (Exception) { }
            try { if (actor != null) actor.Marked = _oldActor; } catch (Exception) { }
        }
    }
}
