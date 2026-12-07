using System;
using System.Reflection;
using Core.Net;
using CesiumLoader.SDK.Logging;
using Cysharp.Threading.Tasks;
using GameLogic;
using Google.Protobuf.Collections;
using party.protocol;
using Tools;
using UI;

namespace DirectTargetCast.Features {
    /// <summary>
    /// Skips the cosmetic result-card display on this client for the local player
    /// and, optionally, for teammates. The server result and gameplay effects are
    /// still processed by the original CardLogic callback.
    /// </summary>
    internal sealed class EffectCardResultSkip : IDisposable {
        private const string NativeCallbackName = "OnUseEffectCardS2CServerCallBack";

        private readonly UseEffectCardS2CRPC.OnUseEffectCardS2CServerDelegate _handler;
        private UseEffectCardS2CRPC? _rpc;
        private UseEffectCardS2CRPC.OnUseEffectCardS2CServerDelegate? _original;
        private bool _skipSelf;
        private bool _skipTeammates;
        private bool _disposed;
        private bool _warned;

        internal EffectCardResultSkip() {
            _handler = Handle;
        }

        internal void Configure(bool skipSelf, bool skipTeammates) {
            _skipSelf = skipSelf;
            _skipTeammates = skipTeammates;
            if (!ShouldIntercept) Restore();
        }

        private bool ShouldIntercept => _skipSelf || _skipTeammates;

        internal void Tick() {
            if (_disposed) return;
            if (!ShouldIntercept) {
                Restore();
                return;
            }

            try {
                if (!MonoSingletonProvider<NetManager>.hasInstance) return;
                var rpc = MonoSingletonProvider<NetManager>.inst.RPC?.UseEffectCardS2C;
                if (rpc == null) return;

                var current = rpc.OnUseEffectCardS2CServerCallBackAsync;
                if (ReferenceEquals(current, _handler)) {
                    _rpc = rpc;
                    return;
                }

                // If another mod combined our delegate with its own callback,
                // unwrap only our entry and keep the other callbacks in the chain.
                if (current != null && ContainsHandler(current)) {
                    var unwrapped = Delegate.Remove(current, _handler) as UseEffectCardS2CRPC.OnUseEffectCardS2CServerDelegate;
                    if (!ReferenceEquals(_rpc, rpc)) Restore();
                    _rpc = rpc;
                    if (unwrapped != null) {
                        _original = unwrapped;
                        rpc.OnUseEffectCardS2CServerCallBackAsync = _handler;
                    }
                    return;
                }

                // Reattach only when the game has restored its own callback (for
                // example after reconnect). Do not replace an unrelated mod's delegate.
                if (current == null || current.Method.DeclaringType != typeof(CardLogic) ||
                    current.Method.Name != NativeCallbackName)
                    return;

                if (!ReferenceEquals(_rpc, rpc)) Restore();
                _rpc = rpc;
                _original = current;
                rpc.OnUseEffectCardS2CServerCallBackAsync = _handler;
            } catch (Exception ex) {
                Restore();
                if (!_warned) {
                    _warned = true;
                    SdkLog.Warn("DirectTargetCast", "卡牌快速结算功能暂不可用，已保留原版流程：" + ex.Message);
                }
            }
        }

        private UniTask Handle(UseEffectCardS2C model, int errId, bool isDispatch) {
            var original = _original;
            if (original == null) return UniTask.CompletedTask;

            if (!TryReplaceCardCallback(model, errId, out var actions, out var originalCard, out var skippedCard))
                return original(model, errId, isDispatch);

            try {
                return original(model, errId, isDispatch);
            } finally {
                if (actions.TryGetValue(model.CardId, out var current) && ReferenceEquals(current, skippedCard))
                    actions[model.CardId] = originalCard;
            }
        }

        private bool TryReplaceCardCallback(
            UseEffectCardS2C model,
            int errId,
            out System.Collections.Generic.Dictionary<int, Card> actions,
            out Card originalCard,
            out SkippedCardCallback skippedCard) {
            actions = null!;
            originalCard = null!;
            skippedCard = null!;

            try {
                if (!ShouldSkipResult(model, errId)) return false;
                if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return false;
                var cardLogic = SimpleSingletonProvider<GameLogicManager>.inst.card;
                if (cardLogic == null || !cardLogic.cardActions.TryGetValue(model.CardId, out var card) ||
                    card == null || card.Config == null || !SupportsResultSkip(card))
                    return false;

                actions = cardLogic.cardActions;
                originalCard = card;
                skippedCard = new SkippedCardCallback(card);
                actions[model.CardId] = skippedCard;
                return true;
            } catch (Exception ex) {
                if (!_warned) {
                    _warned = true;
                    SdkLog.Warn("DirectTargetCast", "无法临时跳过卡牌展示，已保留原版流程：" + ex.Message);
                }
                return false;
            }
        }

