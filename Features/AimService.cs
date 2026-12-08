using System;
using CesiumLoader.SDK.Inputs;
using CesiumLoader.SDK.Logging;
using FairyGUI;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed partial class AimService : IDisposable {
        private readonly NativeContext _native = new NativeContext();
        private readonly Targeting _targeting = new Targeting();
        private readonly TargetPreview _preview = new TargetPreview();
        private readonly CardAimVisual _cardVisual = new CardAimVisual();
        private readonly WorldTargetSelectionPanel _worldPanel = new WorldTargetSelectionPanel();
        private readonly TargetRules _rules;
        private bool _cardsEnabled, _skillsEnabled, _disposed;
        private bool _monsterDirectDragEnabled = true, _monsterPreselectEnabled = true;
        private bool _teammateDirectDragEnabled;
        private bool _mapPlayerTargets = true;
        private long _attempted, _roomId, _roomTime;
        private UIHandCardPanel? _attachedView;
        private bool _cardFault, _skillFault;
        private bool _worldClickBound, _worldDiagnostics;

        internal AimService(TargetRules rules) { _rules = rules; }

        internal void Configure(bool cards, bool skills, bool monsterDirectDragEnabled,
            bool teammateDirectDragEnabled, bool monsterPreselectEnabled, bool worldDiagnostics,
            bool mapPlayerTargets) {
            if (_cardsEnabled != cards || _skillsEnabled != skills || _mapPlayerTargets != mapPlayerTargets) ClearWorldTargetSelection();
            _mapPlayerTargets = mapPlayerTargets;
            if (!cards) ClearCards(preserveWorld: true);
            if (!skills) ClearSkillAim();
            if (!skills) RemoveSkillHooks();
            if (_monsterDirectDragEnabled != monsterDirectDragEnabled ||
                _teammateDirectDragEnabled != teammateDirectDragEnabled ||
                _monsterPreselectEnabled != monsterPreselectEnabled)
                CancelCardAim(resumeNativeDrag: true);
            _cardsEnabled = cards;
            _skillsEnabled = skills;
            _monsterDirectDragEnabled = monsterDirectDragEnabled;
            _teammateDirectDragEnabled = teammateDirectDragEnabled;
            _monsterPreselectEnabled = monsterPreselectEnabled;
            _worldDiagnostics = worldDiagnostics;
            if (!cards && !skills) { ClearWorldTargetSelection(); UnbindWorldInput(); }
        }

        internal void Tick() {
            if (_disposed) return;
            ReleaseCardDragLock();
            if (_cardFault && _boundCards.Count > 0) ClearCards(preserveWorld: true);
            if (_skillFault && _skillButton != null) RemoveSkillHooks();
            if (!_native.Refresh()) {
                if (KeepWaitingWithoutHand()) {
                    _worldHoverPreview.Hide(); _worldLine.Hide();
                    if (InputService.IsKeyDown(KeyCode.Escape) || InputService.IsMouseButtonPressed(1)) DismissWorldTargetSelection();
                    return;
                }
                Detach(preserveSkillVisual: true);
                if (_skillsEnabled && !_skillFault) {
                    try { RefreshSkillButtonVisual(); } catch (Exception ex) { FailSkill(ex); }
                } else RestoreSkillButtonVisual();
                return;
            }
            if (_roomId != _native.Room!.Id || _roomTime != _native.Room.CreateTime) {
                Detach(); _roomId = _native.Room.Id; _roomTime = _native.Room.CreateTime; _attempted = 0;
            }
            if (!ReferenceEquals(_attachedView, _native.View)) {
                Detach(preserveWorld: KeepWaitingWithoutHand()); _attachedView = _native.View;
            }
            if (_cardsEnabled && !_cardFault) {
                try { TickCards(); } catch (Exception ex) { FailCard(ex); }
            } else if (_boundCards.Count != 0) ClearCards(preserveWorld: true);
            if ((_cardsEnabled && !_cardFault) || (_skillsEnabled && !_skillFault)) {
                try { TickWorldTargetSelection(); } catch (Exception ex) { FailWorldTargetSelection(ex); }
            } else { ClearWorldTargetSelection(); UnbindWorldInput(); }
            if (_skillsEnabled && !_skillFault) {
                try { TickSkills(); RefreshSkillButtonVisual(); } catch (Exception ex) { FailSkill(ex); }
            } else RestoreSkillButtonVisual();
        }

        private void FailCard(Exception ex) {
            _cardFault = true;
            SdkLog.Warn("DirectTargetCast", Lang.Get("log_card_cast_paused") + ex.Message);
            CancelCardAim(resumeNativeDrag: true);
            ClearHandCardAim();
        }

        private void FailSkill(Exception ex) {
            _skillFault = true;
            SdkLog.Warn("DirectTargetCast", Lang.Get("log_skill_cast_paused") + ex.Message);
            RemoveSkillHooks();
        }

        private void FailWorldTargetSelection(Exception ex) {
            ClearWorldTargetSelection();
            SdkLog.Warn("DirectTargetCast", Lang.Get("log_world_selection_unavailable") + ex.Message);
        }

        private void Detach(bool preserveSkillVisual = false, bool preserveWorld = false) {
            ClearCards(preserveWorld);
            if (!preserveWorld) ClearWorldTargetSelection();
            UnbindWorldInput();
            _worldLine.Dispose(); _worldHoverPreview.Dispose();
            _cardLine.Dispose(); _cardVisual.Dispose(); RemoveSkillHooks(restoreVisual: !preserveSkillVisual);
            ClearSkillAim(); _targeting.DisposeLandVisual(); _preview.Dispose(); _attachedView = null;
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            Detach();
            _worldPanel.Dispose();
        }
    }
}
