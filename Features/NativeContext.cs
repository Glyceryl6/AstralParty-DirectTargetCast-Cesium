using System;
using System.Collections.Generic;
using System.Reflection;
using Core;
using Core.Mark;
using Core.Scene;
using GameLogic;
using FairyGUI;
using Google.Protobuf.Collections;
using Tools;
using UI;

namespace DirectTargetCast.Features {
    internal sealed class NativeContext {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly FieldInfo _panels = typeof(UIManager).GetField("_cachedPanelDict", PrivateInstance) ?? throw new MissingFieldException("UIManager._cachedPanelDict");
        private readonly FieldInfo _cards = typeof(HandCardPanel).GetField("cardItemList", PrivateInstance) ?? throw new MissingFieldException("HandCardPanel.cardItemList");
        private readonly FieldInfo _removed = typeof(HandCardPanel).GetField("removeCardItemList", PrivateInstance) ?? throw new MissingFieldException("HandCardPanel.removeCardItemList");
        private readonly MethodInfo _forbid = typeof(HandCardPanel).GetMethod("ForbidOperate", PrivateInstance) ?? throw new MissingMethodException("HandCardPanel.ForbidOperate");
        private readonly MethodInfo _zoom = typeof(HandCardPanel).GetMethod("LookCardByZoom", PrivateInstance) ?? throw new MissingMethodException("HandCardPanel.LookCardByZoom");
        private readonly MethodInfo _cardTargets = typeof(Card).GetMethod("GetTargetPlayers", PrivateInstance) ?? throw new MissingMethodException("Card.GetTargetPlayers");
        private readonly FieldInfo? _popups = typeof(GRoot).GetField("_popupStack", PrivateInstance);
        private readonly Dictionary<Type, MethodInfo?> _skillMethods = new Dictionary<Type, MethodInfo?>();
        internal HandCardPanel? Panel;
        internal UIHandCardPanel? View;
        internal UIBattleInfoPanel? BattleInfoView;
        internal List<UIHandCard_Button_Card>? Cards;
        internal List<UIHandCard_Button_Card>? Removed;
        internal GameLogicManager? Logic;
        internal BattlePlayerData? Self;
        internal RoomInfo? Room;
        internal long Sn => Logic?.action?.CardSN ?? 0L;

        internal bool Refresh() {
            Panel = null; View = null; BattleInfoView = null; Cards = null; Removed = null; Logic = null; Self = null; Room = null;
            if (!SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance ||
                SimpleSingletonProvider<Core.Scene.SceneManager>.inst.currentType?.Value != SceneType.Battle ||
                !SimpleSingletonProvider<GameLogicManager>.hasInstance || !UIManager.hasInstance) return false;
            var logic = SimpleSingletonProvider<GameLogicManager>.inst;
            var room = logic.room?.curRoomInfo;
            if (room?.info == null || logic.room.roomController.roomStateType != RoomStateType.RUNNING ||
                logic.replay?.Session == null || logic.replay.Session.IsReplay || logic.watch == null || logic.watch.PlayerIsWatcher() ||
                logic.battle == null || !logic.battle.clientFinishReady || logic.account == null ||
                (!room.IsPVE() && !room.IsCampaign()) || room.MapType == 2 || room.MapType == 10) return false;
            var self = logic.battle.GetSelfPlayerData();
            if (self?.player == null || self.characterType != CharacterType.Hero || self.player.Id != logic.account.GetPlayerID() || self.CharacterInst == null) return false;
            if (!(_panels.GetValue(UIManager.inst) is Dictionary<UIPanelType, IBasePanel> dict) ||
                !dict.TryGetValue(UIPanelType.HandCard, out var p) || !(p is HandCardPanel panel) || !panel.IsOpen()) return false;
            var view = panel.UIObject;
            if (view == null || view.isDisposed || !view.onStage || !view.visible) return false;
            var cards = _cards.GetValue(panel) as List<UIHandCard_Button_Card>;
            var removed = _removed.GetValue(panel) as List<UIHandCard_Button_Card>;
            if (cards == null || removed == null) return false;
            if (dict.TryGetValue(UIPanelType.BattleInfo, out var info) && info is BattleInfoPanel battlePanel && battlePanel.IsOpen())
                BattleInfoView = battlePanel.UIObject;
            Panel = panel; View = view; Cards = cards; Removed = removed; Logic = logic; Self = self; Room = room;
            return true;
        }

        internal bool TryGetSkillVisualContext(out UIHandCardPanel? view, out Skill? skill, out RoomInfo? room) {
            view = null; skill = null; room = null;
            if (!SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance ||
                SimpleSingletonProvider<Core.Scene.SceneManager>.inst.currentType?.Value != SceneType.Battle ||
                !SimpleSingletonProvider<GameLogicManager>.hasInstance || !UIManager.hasInstance) return false;

            var logic = SimpleSingletonProvider<GameLogicManager>.inst;
            var currentRoom = logic.room?.curRoomInfo;
            if (currentRoom?.info == null || logic.room == null || logic.room.roomController == null || logic.room.roomController.roomStateType != RoomStateType.RUNNING ||
                logic.replay?.Session == null || logic.replay.Session.IsReplay || logic.watch == null || logic.watch.PlayerIsWatcher() ||
                logic.battle == null || !logic.battle.clientFinishReady || logic.account == null) return false;
            if (!currentRoom.IsPVP() && !currentRoom.IsPVE() && !currentRoom.IsCampaign()) return false;

            var self = logic.battle.GetSelfPlayerData();
            if (self?.player == null || self.CharacterInst?.skill == null || self.player.Id != logic.account.GetPlayerID()) return false;
            if (!(_panels.GetValue(UIManager.inst) is Dictionary<UIPanelType, IBasePanel> dict) ||
                !dict.TryGetValue(UIPanelType.HandCard, out var panelObject) ||
                !(panelObject is HandCardPanel panel) || !panel.IsOpen()) return false;
            var panelView = panel.UIObject;
            if (panelView == null || panelView.isDisposed || !panelView.onStage || !panelView.visible) return false;

            view = panelView;
            skill = self.CharacterInst.skill;
            room = currentRoom;
            return true;
        }

