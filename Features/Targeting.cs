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
            if (obj == null || obj.isDisposed || !obj.visible) return false;
            var p = obj.GlobalToLocal(screen);
            return p.x >= 0 && p.y >= 0 && p.x <= obj.width && p.y <= obj.height;
        }

        internal long Detect(NativeContext native, TargetKind kind, RepeatedField<long> allowed, GObject? dragged, bool show) {
            UIBattleInfo_Button_PlayerInfo? row = null;
            CharacterAnimator? actor = null;
            long id = 0;
            var stage = Stage.inst;
            var screen = stage.touchPosition;
            // Re-hit-test beneath the dragged card, restoring its touch state immediately.
            var display = dragged?.displayObject;
            bool touchable = display != null && display.touchable;
            GObject? hit;
            try {
                if (display != null) display.touchable = false;
                var raw = stage.HitTest(screen, true);
                hit = raw == null ? null : GRoot.inst.DisplayObjectToGObject(raw);
            } finally { if (display != null && !display.isDisposed) display.touchable = touchable; }
            bool blocked = false;
            for (GObject? node = hit; node != null; node = node.parent) {
                if (node is UIBattleInfo_Button_PlayerInfo entry) {
                    blocked = true;
                    if (kind == TargetKind.Player) { row = entry; id = entry.PlayerData?.player?.Id ?? 0L; }
                    break;
                }
                if (node is GButton || node is GTextInput || node is Window || node is UIHandCard_Button_Card ||
                    node == native.View?.com_Skill) blocked = true;
            }
            if (!blocked && id == 0 && BattleSceneController.inst?.mainCamera != null) {
                // Same camera and physics layers used by native MarkDetectionSystem.
                var ray = BattleSceneController.inst.mainCamera.ScreenPointToRay(Input.mousePosition);
                if (Physics.Raycast(ray, out RaycastHit info, 999f, _mask)) {
                    actor = info.collider.GetComponentInChildren<IMarkTarget>() as CharacterAnimator;
                    if (actor != null) id = actor.owner?.player?.Id ?? 0L;
                }
            }
            var target = id != 0 ? native.Logic?.battle.GetPlayerDataById(id) : null;
            bool valid = target?.player != null && allowed.Contains(id) &&
                (kind == TargetKind.Player ? target.characterType == CharacterType.Hero : target.characterType == CharacterType.Monster);
            if (row != null && !ReferenceEquals(row.PlayerData, target)) valid = false;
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
