using System;
using CesiumLoader.SDK.Inputs;
using CesiumLoader.SDK.Logging;
using FairyGUI;
using UI;
using UnityEngine;
using DirectTargetCast.Input;

namespace DirectTargetCast.Features {
    internal sealed partial class AimService : IDisposable {
        private readonly NativeContext _native = new NativeContext();
        private readonly Targeting _targeting = new Targeting();
        private readonly TargetPreview _preview = new TargetPreview();
        private readonly CardAimVisual _cardVisual = new CardAimVisual();
        private readonly CardSelectionPanel _cardPanel = new CardSelectionPanel();
        private readonly TargetRules _rules;
        private bool _cardsEnabled, _skillsEnabled, _panelEnabled, _disposed;
        private bool _monsterDirectDragEnabled = true, _monsterPreselectEnabled = true;
        private HotkeyChord _shortcut, _panelToggleShortcut;
        private string _shortcutText = "";
        private int _lastPanelToggleFrame = -1;
        private long _attempted, _roomId, _roomTime;
        private UIHandCardPanel? _attachedView;
        private bool _cardFault, _skillFault, _panelTouchBound;
        internal AimService(TargetRules rules) { _rules = rules; }
        internal void Configure(bool cards, bool skills, string shortcut, bool panelEnabled, string panelToggleShortcut,
            bool monsterDirectDragEnabled, bool monsterPreselectEnabled) {
            if (!cards) ClearCards(preservePanelExpanded: true);
            else if (!panelEnabled) ClearQuickCardPanel(preserveExpanded: true);
            if (_monsterDirectDragEnabled != monsterDirectDragEnabled || _monsterPreselectEnabled != monsterPreselectEnabled)
                CancelCardAim(resumeNativeDrag: true);
            if (!skills || shortcut != _shortcutText) ClearSkillAim();
            if (!skills) RemoveSkillHooks();
            _cardsEnabled = cards; _skillsEnabled = skills; _panelEnabled = panelEnabled;
            _monsterDirectDragEnabled = monsterDirectDragEnabled;
            _monsterPreselectEnabled = monsterPreselectEnabled;
            _shortcutText = shortcut; _shortcut = HotkeyChord.Parse(shortcut);
            _panelToggleShortcut = HotkeyChord.Parse(panelToggleShortcut);
        }
        internal void Tick() {
            if (_disposed) return;
            ReleaseCardDragLock();
            if (_cardFault && _boundCards.Count > 0) ClearCards();
            if (_skillFault && _skillButton != null) RemoveSkillHooks();
            if (!_native.Refresh()) {
                Detach(preserveSkillVisual: true);
                if (_skillsEnabled && !_skillFault) {
                    try { RefreshSkillButtonVisual(); } catch (Exception ex) { FailSkill(ex); }
                } else RestoreSkillButtonVisual();
                return;
            }
            if (_roomId != _native.Room!.Id || _roomTime != _native.Room.CreateTime) {
                Detach(); _roomId = _native.Room.Id; _roomTime = _native.Room.CreateTime; _attempted = 0;
            }
            if (!ReferenceEquals(_attachedView, _native.View)) { Detach(); _attachedView = _native.View; }
            if (_cardsEnabled && !_cardFault) {
                try { TickCards(); } catch (Exception ex) { FailCard(ex); }
            } else ClearQuickCardPanel();
            if (_skillsEnabled && !_skillFault) {
                try { TickSkills(); RefreshSkillButtonVisual(); } catch (Exception ex) { FailSkill(ex); }
            } else RestoreSkillButtonVisual();
        }
        private void FailCard(Exception ex) {
            _cardFault = true;
            SdkLog.Warn("DirectTargetCast", Lang.Get("log_card_cast_paused") + ex.Message);
            // A retained drag-end callback must stay locked until dispatch has finished.
            CancelCardAim(resumeNativeDrag: true);
            ClearHandCardAim();
        }
        private void FailSkill(Exception ex) {
            _skillFault = true;
            SdkLog.Warn("DirectTargetCast", Lang.Get("log_skill_cast_paused") + ex.Message);
            RemoveSkillHooks();
        }
        private void Detach(bool preserveSkillVisual = false) {
            // A hand-card panel can be temporarily hidden by CardWindow, SkillWindow or
            // another scene layer. Preserve its expanded preference while detaching UI.
            ClearCards(preservePanelExpanded: true);
            _cardLine.Dispose(); _cardVisual.Dispose(); RemoveSkillHooks(restoreVisual: !preserveSkillVisual);
            ClearSkillAim(); _targeting.DisposeLandVisual(); _preview.Dispose(); _attachedView = null;
        }
        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            Detach();
            _cardPanel.Dispose();
        }
    }
}
