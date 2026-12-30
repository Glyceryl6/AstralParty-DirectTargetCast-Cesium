using System;
using System.Collections.Generic;
using System.Reflection;
using Core.Net;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Networking;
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
        private IDisposable? _subscription;
        private bool _skipSelf;
        private bool _skipTeammates;
        private bool _disposed;
        private bool _warned;
        private readonly Dictionary<int, ActiveSkip> _activeSkips = new Dictionary<int, ActiveSkip>();

        private sealed class ActiveSkip {
            internal SkippedCardCallback Wrapper = null!;
            internal int Count;
        }

        internal void Configure(bool skipSelf, bool skipTeammates) {
            _skipSelf = skipSelf;
            _skipTeammates = skipTeammates;
            SyncSubscription();
        }

        private bool ShouldIntercept => _skipSelf || _skipTeammates;

        internal void Tick() {
            SyncSubscription();
        }

        private void SyncSubscription() {
            if (_disposed || !ShouldIntercept) {
                DisposeSubscription();
                return;
            }
            if (_subscription != null) return;
            try {
                // RpcCallbackHub shares one wrapper with other observers/interceptors,
                // reattaches after NetManager rebuilds RPC, and isolates failures.
                _subscription = RpcCallbackHub.Intercept<UseEffectCardS2CRPC, UseEffectCardS2C>(
                    Handle, priority: 0, label: "DirectTargetCast");
            } catch (Exception ex) {
                WarnOnce("卡牌快速结算功能暂不可用，已保留原版流程：" + ex.Message);
            }
        }

        private void DisposeSubscription() {
            var subscription = _subscription;
            _subscription = null;
            if (subscription == null) return;
            try { subscription.Dispose(); }
            catch (Exception) { }
        }

        private void WarnOnce(string message) {
            if (_warned) return;
            _warned = true;
            SdkLog.Warn("DirectTargetCast", message);
        }

        private async UniTask Handle(RpcCallbackContext<UseEffectCardS2C> context, Func<UniTask> next) {
            if (context == null || context.Model == null) {
                await next();
                return;
            }
            var model = context.Model;

            ActiveSkip? active = TryAcquireSkip(model, context.ErrorId);
            if (active == null) {
                await next();
                return;
            }

            try {
                await next();
            } finally {
                ReleaseSkip(model.CardId, active);
            }
        }

        private ActiveSkip? TryAcquireSkip(UseEffectCardS2C model, int errId) {
            try {
                if (!ShouldSkipResult(model, errId)) return null;
                if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return null;
                var cardLogic = SimpleSingletonProvider<GameLogicManager>.inst.card;
                if (cardLogic == null || !cardLogic.cardActions.TryGetValue(model.CardId, out var card) ||
                    card == null || card.Config == null)
                    return null;

                // Overlapping results for the same card (for example two players
                // using the same card quickly) share one wrapper. Restore the
                // real original only after the last in-flight callback finishes.
                if (card is SkippedCardCallback existingWrapper) {
                    if (_activeSkips.TryGetValue(model.CardId, out var existing) &&
                        ReferenceEquals(existing.Wrapper, existingWrapper)) {
                        existing.Count++;
                        return existing;
                    }
                    var adopted = new ActiveSkip { Wrapper = existingWrapper, Count = 1 };
                    _activeSkips[model.CardId] = adopted;
                    return adopted;
                }

                if (!SupportsResultSkip(card)) return null;
                var wrapper = new SkippedCardCallback(card);
                cardLogic.cardActions[model.CardId] = wrapper;
                var active = new ActiveSkip { Wrapper = wrapper, Count = 1 };
                _activeSkips[model.CardId] = active;
                return active;
            } catch (Exception ex) {
                if (!_warned) {
                    _warned = true;
                    SdkLog.Warn("DirectTargetCast", "无法临时跳过卡牌展示，已保留原版流程：" + ex.Message);
                }
                return null;
            }
        }

        private void ReleaseSkip(int cardId, ActiveSkip active) {
            try {
                if (!_activeSkips.TryGetValue(cardId, out var existing) || !ReferenceEquals(existing, active))
                    return;
                active.Count--;
                if (active.Count > 0) return;
                _activeSkips.Remove(cardId);
                RestoreWrapper(cardId, active.Wrapper);
            } catch (Exception) { }
        }

        private static void RestoreWrapper(int cardId, SkippedCardCallback wrapper) {
            try {
                if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return;
                var cardLogic = SimpleSingletonProvider<GameLogicManager>.inst.card;
                if (cardLogic == null) return;
                if (cardLogic.cardActions.TryGetValue(cardId, out var current) &&
                    ReferenceEquals(current, wrapper))
                    cardLogic.cardActions[cardId] = wrapper.OriginalCard;
            } catch (Exception) { }
        }

        private void RestoreAllWrappers() {
            foreach (var active in _activeSkips.Values)
                RestoreWrapper(active.Wrapper.CardId, active.Wrapper);
            _activeSkips.Clear();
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

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            _skipSelf = false;
            _skipTeammates = false;
            DisposeSubscription();
            RestoreAllWrappers();
        }

        private sealed class SkippedCardCallback : Card {
            private static readonly FieldInfo? UsingCardConfig = typeof(CardWindow).GetField("_UsingCardConfig", BindingFlags.Instance | BindingFlags.NonPublic);
            private readonly bool _restoreWalkDirections;
            internal readonly Card OriginalCard;
            internal int CardId => cardId;

            internal SkippedCardCallback(Card source) {
                OriginalCard = source;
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
