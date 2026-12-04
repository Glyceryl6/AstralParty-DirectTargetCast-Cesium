using System;
using Core;
using Core.Mark;
using Core.Scene;
using Core.Unit;
using FairyGUI;
using GameLogic;
using Google.Protobuf.Collections;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed class Targeting {
        private UIBattleInfo_Button_PlayerInfo? _row;
        private CharacterAnimator? _actor;
        private bool _oldRow, _oldActor;
        private UnitLand? _land;
        private PlatformFrame? _landFrame;
        private readonly int _mask = LayerMask.GetMask("Character", "MapLand");
        private readonly int _landMask = LayerMask.GetMask("MapLand");
        private readonly Vector2[] _corners = new Vector2[4];

        internal static bool Contains(GObject? obj, Vector2 screen) {
            if (obj == null || obj.isDisposed || !obj.onStage) return false;
            for (GObject? node = obj; node != null; node = node.parent)
                if (!node.visible || node.displayObject == null || !node.displayObject.visible) return false;
            var p = ToLocal(obj, screen);
            return p.x >= 0 && p.y >= 0 && p.x <= obj.width && p.y <= obj.height;
        }
        // FairyGUI LocalToGlobal/GlobalToLocal use the pivot as origin when pivotAsAnchor is true.
        // Convert actual top-left based coordinates for a visual corner or hit rectangle instead.
        internal static Vector2 ScreenPoint(GObject obj, float x, float y) {
            if (obj.pivotAsAnchor) { x -= obj.width * obj.pivotX; y -= obj.height * obj.pivotY; }
            return obj.LocalToGlobal(new Vector2(x, y));
        }
        internal static Vector2 ToLocal(GObject obj, Vector2 screen) {
            var p = obj.GlobalToLocal(screen);
            if (obj.pivotAsAnchor) { p.x += obj.width * obj.pivotX; p.y += obj.height * obj.pivotY; }
            return p;
        }
        internal static Rect BoundsIn(GObject obj, GObject parent) {
            var a = ToLocal(parent, ScreenPoint(obj, 0, 0));
            var b = ToLocal(parent, ScreenPoint(obj, obj.width, 0));
            var c = ToLocal(parent, ScreenPoint(obj, 0, obj.height));
            var d = ToLocal(parent, ScreenPoint(obj, obj.width, obj.height));
            return Rect.MinMaxRect(Mathf.Min(Mathf.Min(a.x, b.x), Mathf.Min(c.x, d.x)),
                Mathf.Min(Mathf.Min(a.y, b.y), Mathf.Min(c.y, d.y)),
                Mathf.Max(Mathf.Max(a.x, b.x), Mathf.Max(c.x, d.x)),
                Mathf.Max(Mathf.Max(a.y, b.y), Mathf.Max(c.y, d.y)));
        }
        private static bool OnScreen(Vector2 point) => !float.IsNaN(point.x) && !float.IsNaN(point.y) &&
            point.x >= 0 && point.y >= 0 && point.x < Screen.width && point.y < Screen.height;

        private static UIBattleInfo_Button_PlayerInfo? RowAt(NativeContext native, Vector2 point) {
            var list = native.BattleInfoView?.com_BattlePlayer?.com_Container;
            if (list == null) return null;
            if (Contains(list.com_Player_1, point)) return list.com_Player_1;
            if (Contains(list.com_Player_2, point)) return list.com_Player_2;
            if (Contains(list.com_Player_3, point)) return list.com_Player_3;
            if (Contains(list.com_Player_4, point)) return list.com_Player_4;
            return null;
        }

        internal long DetectSkill(NativeContext native, TargetKind kind, RepeatedField<long> allowed, bool show) {
            // Exactly the two coordinate sources used by MarkDetectionSystem.DetectUI/DetectWorld.
            Vector3 mouse = UnityEngine.Input.mousePosition;
            // Reject off-screen releases even if Stage retained its last valid touch position.
            if (!OnScreen(new Vector2(mouse.x, Screen.height - mouse.y))) { if (show) Clear(); return 0; }
            Vector2 point = Stage.inst.touchPosition;
            long id = Find(native, kind, allowed, point, mouse, GRoot.inst.touchTarget, out var row, out var actor);
            if (show) SetHover(row, actor);
            return id;
        }

        internal long DetectCard(NativeContext native, TargetKind kind, RepeatedField<long> allowed,
            UIHandCard_Button_Card card, bool show, out Vector2 point) {
            // The cursor is the explicit aim point. Only fall back to the card's
            // corners if it does not hit an allowed target. Ignore the dragged hand
            // panel for both tests so its own artwork cannot intercept the pointer.
            Vector2 cursor = Stage.inst.touchPosition;
            point = cursor;
            Vector3 mouse = UnityEngine.Input.mousePosition;
            if (!OnScreen(new Vector2(mouse.x, Screen.height - mouse.y)) || !OnScreen(cursor)) {
                if (show) Clear();
                return 0;
            }
            long cursorId = Find(native, kind, allowed, cursor, mouse, HitWithoutHand(native, cursor),
                out var cursorRow, out var cursorActor);
            if (cursorId != 0) {
                if (show) SetHover(cursorRow, cursorActor);
                return cursorId;
            }
            var art = card.com_Card;
            _corners[0] = ScreenPoint(art, 0, 0);
            _corners[1] = ScreenPoint(art, art.width, 0);
            _corners[2] = ScreenPoint(art, 0, art.height);
            _corners[3] = ScreenPoint(art, art.width, art.height);
            long bestId = 0;
            float bestDistance = float.PositiveInfinity;
            UIBattleInfo_Button_PlayerInfo? bestRow = null;
            CharacterAnimator? bestActor = null;
            // The cursor missed. Test the four transformed corners, not the card centre or AABB.
            // A legal corner closest to the mouse wins; ties use the fixed order above.
            // Both hover and release use this identical rule and the fresh native candidate list.
            for (int i = 0; i < _corners.Length; i++) {
                Vector2 p = _corners[i];
                if (!OnScreen(p)) continue;
                float distance = (p - cursor).sqrMagnitude;
                if (distance >= bestDistance) continue;
                var hit = HitWithoutHand(native, p);
                var world = new Vector3(p.x, Screen.height - p.y, 0f);
                long id = Find(native, kind, allowed, p, world, hit, out var row, out var actor);
                if (id == 0) continue;
                bestId = id; bestDistance = distance; bestRow = row; bestActor = actor; point = p;
            }
            if (show) SetHover(bestRow, bestActor);
            return bestId;
        }

        internal UnitLand? DetectLand(NativeContext native, int range, bool building, bool show) {
            Vector3 mouse = UnityEngine.Input.mousePosition;
            Vector2 screen = Stage.inst.touchPosition;
            if (!OnScreen(new Vector2(mouse.x, Screen.height - mouse.y)) || !OnScreen(screen) ||
                BattleSceneController.inst?.mainCamera == null) {
                if (show) SetLandHover(null);
                return null;
            }

            // The dragged card is temporarily removed from FairyGUI hit testing. Other
            // interactive windows still block the map, just as they do for stock marking.
            GObject? hit = HitWithoutHand(native, screen);
            bool blocked = Contains(native.View?.btn_Move, screen) ||
                Contains(native.View?.com_Skill?.btn_Skill, screen);
            if (!blocked) {
                for (GObject? node = hit; node != null; node = node.parent) {
                    if (node is GButton || node is GTextInput || node is UIHandCard_Button_Card ||
                        (node is Window && !ReferenceEquals(node, UIManager.inst.expression))) {
                        blocked = true;
                        break;
                    }
                }
            }

            UnitLand? land = null;
            if (!blocked) {
                var ray = BattleSceneController.inst.mainCamera.ScreenPointToRay(mouse);
                if (Physics.Raycast(ray, out RaycastHit info, 999f, _landMask)) {
                    land = info.collider.GetComponentInParent(typeof(UnitLand)) as UnitLand;
                    if (land == null) {
                        var frame = info.collider.GetComponentInParent(typeof(PlatformFrame)) as PlatformFrame;
                        if (frame != null) land = frame.GetComponentInParent<UnitLand>();
                    }
                }
            }

            if (land != null) {
                if (!SimpleSingletonProvider<LandManager>.hasInstance) land = null;
                else if (range >= 0) {
                    var origin = native.Self?.CharacterInst?.standLand;
                    if (origin == null || !SimpleSingletonProvider<LandManager>.inst.CheckDistance(origin.Id, land.Id, range, 0)) land = null;
                }
                if (land != null && building) {
                    if (!SimpleSingletonProvider<LandBuildingManager>.hasInstance) land = null;
                    else {
                        var manager = SimpleSingletonProvider<LandBuildingManager>.inst;
                        var slot = manager.GetLandBuildingByLandId(land.Id);
                        if (!manager.CheckLandBuilding(land.Id) || slot == null || slot.HasBuilding()) land = null;
                    }
                }
            }

            if (show) SetLandHover(land);
            return land;
        }

        private void SetLandHover(UnitLand? land) {
            if (ReferenceEquals(land, _land)) return;
            ClearLandHover();
            if (land == null) return;
            var frame = land.transform.GetComponentInChildren<PlatformFrame>();
            if (frame == null) return;
            _land = land;
            _landFrame = frame;
            frame.OnMarkHoverEnter();
        }

        private void ClearLandHover() {
            var frame = _landFrame;
            _land = null;
            _landFrame = null;
            try { if (frame != null) frame.OnMarkHoverExit(); } catch (Exception) { }
        }

        private static GObject? HitWithoutHand(NativeContext native, Vector2 screen) {
            // Exclude only this panel from a synchronous hit test; restore before actual event dispatch.
            var display = native.View?.displayObject;
            bool touchable = display != null && display.touchable;
            var savedScreen = HitTestContext.screenPoint;
            var savedWorld = HitTestContext.worldPoint;
            var savedDirection = HitTestContext.direction;
            var savedCamera = HitTestContext.camera;
            bool savedForTouch = HitTestContext.forTouch;
            try {
                if (display != null) display.touchable = false;
                HitTestContext.ClearRaycastHitCache();
                var raw = Stage.inst.HitTest(screen, true);
                return raw == null ? null : GRoot.inst.DisplayObjectToGObject(raw);
            } finally {
                if (display != null && !display.isDisposed) display.touchable = touchable;
                HitTestContext.ClearRaycastHitCache();
                HitTestContext.screenPoint = savedScreen; HitTestContext.worldPoint = savedWorld;
                HitTestContext.direction = savedDirection; HitTestContext.camera = savedCamera;
                HitTestContext.forTouch = savedForTouch;
            }
        }

        private long Find(NativeContext native, TargetKind kind, RepeatedField<long> allowed, Vector2 screen,
            Vector3 worldScreen, GObject? hit, out UIBattleInfo_Button_PlayerInfo? row, out CharacterAnimator? actor) {
            row = null; actor = null;
            if (!OnScreen(screen)) return 0;
            bool blocked = Contains(native.View?.btn_Move, screen) || Contains(native.View?.com_Skill?.btn_Skill, screen) ||
                Contains(native.View?.GetChild("DirectTargetCastSkillAim"), screen);
            // Like the stock marker, walk up to the actual markable row before considering the world.
            // A passive full-screen Window/GComponent is not a blocking control.
            if (!blocked) {
                for (GObject? node = hit; node != null; node = node.parent) {
                    if (node is UIBattleInfo_Button_PlayerInfo entry) { row = entry; break; }
                    if (node is GButton || node is GTextInput || node is UIHandCard_Button_Card || node == native.View?.com_Skill ||
                        (node is Window && !ReferenceEquals(node, UIManager.inst.expression))) blocked = true;
                }
                if (row == null && !blocked) row = RowAt(native, screen);
            }
            long id = 0;
            if (row != null) {
                if (kind != TargetKind.Monster && Contains(row, screen)) id = row.PlayerData?.player?.Id ?? 0L;
            } else if (!blocked && BattleSceneController.inst?.mainCamera != null) {
                var ray = BattleSceneController.inst.mainCamera.ScreenPointToRay(worldScreen);
                if (Physics.Raycast(ray, out RaycastHit info, 999f, _mask)) {
                    // First use the original markable collider lookup. Some hit colliders are
                    // nested below the animator or the owning Character rather than above it.
                    actor = info.collider.GetComponentInChildren<IMarkTarget>() as CharacterAnimator;
                    if (actor == null) actor = FindParentActor(info.collider);
                    if (actor != null) id = actor.owner?.player?.Id ?? 0L;
                }
            }
            var target = id != 0 ? native.Logic?.battle.GetPlayerDataById(id) : null;
            bool valid = target?.player != null && allowed.Contains(id) &&
                (kind == TargetKind.Player ? target.characterType == CharacterType.Hero :
                 kind == TargetKind.Monster ? target.characterType == CharacterType.Monster :
                 target.characterType == CharacterType.Hero || target.characterType == CharacterType.Monster);
            if (valid && actor != null) {
                // Use the current battle character's animator, not an arbitrary collider's component.
                var current = target!.CharacterInst?.characterAnimator;
                if (current == null || current.owner?.player?.Id != id) valid = false;
                else actor = current;
            }
            if (!valid) { row = null; actor = null; return 0; }
            return id;
        }

        private static CharacterAnimator? FindParentActor(Collider collider) {
            // Optional compatibility path; the standard native collider lookup remains primary.
            // Use non-generic component lookups to avoid introducing another AOT generic instantiation.
            try {
                var animator = collider.GetComponentInParent(typeof(CharacterAnimator)) as CharacterAnimator;
                return animator != null ? animator : (collider.GetComponentInParent(typeof(Character)) as Character)?.characterAnimator;
            } catch (Exception) { return null; }
        }

        private void SetHover(UIBattleInfo_Button_PlayerInfo? row, CharacterAnimator? actor) {
            if (!ReferenceEquals(row, _row) || actor != _actor) {
                Clear();
                _row = row; _actor = actor;
                if (_row != null && !_row.isDisposed && _row.image_Hover != null) _oldRow = _row.image_Hover.visible;
                if (_actor != null) _oldActor = _actor.Marked;
            }
            // Native roll-out/refresh can clear a hover while we are still aiming at it.
            // Reassert the original highlight only while the target is currently legal.
            if (_row != null && !_row.isDisposed && _row.image_Hover != null && !_row.image_Hover.visible) _row.OnMarkHoverEnter();
            if (_actor != null && !_actor.Marked) _actor.OnMarkHoverEnter();
        }
        internal void Clear() {
            var row = _row; var actor = _actor;
            _row = null; _actor = null;
            ClearLandHover();
            try { if (row != null && !row.isDisposed && row.image_Hover != null) { if (_oldRow) row.image_Hover.visible = true; else row.OnMarkHoverExit(); } } catch (Exception) { }
            try { if (actor != null) { if (_oldActor) actor.Marked = true; else actor.OnMarkHoverExit(); } } catch (Exception) { }
        }
    }
}
