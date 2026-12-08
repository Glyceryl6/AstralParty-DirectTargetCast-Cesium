using System;
using Core;
using Core.Mark;
using Core.Scene;
using Core.Unit;
using Cysharp.Threading.Tasks;
using FairyGUI;
using Google.Protobuf.Collections;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal readonly struct TargetHit {
        internal readonly long Id;
        internal readonly bool Valid;
        internal TargetHit(long id, bool valid) { Id = id; Valid = valid; }
    }

    internal sealed class Targeting {
        private static readonly Color InvalidColor = new Color(1f, .16f, .18f, 1f);
        private static readonly Color StockOutlineColor = new Color(1.7411011f, .6051623f, 0f, 1f);

        private UIBattleInfo_Button_PlayerInfo? _row;
        private CharacterAnimator? _actor;
        private bool _oldRow, _oldActor, _hoverValid;
        private Color _oldRowColor;
        private SpriteRenderer? _raisedSprite;
        private int _oldSpriteOrder, _raisedSpriteOrder;
        private UICom_AttrInfo? _raisedInfo;
        private int _oldInfoOrder, _raisedInfoOrder, _oldInfoIndex;
        private Color _oldInfoName, _oldInfoHP;
        private GGraph? _infoGlow;
        private readonly LandAimVisual _landVisual = new LandAimVisual();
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

        internal static UIBattleInfo_Button_PlayerInfo? FindActionRow(NativeContext native, long id) {
            var list = native.BattleInfoView?.com_BattlePlayer?.com_Container;
            if (list == null || id == 0) return null;
            var rows = new[] { list.com_Player_1, list.com_Player_2, list.com_Player_3, list.com_Player_4 };
            foreach (var row in rows) {
                if (row != null && !row.isDisposed && row.onStage && row.visible && row.PlayerData?.player?.Id == id)
                    return row;
            }
            return null;
        }

        internal static bool IsActionListPointer(NativeContext native, Vector2 point, long targetId = 0) {
            for (GObject? node = GRoot.inst.touchTarget; node != null; node = node.parent)
                if (node is UIBattleInfo_Button_PlayerInfo row)
                    return targetId == 0 || row.PlayerData?.player?.Id == targetId;
            var hitRow = RowAt(native, point);
            return hitRow != null && (targetId == 0 || hitRow.PlayerData?.player?.Id == targetId);
        }

        internal TargetHit DetectSkillHit(NativeContext native, TargetKind kind, RepeatedField<long> allowed, bool show) {
            Vector3 mouse = UnityEngine.Input.mousePosition;
            if (!OnScreen(new Vector2(mouse.x, Screen.height - mouse.y))) {
                if (show) Clear();
                return new TargetHit(0, false);
            }
            Vector2 point = Stage.inst.touchPosition;
            long id = Find(native, kind, allowed, point, mouse, GRoot.inst.touchTarget,
                out var row, out var actor, out bool valid);
            if (show) {
                if (id == 0) Clear();
                else SetHover(row, actor, valid);
            }
            return new TargetHit(id, valid);
        }

        internal long DetectSkill(NativeContext native, TargetKind kind, RepeatedField<long> allowed, bool show) {
            var hit = DetectSkillHit(native, kind, allowed, show);
            return hit.Valid ? hit.Id : 0;
        }

        internal TargetHit DetectCardHit(NativeContext native, TargetKind kind, RepeatedField<long> allowed,
            UIHandCard_Button_Card card, bool show, out Vector2 point, bool allowMonster = true,
            bool allowTeammates = true) {
            Vector2 cursor = Stage.inst.touchPosition;
            point = cursor;
            Vector3 mouse = UnityEngine.Input.mousePosition;
            if (!OnScreen(new Vector2(mouse.x, Screen.height - mouse.y)) || !OnScreen(cursor)) {
                if (show) Clear();
                return new TargetHit(0, false);
            }

            long cursorId = Find(native, kind, allowed, cursor, mouse, HitWithoutHand(native, cursor),
                out var cursorRow, out var cursorActor, out bool cursorValid, allowMonster, allowTeammates);
            if (cursorId != 0 && cursorValid) {
                if (show) SetHover(cursorRow, cursorActor, true);
                return new TargetHit(cursorId, true);
            }

            long bestValidId = 0, bestInvalidId = cursorId;
            float bestValidDistance = float.PositiveInfinity;
            float bestInvalidDistance = cursorId != 0 ? 0f : float.PositiveInfinity;
            UIBattleInfo_Button_PlayerInfo? bestValidRow = null, bestInvalidRow = cursorRow;
            CharacterAnimator? bestValidActor = null, bestInvalidActor = cursorActor;
            var art = card.com_Card;
            _corners[0] = ScreenPoint(art, 0, 0);
            _corners[1] = ScreenPoint(art, art.width, 0);
            _corners[2] = ScreenPoint(art, 0, art.height);
            _corners[3] = ScreenPoint(art, art.width, art.height);
            for (int i = 0; i < _corners.Length; i++) {
                Vector2 p = _corners[i];
                if (!OnScreen(p)) continue;
                float distance = (p - cursor).sqrMagnitude;
                var hit = HitWithoutHand(native, p);
                var world = new Vector3(p.x, Screen.height - p.y, 0f);
                long id = Find(native, kind, allowed, p, world, hit, out var row, out var actor,
                    out bool valid, allowMonster, allowTeammates);
                if (id == 0) continue;
                if (valid && distance < bestValidDistance) {
                    bestValidId = id; bestValidDistance = distance; bestValidRow = row; bestValidActor = actor; point = p;
                } else if (!valid && distance < bestInvalidDistance) {
                    bestInvalidId = id; bestInvalidDistance = distance; bestInvalidRow = row; bestInvalidActor = actor;
                }
            }

            if (bestValidId != 0) {
                if (show) SetHover(bestValidRow, bestValidActor, true);
                return new TargetHit(bestValidId, true);
            }
            if (show) {
                if (bestInvalidId == 0) Clear();
                else SetHover(bestInvalidRow, bestInvalidActor, false);
            }
            return new TargetHit(bestInvalidId, false);
        }

        internal long DetectCard(NativeContext native, TargetKind kind, RepeatedField<long> allowed,
            UIHandCard_Button_Card card, bool show, out Vector2 point, bool allowMonster = true,
            bool allowTeammates = true) {
            var hit = DetectCardHit(native, kind, allowed, card, show, out point, allowMonster, allowTeammates);
            return hit.Valid ? hit.Id : 0;
        }

        // A world-click picker has no dragged card artwork. It uses the cursor only and
        // can return an identifiable target even when no allowed-list was supplied.
        internal TargetHit DetectPanelTarget(NativeContext native, TargetKind kind,
            RepeatedField<long>? allowed, bool show, bool allowPlayerRows = true) {
            Vector3 mouse = UnityEngine.Input.mousePosition;
            Vector2 point = Stage.inst.touchPosition;
            if (!OnScreen(new Vector2(mouse.x, Screen.height - mouse.y)) || !OnScreen(point)) {
                if (show) Clear();
                return new TargetHit(0, false);
            }
            GObject? uiHit = GRoot.inst.touchTarget;
            // A full-screen hand container is not a real interactive card. Allow the
            // existing hit-test helper to see the map nameplate below it, if necessary.
            if (ReferenceEquals(uiHit, native.View) || ReferenceEquals(uiHit, native.View?.container_Card))
                uiHit = HitWithoutHand(native, point);
            long id = Find(native, kind, allowed, point, mouse, uiHit,
                out var row, out var actor, out bool valid, worldPicker: true, allowPlayerRows: allowPlayerRows);
            if (show) {
                if (id == 0) Clear();
                else SetHover(row, actor, valid);
            }
            return new TargetHit(id, valid);
        }

        internal void SetWorldCharacterHover(NativeContext native, long targetId, bool valid, bool highlightActionRow = false) {
            var target = native.Logic?.battle.GetPlayerDataById(targetId);
            var actor = target?.CharacterInst?.characterAnimator;
            var row = highlightActionRow ? FindActionRow(native, targetId) : null;
            if (target?.player == null || (actor == null && row == null)) {
                Clear(); return;
            }
            if (actor != null && actor.IsHide()) actor = null;
            SetHover(row, actor, valid);
            if (target.characterType == CharacterType.Monster && valid && actor != null)
                RaiseSelectedMonster(native, targetId, actor);
            else RestoreSelectedMonster();
        }

        // Use native CharacterAnimator outline; only change display order for the selected
        // monster, never its position/collider or gameplay state. Restore owned changes.
        private void RaiseSelectedMonster(NativeContext native, long id, CharacterAnimator actor) {
            try {
                var sprite = actor.GetComponent<SpriteRenderer>();
                if (sprite != _raisedSprite) {
                    RestoreSelectedMonster();
                    if (sprite != null) {
                        int top = sprite.sortingOrder;
                        foreach (var other in native.Logic!.battle.PlayerDatas) {
                            var renderer = other?.CharacterInst?.characterAnimator?.GetComponent<SpriteRenderer>();
                            if (renderer != null && renderer != sprite && renderer.sortingLayerID == sprite.sortingLayerID)
                                top = Mathf.Max(top, renderer.sortingOrder);
                        }
                        _raisedSprite = sprite; _oldSpriteOrder = sprite.sortingOrder;
                        _raisedSpriteOrder = Mathf.Min(32767, top + 1);
                        sprite.sortingOrder = _raisedSpriteOrder;
                    }
                }
                var container = native.BattleInfoView?.com_AttrInfos;
                if (container == null || container.isDisposed) return;
                UICom_AttrInfo? info = null;
                for (int i = 0; i < container.numChildren; i++) {
                    if (container.GetChildAt(i) is UICom_AttrInfo entry && entry.PlayerData?.player?.Id == id) { info = entry; break; }
                }
                if (ReferenceEquals(info, _raisedInfo) || info == null || info.isDisposed) return;
                RestoreInfo();
                _raisedInfo = info; _oldInfoOrder = info.sortingOrder; _oldInfoIndex = container.GetChildIndex(info);
                _oldInfoName = info.txt_Name.color; _oldInfoHP = info.txt_HP.color;
                int topInfo = info.sortingOrder;
                for (int i = 0; i < container.numChildren; i++) topInfo = Mathf.Max(topInfo, container.GetChildAt(i).sortingOrder);
                _raisedInfoOrder = topInfo + 1;
                info.sortingOrder = _raisedInfoOrder;
                var gold = new Color(1f, .83f, .42f, 1f);
                info.txt_Name.color = gold; info.txt_HP.color = gold;
                _infoGlow = new GGraph { name = "DirectTargetCast.SelectedMonsterInfo", touchable = false };
                info.AddChildAt(_infoGlow, 0);
                _infoGlow.SetXY(-3f, -3f);
                _infoGlow.SetSize(info.width + 6f, info.height + 6f);
                _infoGlow.shape.DrawRoundRect(2f, gold, new Color(.12f, .09f, .04f, .30f), 7f, 7f, 7f, 7f);
            } catch (Exception) { RestoreSelectedMonster(); }
        }

        private void RestoreInfo() {
            var info = _raisedInfo; _raisedInfo = null;
            var glow = _infoGlow; _infoGlow = null;
            try { if (glow != null && !glow.isDisposed) { glow.RemoveFromParent(); glow.Dispose(); } } catch (Exception) { }
            try {
                if (info != null && !info.isDisposed) {
                    info.txt_Name.color = _oldInfoName; info.txt_HP.color = _oldInfoHP;
                    if (info.sortingOrder == _raisedInfoOrder) {
                        info.sortingOrder = _oldInfoOrder;
                        if (_oldInfoOrder == 0 && info.parent != null)
                            info.parent.SetChildIndex(info, Mathf.Clamp(_oldInfoIndex, 0, info.parent.numChildren - 1));
                    }
                }
            } catch (Exception) { }
        }

        private void RestoreSelectedMonster() {
            RestoreInfo();
            var sprite = _raisedSprite; _raisedSprite = null;
            try { if (sprite != null && sprite.sortingOrder == _raisedSpriteOrder) sprite.sortingOrder = _oldSpriteOrder; } catch (Exception) { }
        }

        internal void SetPreviewMonsterHover(NativeContext native, long targetId, bool valid) {
            if (native.Logic?.battle.GetPlayerDataById(targetId)?.characterType != CharacterType.Monster) { Clear(); return; }
            RestoreSelectedMonster();
            SetHover(null, native.Logic?.battle.GetPlayerDataById(targetId)?.CharacterInst?.characterAnimator, valid);
        }

        private static bool PassiveWorldWindow(Window window) => window is BattleLandTipWindow ||
            window is TipsWindow || window is SystemTipsWindow || window is OperateTimeWindow ||
            window is GameInfoWindow || window is ExpressionListWindow || ReferenceEquals(window, UIManager.inst.expression);

        internal UnitLand? DetectLand(NativeContext native, int range, bool building, bool show) {
            UnitLand? candidate = DetectLandCandidate(native, range, building, out bool valid);
            if (show) SetLandHover(valid ? candidate : null, true);
            return valid ? candidate : null;
        }

        internal UnitLand? DetectPanelLand(NativeContext native, int range, bool building, bool show, out bool valid) {
            var land = DetectLandCandidate(native, range, building, out valid);
            if (show) SetLandHover(land, valid);
            return land;
        }

        private UnitLand? DetectLandCandidate(NativeContext native, int range, bool building, out bool valid) {
            valid = false;
            Vector3 mouse = UnityEngine.Input.mousePosition;
            Vector2 screen = Stage.inst.touchPosition;
            if (!OnScreen(new Vector2(mouse.x, Screen.height - mouse.y)) || !OnScreen(screen) ||
                BattleSceneController.inst?.mainCamera == null) return null;

            GObject? hit = HitWithoutHand(native, screen);
            bool blocked = Contains(native.View?.btn_Move, screen) ||
                Contains(native.View?.com_Skill?.btn_Skill, screen);
            if (!blocked && !IsMapNameplate(hit)) {
                for (GObject? node = hit; node != null; node = node.parent) {
                    if (node is GButton || node is GTextInput || node is UIHandCard_Button_Card ||
                        (node is Window window && !PassiveWorldWindow(window))) {
                        blocked = true; break;
                    }
                }
            }
            if (blocked) return null;

            UnitLand? land = null;
            var ray = BattleSceneController.inst.mainCamera.ScreenPointToRay(mouse);
            // Resolve a preview or occupied building collider to its own land.
            // Keep the stock single-ray Unity binding (no new RaycastAll dependency).
            if (Physics.Raycast(ray, out RaycastHit info, 999f, _landMask)) {
                var frame = info.collider.GetComponentInParent(typeof(PlatformFrame)) as PlatformFrame;
                if (frame != null) land = frame.GetComponentInParent<UnitLand>();
                if (land == null) {
                    var slot = info.collider.GetComponentInParent(typeof(LandBuilding)) as LandBuilding;
                    if (slot != null) land = slot.land;
                }
                if (land == null) land = info.collider.GetComponentInParent(typeof(UnitLand)) as UnitLand;
            }
            if (land == null) return null;

            valid = SimpleSingletonProvider<LandManager>.hasInstance;
            if (valid && range >= 0) {
                var origin = native.Self?.CharacterInst?.standLand;
                valid = origin != null && SimpleSingletonProvider<LandManager>.inst.CheckDistance(origin.Id, land.Id, range, 0);
            }
            if (valid && building) {
                if (!SimpleSingletonProvider<LandBuildingManager>.hasInstance) valid = false;
                else {
                    var manager = SimpleSingletonProvider<LandBuildingManager>.inst;
                    valid = manager.CheckLandBuilding(land.Id);
                    if (valid) {
                        var slot = manager.GetLandBuildingByLandId(land.Id);
                        valid = slot != null && !slot.HasBuilding();
                    }
                }
            }
            return land;
        }

        private void SetLandHover(UnitLand? land, bool valid) => _landVisual.Update(land, valid);
        internal void HighlightLand(UnitLand land) => SetLandHover(land, true);
        private void ClearLandHover() => _landVisual.Clear();
        internal void DisposeLandVisual() => _landVisual.Dispose();

        private GObject? HitWithoutHand(NativeContext native, Vector2 screen) {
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
                if (display != null && native.View != null && !native.View.isDisposed) display.touchable = touchable;
                HitTestContext.ClearRaycastHitCache();
                HitTestContext.screenPoint = savedScreen; HitTestContext.worldPoint = savedWorld;
                HitTestContext.direction = savedDirection; HitTestContext.camera = savedCamera;
                HitTestContext.forTouch = savedForTouch;
            }
        }

        private static bool IsMapNameplate(GObject? hit) {
            for (GObject? node = hit; node != null; node = node.parent)
                if (node is UICom_AttrInfo || node is UICom_PlayerAttrInfo) return true;
            return false;
        }

        private long Find(NativeContext native, TargetKind kind, RepeatedField<long>? allowed, Vector2 screen,
            Vector3 worldScreen, GObject? hit, out UIBattleInfo_Button_PlayerInfo? row,
            out CharacterAnimator? actor, out bool valid, bool allowMonster = true, bool allowTeammates = true,
            bool worldPicker = false, bool allowPlayerRows = true) {
            row = null; actor = null; valid = false;
            if (!OnScreen(screen)) return 0;
            bool blocked = Contains(native.View?.btn_Move, screen) || Contains(native.View?.com_Skill?.btn_Skill, screen);
            if (!blocked) {
                // Like MarkDetectionSystem: only an explicit action-row UI target wins.
                // Floating character information is not a map target; ignore its whole subtree.
                if (worldPicker && IsMapNameplate(hit)) hit = null;
                for (GObject? node = hit; node != null; node = node.parent) {
                    if (node is UIBattleInfo_Button_PlayerInfo entry) { row = entry; break; }
                    if (node is GButton || node is GTextInput || node is UIHandCard_Button_Card || node == native.View?.com_Skill ||
                        (node is Window window && !(worldPicker ? PassiveWorldWindow(window) : ReferenceEquals(window, UIManager.inst.expression)))) blocked = true;
                }
                if (row == null && !blocked) row = RowAt(native, screen);
            }
            long id = 0;
            if (row != null) {
                if (!allowPlayerRows) { row = null; return 0; }
                id = row.PlayerData?.player?.Id ?? 0L;
            } else if (!blocked && BattleSceneController.inst?.mainCamera != null) {
                var ray = BattleSceneController.inst.mainCamera.ScreenPointToRay(worldScreen);
                if (Physics.Raycast(ray, out RaycastHit info, 999f, _mask)) {
                    actor = info.collider.GetComponentInChildren<IMarkTarget>() as CharacterAnimator;
                    if (actor == null) actor = FindParentActor(info.collider);
                    if (actor != null) id = actor.owner?.player?.Id ?? 0L;
                }
            }
            if (id == 0) { row = null; actor = null; return 0; }
            var target = native.Logic?.battle.GetPlayerDataById(id);
            if (target == null) { actor = null; return id; }
            // This switch is used only by physical hand-card dragging. World-click
            // selection and click-to-aim retain their native target discovery behavior.
            if (!allowMonster && target.characterType == CharacterType.Monster) {
                row = null; actor = null;
                return 0;
            }
            // 拖动原版手牌时，可单独禁止直接命中队友，避免把作用于队友/自己的牌误给队友；
            // 自己仍保留直接施放。未识别出自己时按最安全的方式处理。
            if (!allowTeammates && target.characterType == CharacterType.Hero &&
                id != (native.Self?.player.Id ?? 0L)) {
                row = null; actor = null;
                return 0;
            }
            if (target.player == null) { actor = null; return id; }
            if (actor != null) {
                var current = target.CharacterInst?.characterAnimator;
                if (current == null || current.owner?.player?.Id != id) actor = null;
                else actor = current;
            }
            bool kindValid = kind == TargetKind.Player ? target.characterType == CharacterType.Hero :
                kind == TargetKind.Monster ? target.characterType == CharacterType.Monster :
                target.characterType == CharacterType.Hero || target.characterType == CharacterType.Monster;
            bool objectValid = row != null || actor != null;
            valid = objectValid && kindValid && allowed != null && allowed.Contains(id);
            return id;
        }

        private static CharacterAnimator? FindParentActor(Collider collider) {
            try {
                var animator = collider.GetComponentInParent(typeof(CharacterAnimator)) as CharacterAnimator;
                return animator != null ? animator : (collider.GetComponentInParent(typeof(Character)) as Character)?.characterAnimator;
            } catch (Exception) { return null; }
        }

        private void SetHover(UIBattleInfo_Button_PlayerInfo? row, CharacterAnimator? actor, bool valid) {
            if (!ReferenceEquals(row, _row) || actor != _actor || valid != _hoverValid) {
                Clear();
                _row = row; _actor = actor; _hoverValid = valid;
                if (_row != null && !_row.isDisposed && _row.image_Hover != null) {
                    _oldRow = _row.image_Hover.visible;
                    _oldRowColor = _row.image_Hover.color;
                    _row.OnMarkHoverEnter();
                    if (!valid) _row.image_Hover.color = InvalidColor;
                }
                if (_actor != null) {
                    _oldActor = _actor.Marked;
                    _actor.OnMarkHoverEnter();
                    if (!valid) SetActorOutline(_actor, InvalidColor);
                }
            }
            if (_row != null && !_row.isDisposed && _row.image_Hover != null) {
                if (!_row.image_Hover.visible) _row.OnMarkHoverEnter();
                _row.image_Hover.color = valid ? _oldRowColor : InvalidColor;
            }
            if (_actor != null && !_actor.Marked) {
                _actor.OnMarkHoverEnter();
                if (!_hoverValid) SetActorOutline(_actor, InvalidColor);
            }
        }

        private static void SetActorOutline(CharacterAnimator actor, Color color) {
            try {
                var outline = actor.GetComponent<CharacterOutlineController>();
                if (outline != null) outline.SetOutline(true, color).Forget();
            } catch (Exception) { }
        }

        internal void Clear() {
            RestoreSelectedMonster();
            var row = _row; var actor = _actor;
            bool oldRow = _oldRow, oldActor = _oldActor;
            Color oldRowColor = _oldRowColor;
            _row = null; _actor = null; _oldRow = false; _oldActor = false; _hoverValid = false;
            try {
                if (row != null && !row.isDisposed && row.image_Hover != null) {
                    row.image_Hover.color = oldRowColor;
                    if (oldRow) row.image_Hover.visible = true;
                    else row.OnMarkHoverExit();
                }
            } catch (Exception) { }
            try {
                if (actor != null) {
                    if (oldActor) { actor.Marked = true; SetActorOutline(actor, StockOutlineColor); }
                    else actor.OnMarkHoverExit();
                }
            } catch (Exception) { }
            ClearLandHover();
        }
    }
}