        private static bool SupportsResultSkip(Card card) {
            if (card.Config.CardType == CardType.Effect) return true;
            // The stock building callback only shows the result window. Building
            // placement and attribute updates are handled separately by CardAttrShow.
            // Keep unknown overrides on the native path in case a later card adds work.
            return card.Config.CardType == CardType.Build && card is Card_Building &&
                card.GetType().GetMethod(nameof(Card.CardCallBack))?.DeclaringType == typeof(Card_Building);
        }

        private bool ShouldSkipResult(UseEffectCardS2C model, int errId) {
            if (!ShouldIntercept || model == null || errId != 0 || model.UseSkill ||
                model.CardId == 0 || model.EnterReverse)
                return false;

            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return false;
            var battle = SimpleSingletonProvider<GameLogicManager>.inst.battle;
            if (battle == null) return false;

            // GetSelfPlayerData also resolves the subscribed player in spectator mode.
            // If either player or team information is unavailable, keep the native animation.
            var viewer = battle.GetSelfPlayerData();
            var actor = battle.GetPlayerDataById(model.PlayerId);
            if (viewer?.player == null || actor?.player == null) return false;

            if (viewer.player.Id == model.PlayerId) return _skipSelf;
            return _skipTeammates && actor.player.TeamId == viewer.player.TeamId;
        }

        private bool ContainsHandler(UseEffectCardS2CRPC.OnUseEffectCardS2CServerDelegate callback) {
            foreach (var item in callback.GetInvocationList())
                if (Equals(item, _handler)) return true;
            return false;
        }

        private void Restore() {
            var rpc = _rpc;
            bool detached = false;
            if (rpc != null) {
                var current = rpc.OnUseEffectCardS2CServerCallBackAsync;
                if (ReferenceEquals(current, _handler)) {
                    rpc.OnUseEffectCardS2CServerCallBackAsync = _original;
                    detached = true;
                } else if (current != null && ContainsHandler(current)) {
                    var remaining = Delegate.Remove(current, _handler) as UseEffectCardS2CRPC.OnUseEffectCardS2CServerDelegate;
                    rpc.OnUseEffectCardS2CServerCallBackAsync = remaining ?? _original;
                    detached = true;
                }
            }
            _rpc = null;
            if (detached) _original = null;
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            _skipSelf = false;
            _skipTeammates = false;
            Restore();
        }

        private sealed class SkippedCardCallback : Card {
            private static readonly FieldInfo? UsingCardConfig = typeof(CardWindow).GetField("_UsingCardConfig", BindingFlags.Instance | BindingFlags.NonPublic);
            private readonly bool _restoreWalkDirections;

            internal SkippedCardCallback(Card source) {
                config = source.Config;
                cardId = config.Id;
                // These two cards perform movement-state cleanup after the stock
                // result window. Preserve that work even though the window is skipped.
                _restoreWalkDirections = cardId == 20011 || cardId == 20026;
            }

            public override UniTask CardCallBack(long PlayerId, RepeatedField<long> TargetIds, bool reverse, int OriginalCardId) {
                if (_restoreWalkDirections && SimpleSingletonProvider<GameLogicManager>.hasInstance) {
                    try {
                        var player = SimpleSingletonProvider<GameLogicManager>.inst.battle.GetPlayerDataById(PlayerId);
                        if (player?.CharacterInst != null) {
                            player.CharacterInst.ResetFromLandId(-1);
                            player.CharacterInst.ShowWalkDirections(null);
                        }
                    } catch (Exception ex) {
                        SdkLog.Warn("DirectTargetCast", "恢复卡牌移动状态失败：" + ex.Message);
                    }
                }
                CloseMatchingLocalCardWindow(PlayerId);
                return UniTask.CompletedTask;
            }

            // RefreshResult normally hides the window. If the stock confirmation UI
            // was opened before a successful local request, skipping RefreshResult must
            // still perform that cleanup. Never cancel a card or close a remote player's
            // window, a reverse result, a skill selection, or an unrelated dialog.
            private void CloseMatchingLocalCardWindow(long playerId) {
                try {
                    if (!SimpleSingletonProvider<GameLogicManager>.hasInstance || !UIManager.hasInstance ||
                        SimpleSingletonProvider<GameLogicManager>.inst.account?.GetPlayerID() != playerId) return;
                    var window = UIManager.inst.cardWindow;
                    if (window == null || !window.isShowing || !(window.contentPane is UICardWindow view) ||
                        !(UsingCardConfig?.GetValue(window) is CardInfoConfigure active) || active.Id != cardId) return;
                    int page = view.showContent.selectedIndex;
                    if (config.CardType == CardType.Build) {
                        if (page != 0 && !(page == 1 && view.com_UseCard.type.selectedIndex == 4)) return;
                    } else if (page != 0) return;
                    window.OnCloseWin();
                } catch (Exception ex) {
                    SdkLog.Warn("DirectTargetCast", "关闭已使用卡牌的原版窗口失败：" + ex.Message);
                }
            }
        }
    }
}