        internal bool CanAct(long attempted, bool allowCardPreview = false) {
            if (View == null || Logic?.action == null || Self?.Property == null || Room == null ||
                Self.Property.HP.Value <= 0 || Logic.action.playerAction != PlayerActionEnum.CARD ||
                Sn == 0L || Sn == attempted || Room._finishSn.Contains(Sn) || !View.container_Card.touchable ||
                MarkInputConsume.IsConsumed() || BattleSceneController.inst == null || BattleSceneController.inst.MarkManager == null ||
                BattleSceneController.inst.MarkManager.IsActive || FairyGUI.GRoot.inst.hasModalWindow || FairyGUI.GRoot.inst.modalWaiting || (GRoot.inst.hasAnyPopup && (!allowCardPreview || !OnlyCardPreviewPopup())) ||
                UIManager.inst.cardWindow.isShowing || UIManager.inst.battleSelectMonster.isShowing) return false;
            return Room.IsCampaign() || OperationTimer.GetOperateTimer(Sn) != null;
        }
        // The stock skill button checks the active CARD sequence and SkillUsable state.
        // Do not apply the card duplicate guard or hand-container touchable flag here:
        // they can remain stale after a cooldown reduction. Keep the operation timer as
        // an expiry guard so a timed-out action cannot be used from the picker.
        internal bool CanReleaseSkill() {
            if (View == null || Logic?.action == null || Self?.Property == null || Room == null ||
                Self.Property.HP.Value <= 0 || Logic.action.playerAction != PlayerActionEnum.CARD || Sn == 0L ||
                MarkInputConsume.IsConsumed() || BattleSceneController.inst == null || BattleSceneController.inst.MarkManager == null ||
                BattleSceneController.inst.MarkManager.IsActive || FairyGUI.GRoot.inst.hasModalWindow || FairyGUI.GRoot.inst.modalWaiting ||
                (GRoot.inst.hasAnyPopup && !OnlyCardPreviewPopup()) ||
                UIManager.inst.cardWindow.isShowing || UIManager.inst.battleSelectMonster.isShowing) return false;
            return Room.IsCampaign() || OperationTimer.GetOperateTimer(Sn) != null;
        }
        // CardScope(true) opens battlePreMonster as a popup even before a drag begins.
        // Ignore ONLY that read-only preview, not other dialogs or popups.
        private bool OnlyCardPreviewPopup() {
            var preview = UIManager.inst.battlePreMonster;
            if (preview == null || preview.isDisposed || !(_popups?.GetValue(GRoot.inst) is List<GObject> popups)) return false;
            foreach (var popup in popups) if (!ReferenceEquals(popup, preview)) return false;
            return true;
        }
        internal void CloseCardPreview() {
            var preview = UIManager.inst.battlePreMonster;
            if (preview == null || preview.isDisposed) return;
            var root = GRoot.inst;
            // HidePopup removes the stack entry; HideImmediately alone does not.
            if (root.hasAnyPopup && OnlyCardPreviewPopup()) root.HidePopup(preview);
            if (!root.hasAnyPopup && preview.isShowing) preview.HideImmediately();
        }
        internal RepeatedField<long>? CardTargets(Card card) => _cardTargets.Invoke(card, null) as RepeatedField<long>;
        internal RepeatedField<long>? SkillTargets(Skill skill) {
            Type type = skill.GetType();
            if (!_skillMethods.TryGetValue(type, out var method)) {
                // Only a verified target-selection method; never invoke SkillReleaseAction here.
                // Temporary skills 30701/30702 inherit a private selector from Skill_307.
                // Find the closest declaration, including private methods on the base class.
                for (Type? owner = type; owner != null && typeof(Skill).IsAssignableFrom(owner); owner = owner.BaseType) {
                    method = owner.GetMethod("GetTargetPlayers", PrivateInstance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (method != null) break;
                }
                _skillMethods.Add(type, method);
            }
            return method?.Invoke(skill, null) as RepeatedField<long>;
        }
        internal void Forbid() => _forbid.Invoke(Panel, null);
        // Recover only when no native send was attempted and the action is still the same.
        internal void RecoverBeforeSend(long sn) {
            if (Logic?.action == null || Room == null || Sn != sn || Room._finishSn.Contains(sn)) return;
            Logic.card.signal.resetCardList.Dispatch();
        }
        internal void MoveUsedCard(UIHandCard_Button_Card card) {
            if (!Cards!.Remove(card)) throw new InvalidOperationException(Lang.Get("error_card_left_hand"));
            if (!Removed!.Contains(card)) Removed.Add(card);
            _zoom.Invoke(Panel, new object[] { false });
        }
    }
}
