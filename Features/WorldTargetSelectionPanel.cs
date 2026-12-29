using Core;
using Core.Mark;
using CesiumLoader.SDK.Inputs;
using System;
using System.Collections.Generic;
using System.Text;
using FairyGUI;
using FairyGUI.Utils;
using GameLogic;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    internal sealed class WorldTargetOption {
        internal readonly long Id;
        internal readonly string Name, Portrait;
        internal readonly bool IsMonster;
        internal readonly int HP, MaxHP;
        internal WorldTargetOption(long id, string name, string? portrait, bool isMonster, int hp, int maxHP) {
            Id = id; Name = name; Portrait = portrait ?? string.Empty; IsMonster = isMonster; HP = hp; MaxHP = maxHP;
        }
    }

    /// <summary>World-click card picker using the stock rounded mark-preview component.</summary>
    internal sealed class WorldTargetSelectionPanel : IDisposable {
        private const int Columns = 3;
        private const float DefaultTileWidth = 174f;
        private const float DefaultTileHeight = 230f;
        private const float Padding = 16f;
        private const float TitleHeight = 64f;
        private const float DragHeaderHeight = 64f;
        private const float ChoiceHeaderHeight = 48f;
        private const float ChoiceRowHeight = 68f;
        private const float ChoicePagerHeight = 30f;
        private const int ChoicesPerPage = 3;
        private const float PortraitSize = 54f;
        private const float Gap = 8f;
        private const float Edge = 12f;
        private const float Margin = 8f;
        private const float CountHeight = 30f;
        private const float DirectHeight = 42f;
        private const float CardPagerHeight = 34f;

        private static readonly Color Border = new Color(.91f, .75f, .48f, 1f);
        private static readonly Color TileFill = new Color(.08f, .10f, .15f, .90f);
        private static readonly Color PlayerNameColor = new Color(.45f, .82f, 1f, 1f);
        private static readonly Color MonsterNameColor = new Color(1f, .55f, .43f, 1f);
        private static readonly Color TileHover = new Color(.18f, .27f, .35f, .98f);

        private UIExpression_Com_Preview? _root;
        private GObject? _background;
        private UICom_BuffInfo? _buffBackground;
        private GGraph? _glowOuter, _glowInner;
        private GComponent? _dragHandle;
        private readonly List<CardTile> _tiles = new List<CardTile>();
        private readonly List<ResizeHandle> _handles = new List<ResizeHandle>();
        private bool _positioned, _hasAnchor, _userSized, _resizing, _dragging;
        private Vector2 _anchor, _offset, _resizePointer, _resizeLastPointer;
        private Rect _resizeRect;
        private int _resizeX, _resizeY;
        private float _requestedWidth, _requestedHeight, _ownerWidth, _ownerHeight;

        private sealed class CardTile {
            internal GComponent Root = null!;
            internal GGraph Background = null!, Frame = null!, Hit = null!;
            internal UICom_Card Visual = null!;
            internal GGraph? CountBackground;
            internal GTextField? CountLabel;
            internal UIHandCard_Button_Card Item = null!;
            internal string Key = string.Empty;
            internal int Guid, Count;
            internal bool Hover;
        }
        private sealed class CardSlot {
            internal string Key = string.Empty;
            internal string Identity = string.Empty;
            internal UIHandCard_Button_Card? Item;
            internal int Guid;
            internal int Count;
            internal readonly List<int> Guids = new List<int>();
            internal bool Present, IsDirect;
            internal CardTile? Tile;
        }
        private sealed class ResizeHandle {
            internal GComponent Graph = null!;
            internal GGraph Visual = null!;
            internal int X, Y;
            internal bool Hover;
        }
        private GTextField? _title;
        private GButton? _skillButton;
        private UIHandCard_Com_Skill? _skillComponent;
        private GComponent? _closeButton;
        private readonly Dictionary<int, GObject> _aimOrigins = new Dictionary<int, GObject>();
        private Action? _onClose;
        private bool _waiting;
        private sealed class CardGroup {
            internal UIHandCard_Button_Card Item = null!;
            internal int Count;
            internal string Key = string.Empty;
            internal string Identity = string.Empty;
            internal readonly List<int> Guids = new List<int>();
        }
        private readonly List<GObject> _dynamic = new List<GObject>();
        private readonly List<CardSlot> _cardSlots = new List<CardSlot>();
        private bool _cardSlotsValid;
        private long _cardSlotKey;
        private int _renderedCardPage = -1;
        private GRoot? _owner;
        private string _titleText = string.Empty;
        private float _panelWidth, _panelHeight;
        private Action<UIHandCard_Button_Card>? _onCardSelected;
        private Action? _onSkillSelected;
        private Action<long>? _onTargetSelected;
        private readonly List<WorldTargetOption> _targetOptions = new List<WorldTargetOption>();
        private readonly List<TargetChoiceRow> _choiceRows = new List<TargetChoiceRow>();
        private readonly List<KeyValuePair<TextureLoader, string>> _pendingPortraitLoads = new List<KeyValuePair<TextureLoader, string>>();
        private string _choiceSignature = string.Empty;
        private int _choicePage;
        private long _selectedTarget;
        private GComponent? _previousPage, _nextPage;
        private GTextField? _pageLabel, _emptyLabel;
        private bool _emptyActions;
        private GTextField? _useCount, _directLabel, _cardPageLabel;
        private GComponent? _directToggle, _cardPrev, _cardNext;
        private int _directCount, _cardPage, _cardPageCount = 1;
        private bool _directExpanded;
        private bool _hasDirect => _directCount > 0;

        private sealed class TargetChoiceRow {
            internal long Id;
            internal GComponent Root = null!;
            internal GGraph Background = null!;
            internal GTextField Name = null!, Health = null!;
            internal GObject? Portrait;
        }

        internal bool Visible => _root != null && !_root.isDisposed && _root.onStage && _root.visible;
        internal bool InputCaptured => _resizing || _dragging;

        internal bool ContainsPointer {
            get {
                if (!Visible) return false;
                if (InputCaptured) return true;
                Vector2 point = Stage.inst.touchPosition;
                if (Targeting.Contains(_root, point)) return true;
                GObject? target = GRoot.inst.touchTarget;
                for (GObject? node = target; node != null; node = node.parent)
                    if (ReferenceEquals(node, _root)) return true;
                return false;
            }
        }

        internal bool Show(NativeContext native, string? targetName,
            IReadOnlyList<UIHandCard_Button_Card> cards, IReadOnlyList<UIHandCard_Button_Card> directCards, bool showSkill,
            Action<UIHandCard_Button_Card> onCardSelected, Action onSkillSelected, Action onClose, Vector2 screenPoint,
            IReadOnlyList<WorldTargetOption> options, long selectedTarget, Action<long> onTargetSelected,
            long cardOrderKey) {
            if (native == null || native.Logic == null || cards == null || (cards.Count == 0 && directCards.Count == 0 && !showSkill && options.Count == 0)) {
                Hide(); return false;
            }
            if (!EnsureRoot()) return false;
            try {
                _onTargetSelected = onTargetSelected;
                if (_selectedTarget != selectedTarget) { _directExpanded = false; _cardPage = 0; }
                bool choicesChanged = SetTargetChoices(options, selectedTarget);
                int previousDirectCount = _directCount, previousPages = _cardPageCount;
                _directCount = directCards.Count;
                if (!_hasDirect) _directExpanded = false;
                var visibleCards = new List<UIHandCard_Button_Card>(cards);
                if (_directExpanded) foreach (var card in directCards) if (!visibleCards.Contains(card)) visibleCards.Add(card);
                bool empty = visibleCards.Count == 0 && !showSkill && !_hasDirect;
                bool emptyChanged = empty != _emptyActions;
                _emptyActions = empty;
                if (_emptyLabel != null) { _emptyLabel.text = Lang.Get("target_action_no_available"); _emptyLabel.visible = empty; }
                string title = options.Count > 0 ? Lang.Get("target_action_choose_target") : FormatTargetTitle(targetName);
                var allGroups = GroupCards(native, visibleCards);
                UpdateCardUseCount(native);
                _onCardSelected = onCardSelected;
                _onSkillSelected = onSkillSelected;
                _onClose = onClose;
                _waiting = false;
                bool cardsChanged = SyncCardSlots(native, allGroups, directCards, cardOrderKey);
                bool skillChanged = false;
                if (showSkill) {
                    if (_skillComponent != null && _skillComponent.isDisposed) RemoveSkillButton();
                    if (_skillComponent == null) { BuildSkillButton(native); skillChanged = true; }
                    SyncSkillButton(native, true);
                } else if (_skillComponent != null) {
                    RemoveSkillButton(); skillChanged = true;
                }
                UpdateExtraControls();
                if (_titleText != title) {
                    _titleText = title;
                    _title!.text = "[color=#FFFFFF]" + title + "[/color]";
                }
                if (cardsChanged || skillChanged || choicesChanged || emptyChanged || previousDirectCount != _directCount ||
                    previousPages != _cardPageCount || !_positioned || _ownerWidth != _owner!.width || _ownerHeight != _owner.height) Layout();
                if (!_positioned) PlaceInitially(screenPoint);
                _root!.alpha = 1f;
                _root.visible = true;
                _root.sortingOrder = 32760;
                StartChoicePortraitLoads();
                return true;
            } catch {
                Hide();
                throw;
            }
        }

        // Layout in logical UI units: only card artwork is scaled, not the window or its labels.
        private void Layout() {
            if (_root == null || _owner == null) return;
            _ownerWidth = _owner.width; _ownerHeight = _owner.height;
            int rows = Mathf.CeilToInt(_tiles.Count / (float)Columns);
            float defaultWidth = Padding * 2f + Columns * DefaultTileWidth + (Columns - 1) * Gap;
            float chrome = ChromeHeight;
            float defaultHeight = chrome + rows * DefaultTileHeight + Mathf.Max(0, rows - 1) * Gap;
            float maxWidth = Mathf.Max(1f, _owner.width - Margin * 2f);
            float maxHeight = Mathf.Max(1f, _owner.height - Margin * 2f);
            _panelWidth = Mathf.Clamp(_userSized ? _requestedWidth : defaultWidth, Mathf.Min(440f, maxWidth), maxWidth);
            _panelHeight = Mathf.Clamp(_userSized ? _requestedHeight : defaultHeight, Mathf.Min(MinimumHeight(rows), maxHeight), maxHeight);
            _root.SetScale(1f, 1f);
            _root.SetSize(_panelWidth, _panelHeight);
            _background!.SetXY(0f, 0f);
            _background.SetSize(_panelWidth, _panelHeight);
            if (_buffBackground != null) {
                _buffBackground.di.SetXY(0f, 0f);
                _buffBackground.di.SetSize(_panelWidth, _panelHeight);
            }
            _title!.SetXY(Padding, _targetOptions.Count > 0 ? 0f : 8f);
            float closeWidth = _closeButton != null && !_closeButton.isDisposed ? _closeButton.width + 12f : 0f;
            _title.SetSize(Mathf.Max(1f, _panelWidth - Padding * 2f - closeWidth), _targetOptions.Count > 0 ? ChoiceHeaderHeight : TitleHeight);
            LayoutTargetChoices();
            LayoutExtraControls();
            if (_closeButton != null && !_closeButton.isDisposed)
                _closeButton.SetXY(_panelWidth - Padding - _closeButton.width, Mathf.Max(0f, ((_targetOptions.Count > 0 ? ChoiceHeaderHeight : TitleHeight) - _closeButton.height) * .5f));
            float tileWidth = Mathf.Max(1f, (_panelWidth - Padding * 2f - (Columns - 1) * Gap) / Columns);
            float tileHeight = rows == 0 ? 0f : Mathf.Max(1f, (_panelHeight - chrome - (rows - 1) * Gap) / rows);
            for (int i = 0; i < _tiles.Count; i++) {
                int col = i % Columns, row = i / Columns;
                int rowCount = Mathf.Min(Columns, _tiles.Count - row * Columns);
                float left = (_panelWidth - rowCount * tileWidth - (rowCount - 1) * Gap) * .5f;
                ResizeTile(_tiles[i], left + col * (tileWidth + Gap), Padding + ActionHeaderHeight + row * (tileHeight + Gap), tileWidth, tileHeight);
            }
            if (_emptyLabel != null) {
                _emptyLabel.SetXY(Padding, Padding + ActionHeaderHeight);
                _emptyLabel.SetSize(Mathf.Max(1f, _panelWidth - Padding * 2f), 36f);
                _emptyLabel.visible = _emptyActions;
            }
            if (_skillComponent != null) {
                float maxSkillWidth = Mathf.Max(1f, _panelWidth - Padding * 2f);
                if (_skillComponent.width > maxSkillWidth)
                    _skillComponent.SetSize(maxSkillWidth, _skillComponent.height);
                _skillComponent.SetXY((_panelWidth - _skillComponent.width) * .5f,
                    _panelHeight - Padding - _skillComponent.height);
            }
            if (_dragHandle != null) {
                _dragHandle.SetXY(Padding, 0f);
                _dragHandle.SetSize(Mathf.Max(1f, _panelWidth - Padding * 2f - (_closeButton?.width ?? 30f) - 8f), _targetOptions.Count > 0 ? ChoiceHeaderHeight : DragHeaderHeight);
                _dragHandle.opaque = true;
                _dragHandle.touchable = true;
            }
            // Decorative outline must not stop selection if a native mesh API is unavailable.
            try {
                bool monsterSelected = _targetOptions.Exists(o => o.Id == _selectedTarget && o.IsMonster);
                DrawGlow(_glowOuter, 5f, new Color(1f, .78f, .32f, monsterSelected ? .42f : .16f), monsterSelected ? 6f : 4f);
                DrawGlow(_glowInner, 1f, new Color(1f, .83f, .42f, .85f), monsterSelected ? 3f : 2f);
            } catch (Exception) {
                if (_glowOuter != null) _glowOuter.visible = false;
                if (_glowInner != null) _glowInner.visible = false;
            }
            if (_dragHandle != null) _root.SetChildIndex(_dragHandle, _root.numChildren - 1);
            LayoutHandles();
            if (_closeButton != null && !_closeButton.isDisposed) _root.SetChildIndex(_closeButton, _root.numChildren - 1);
            if (_positioned) ClampPosition(_root.x, _root.y);
        }

        private float HeaderHeight => _targetOptions.Count == 0 ? TitleHeight : ChoiceHeaderHeight +
            Mathf.Min(ChoicesPerPage, _targetOptions.Count) * ChoiceRowHeight + (_targetOptions.Count > ChoicesPerPage ? ChoicePagerHeight : 0f);
        private float ActionHeaderHeight => HeaderHeight + CountHeight + (_hasDirect ? DirectHeight : 0f) + (_cardPageCount > 1 ? CardPagerHeight : 0f);
        private float ChromeHeight => Padding * 2f + ActionHeaderHeight + (_emptyActions ? 36f : 0f) +
            (_skillComponent != null ? _skillComponent.height + Gap : 0f);
        private float MinimumHeight(int rows) => ChromeHeight + rows * 100f + Mathf.Max(0, rows - 1) * Gap;

        // Keep target choices separate from card tiles so changing a page or target
        // never reloads portraits every periodic hand refresh.
        private bool SetTargetChoices(IReadOnlyList<WorldTargetOption> options, long selected) {
            var key = new StringBuilder();
            foreach (var option in options) {
                key.Append(option.Id).Append(':').Append(option.Name.Length).Append(':').Append(option.Name)
                    .Append(':').Append(option.Portrait.Length).Append(':').Append(option.Portrait)
                    .Append(':').Append(option.IsMonster).Append(';');
            }
            string signature = key.ToString();
            bool listChanged = signature != _choiceSignature;
            bool selectionChanged = _selectedTarget != selected;
            _selectedTarget = selected;
            if (listChanged) {
                _choiceSignature = signature;
                _targetOptions.Clear();
                foreach (var option in options) _targetOptions.Add(option);
            }
            if (!listChanged) {
                for (int i = 0; i < options.Count; i++) _targetOptions[i] = options[i];
                foreach (var row in _choiceRows) foreach (var option in options) if (row.Id == option.Id) {
                    row.Health.text = option.Id == 0 ? string.Empty : option.HP + "/" + option.MaxHP; break;
                }
            }
            if (listChanged || selectionChanged) {
                int previousPage = _choicePage;
                // Keep the selected target visible; changing selection on the same
                // page only repaints its rows, without disposing the clicked widget.
                for (int i = 0; i < _targetOptions.Count; i++) {
                    if (_targetOptions[i].Id != selected) continue;
                    _choicePage = i / ChoicesPerPage; break;
                }
                _choicePage = Mathf.Clamp(_choicePage, 0, Mathf.Max(0, PageCount - 1));
                if (listChanged || previousPage != _choicePage) RebuildTargetChoices();
                return true;
            }
            return false;
        }

        private int PageCount => (_targetOptions.Count + ChoicesPerPage - 1) / ChoicesPerPage;

        private static GTextField ChoiceText(string text, Color color, int size, AlignType align = AlignType.Left) {
            var field = new GTextField {
                text = text, color = color, align = align, verticalAlign = VertAlignType.Middle,
                autoSize = AutoSizeType.None, singleLine = true, UBBEnabled = false, touchable = false
            };
            var format = field.textFormat;
            format.size = size; field.textFormat = format;
            return field;
        }

        private GComponent BuildChoicePagerButton(string text, Action onClick) {
            var button = new GComponent { touchable = true, opaque = true };
            var background = new GGraph { touchable = false };
            background.DrawRect(40f, 26f, 1, Border, TileFill); button.AddChild(background);
            var label = ChoiceText(text, Color.white, 18, AlignType.Center);
            label.SetSize(40f, 26f); button.AddChild(label); button.SetSize(40f, 26f);
            button.onClick.Add((EventCallback0)(() => { if (Visible && !_waiting && !InputCaptured) { onClick(); MarkInputConsume.Consume(); } }));
            _root!.AddChild(button);
            return button;
        }

        private void MoveChoicePage(int delta) {
            int page = Mathf.Clamp(_choicePage + delta, 0, Mathf.Max(0, PageCount - 1));
            if (page == _choicePage) return;
            _choicePage = page;
            RebuildTargetChoices(); Layout();
        }

        private void RebuildTargetChoices() {
            DisposeChoiceWidgets();
            if (_root == null || _targetOptions.Count == 0) return;
            int start = _choicePage * ChoicesPerPage;
            int end = Mathf.Min(_targetOptions.Count, start + ChoicesPerPage);
            for (int i = start; i < end; i++) {
                var option = _targetOptions[i];
                long id = option.Id;
                var root = new GComponent { name = "DirectTargetCast.TargetChoice." + id, touchable = true, opaque = true };
                var background = new GGraph { touchable = false };
                root.AddChild(background);
                // Use the same external-texture loader as the game's action HUD. The
                // config's ProfilePhoto points to the currently selected character skin.
                GObject? portrait = null;
                TextureLoader? portraitLoader = null;
                if (!string.IsNullOrWhiteSpace(option.Portrait)) {
                    try {
                        portraitLoader = new TextureLoader { touchable = false, fill = FillType.Scale,
                            align = AlignType.Center, verticalAlign = VertAlignType.Middle, autoSize = false, showErrorSign = false };
                        portraitLoader.SetSize(PortraitSize, PortraitSize);
                        root.AddChild(portraitLoader);
                        portrait = portraitLoader;
                    } catch (Exception) {
                        // Missing portrait must not disable the target picker.
                        try { if (portraitLoader != null && !portraitLoader.isDisposed) { portraitLoader.RemoveFromParent(); portraitLoader.Dispose(); } } catch (Exception) { }
                        portraitLoader = null;
                        portrait = null;
                    }
                }
                string name = StripNameUbb(option.Name);
                if (string.IsNullOrWhiteSpace(name)) name = "?";
                var label = ChoiceText(name, option.Id == 0 ? new Color(1f, .83f, .42f, 1f) : option.IsMonster ? MonsterNameColor : PlayerNameColor, 23);
                root.AddChild(label);
                var health = ChoiceText(option.Id == 0 ? string.Empty : option.HP + "/" + option.MaxHP, Color.white, 19, AlignType.Right);
                root.AddChild(health);
                root.tooltips = name;
                root.onClick.Add((EventCallback0)(() => {
                    if (Visible && !_waiting && !InputCaptured) {
                        _onTargetSelected?.Invoke(id);
                        MarkInputConsume.Consume();
                    }
                }));
                _root.AddChild(root);
                // TextureLoader's game-specific callback checks image.cachedTransform.
                // Start the asynchronous Addressables load only after the row is on stage;
                // cached ProfilePhoto textures may otherwise complete before FairyGUI has
                // created the loader's display object and remain invisible.
                if (portraitLoader != null)
                    _pendingPortraitLoads.Add(new KeyValuePair<TextureLoader, string>(portraitLoader, option.Portrait));
                _choiceRows.Add(new TargetChoiceRow { Id = id, Root = root, Background = background, Name = label, Health = health, Portrait = portrait });
            }
            if (_root.visible) StartChoicePortraitLoads();
            if (PageCount > 1) {
                _previousPage = BuildChoicePagerButton("‹", () => MoveChoicePage(-1));
                _nextPage = BuildChoicePagerButton("›", () => MoveChoicePage(1));
                _pageLabel = ChoiceText(($"{_choicePage + 1}/{PageCount}"), Color.white, 16, AlignType.Center);
                _root.AddChild(_pageLabel);
                _previousPage.grayed = _choicePage == 0;
                _nextPage.grayed = _choicePage == PageCount - 1;
            }
        }

        private void LayoutTargetChoices() {
            if (_targetOptions.Count == 0) return;
            float width = Mathf.Max(1f, _panelWidth - Padding * 2f);
            for (int i = 0; i < _choiceRows.Count; i++) {
                var row = _choiceRows[i];
                bool selected = row.Id == _selectedTarget;
                row.Root.SetXY(Padding, ChoiceHeaderHeight + i * ChoiceRowHeight);
                row.Root.SetSize(width, ChoiceRowHeight - 3f);
                row.Background.DrawRect(width, ChoiceRowHeight - 3f, selected ? 2 : 1,
                    selected ? Border : new Color(.40f, .44f, .51f, .8f), selected ? TileHover : TileFill);
                row.Portrait?.SetXY(5f, (ChoiceRowHeight - 3f - PortraitSize) * .5f);
                float labelX = row.Portrait != null ? PortraitSize + 13f : 9f;
                row.Name.SetXY(labelX, 0f);
                row.Name.SetSize(Mathf.Max(1f, width - labelX - 105f), ChoiceRowHeight - 3f);
                row.Health.SetXY(Mathf.Max(labelX, width - 97f), 0f);
                row.Health.SetSize(88f, ChoiceRowHeight - 3f);
            }
            if (_pageLabel != null && _previousPage != null && _nextPage != null) {
                float y = ChoiceHeaderHeight + Mathf.Min(ChoicesPerPage, _targetOptions.Count) * ChoiceRowHeight;
                _previousPage.SetXY(_panelWidth * .5f - 88f, y);
                _pageLabel.SetXY(_panelWidth * .5f - 43f, y);
                _pageLabel.SetSize(86f, 26f);
                _nextPage.SetXY(_panelWidth * .5f + 48f, y);
            }
        }

        private void StartChoicePortraitLoads() {
            if (_root == null || _root.isDisposed || !_root.onStage || !_root.visible || _pendingPortraitLoads.Count == 0) return;
            for (int i = _pendingPortraitLoads.Count - 1; i >= 0; i--) {
                var pending = _pendingPortraitLoads[i];
                var loader = pending.Key;
                if (loader == null || loader.isDisposed || string.IsNullOrWhiteSpace(pending.Value)) {
                    _pendingPortraitLoads.RemoveAt(i);
                    continue;
                }
                // A row may be attached one frame later on some FairyGUI versions. Keep
                // the URL pending and retry on the next panel refresh instead of dropping it.
                if (!loader.onStage) continue;
                try { loader.url = pending.Value; }
                catch (Exception) {
                    try { loader.RemoveFromParent(); loader.Dispose(); } catch (Exception) { }
                    foreach (var row in _choiceRows) if (ReferenceEquals(row.Portrait, loader)) row.Portrait = null;
                }
                _pendingPortraitLoads.RemoveAt(i);
            }
        }

        private void DisposeChoiceWidgets() {
            _pendingPortraitLoads.Clear();
            foreach (var row in _choiceRows) DisposeChoiceWidget(row.Root);
            _choiceRows.Clear();
            DisposeChoiceWidget(_previousPage); DisposeChoiceWidget(_nextPage); DisposeChoiceWidget(_pageLabel);
            _previousPage = null; _nextPage = null; _pageLabel = null;
        }

        private static void DisposeChoiceWidget(GObject? widget) {
            if (widget == null || widget.isDisposed) return;
            try { widget.RemoveFromParent(); widget.Dispose(); } catch (Exception) { }
        }

        private void ClearTargetChoices() {
            DisposeChoiceWidgets();
            _targetOptions.Clear(); _choiceSignature = string.Empty; _choicePage = 0; _selectedTarget = 0;
            _onTargetSelected = null;
        }

        private void DrawGlow(GGraph? graph, float outside, Color color, float thickness) {
            if (graph == null) return;
            graph.SetXY(-outside, -outside);
            graph.SetSize(_panelWidth + outside * 2f, _panelHeight + outside * 2f);
            float radius = 12f + outside;
            graph.shape.DrawRoundRect(thickness, color, Color.clear, radius, radius, radius, radius);
        }

        private void ClampPosition(float x, float y) {
            if (_root == null || _owner == null) return;
            _root.SetXY(Mathf.Clamp(x, Margin, Mathf.Max(Margin, _owner.width - _panelWidth - Margin)),
                Mathf.Clamp(y, Margin, Mathf.Max(Margin, _owner.height - _panelHeight - Margin)));
        }

        private void PlaceInitially(Vector2 screenPoint) {
            if (_root == null || _owner == null) return;
            _anchor = _owner.GlobalToLocal(screenPoint);
            _hasAnchor = true;
            float x = _anchor.x + 36f;
            if (x + _panelWidth > _owner.width - Margin) x = _anchor.x - _panelWidth - 36f;
            ClampPosition(x, _anchor.y - _panelHeight * .35f);
            _offset = _root.xy - _anchor;
            _positioned = true;
        }

        // Null means the target is outside the camera viewport (or the old target has
        // disappeared). Keep the last actual window position until it is visible again.
        internal void FollowTarget(Vector2? screenPoint) {
            if (!Visible || _owner == null || _root == null) return;
            if (_ownerWidth != _owner.width || _ownerHeight != _owner.height) Layout();
            if (_resizing) {
                ResizeToPointer();
                MarkInputConsume.Consume();
                if (!InputService.IsMouseButtonHeld(0)) EndResize();
            }
            if (_dragging) {
                MarkInputConsume.Consume();
                if (_root == null || !_root.dragging) EndDrag();
            }
            if (!screenPoint.HasValue || InputCaptured) return;
            Vector2 anchor = _owner.GlobalToLocal(screenPoint.Value);
            if (!_hasAnchor) { _anchor = anchor; _offset = _root.xy - anchor; _hasAnchor = true; }
            _anchor = anchor;
            ClampPosition(anchor.x + _offset.x, anchor.y + _offset.y);
        }

        internal Vector2 ConnectionOrigin(Vector2 target) {
            if (_root == null) return target;
            Vector2 p = Targeting.ToLocal(_root, target);
            float x = Mathf.Clamp(p.x, 0f, _panelWidth), y = Mathf.Clamp(p.y, 0f, _panelHeight);
            // Closest edge, rather than a line crossing the card grid.
            if (p.x >= 0f && p.x <= _panelWidth && p.y >= 0f && p.y <= _panelHeight) {
                float d = Mathf.Min(Mathf.Min(x, _panelWidth - x), Mathf.Min(y, _panelHeight - y));
                if (d == x) x = 0f;
                else if (d == _panelWidth - x) x = _panelWidth;
                else if (d == y) y = 0f;
                else y = _panelHeight;
            }
            return Targeting.ScreenPoint(_root, x, y);
        }

        internal UIHandCard_Button_Card? HoveredCard() {
            if (!Visible || _waiting || InputCaptured) return null;
            Vector2 point = Stage.inst.touchPosition;
            foreach (var handle in _handles) if (Targeting.Contains(handle.Graph, point)) return null;
            foreach (var tile in _tiles)
                if (tile.Root.visible && tile.Hit.touchable && tile.Count > 0 &&
                    Targeting.Contains(tile.Hit, point) && !tile.Item.isDisposed && !tile.Item.IsRelease &&
                    tile.Item.CardData != null && tile.Item.CardData.Guid == tile.Guid) return tile.Item;
            return null;
        }

        private void BuildDragHandle() {
            if (_root == null || _dragHandle != null) return;
            var handle = new GComponent {
                name = "DirectTargetCast.WindowDragHandle",
                touchable = true,
                opaque = true,
                draggable = true
            };
            handle.SetXY(Padding, 0f);
            handle.SetSize(Mathf.Max(1f, _panelWidth - Padding * 2f - 38f), DragHeaderHeight);
            var hit = new GGraph { touchable = false };
            hit.DrawRect(handle.width, handle.height, 0, Color.clear, new Color(1f, 1f, 1f, .02f));
            handle.AddChild(hit);
            handle.onDragStart.Add((EventContext e) => {
                if (!Visible || _root == null || _owner == null || e.inputEvent == null || e.inputEvent.button != 0 || InputCaptured) {
                    e.PreventDefault(); return;
                }
                _dragging = true;
                _root.dragBounds = new Rect(Margin, Margin,
                    Mathf.Max(1f, _owner.width - _panelWidth - Margin * 2f),
                    Mathf.Max(1f, _owner.height - _panelHeight - Margin * 2f));
                e.PreventDefault();
                _root.StartDrag(e.inputEvent.touchId);
                MarkInputConsume.Consume();
                Stage.inst.CancelClick(e.inputEvent.touchId);
            });
            handle.onTouchBegin.Add((EventContext e) => {
                if (e.inputEvent == null || e.inputEvent.button != 0) return;
                MarkInputConsume.Consume();
                e.CaptureTouch();
            });
            handle.onTouchMove.Add((EventContext e) => { if (_dragging) MarkInputConsume.Consume(); });
            handle.onTouchEnd.Add((EventContext e) => {
                if (e.inputEvent != null) Stage.inst.CancelClick(e.inputEvent.touchId);
            });
            _root.onDragMove.Add((EventCallback0)(() => { if (_dragging) MarkInputConsume.Consume(); }));
            _root.onDragEnd.Add((EventCallback0)(() => { if (_dragging) EndDrag(); }));
            _dragHandle = handle;
            _root.AddChild(handle);
        }

        private void EndDrag() {
            if (!_dragging) return;
            _dragging = false;
            if (_hasAnchor && _root != null) _offset = _root.xy - _anchor;
        }

        private void BuildResizeHandles() {
            for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
                if (x == 0 && y == 0) continue;
                var component = new GComponent {
                    name = "DirectTargetCast.Resize." + x + "." + y,
                    touchable = true,
                    opaque = true
                };
                var visual = new GGraph { touchable = false };
                component.AddChild(visual);
                var handle = new ResizeHandle { X = x, Y = y, Graph = component, Visual = visual };
                handle.Graph.onTouchBegin.Add((EventContext e) => {
                    if (!Visible || e.inputEvent == null || e.inputEvent.button != 0 || _owner == null || _root == null || InputCaptured) return;
                    _resizing = true; _resizeX = handle.X; _resizeY = handle.Y;
                    _resizePointer = _owner.GlobalToLocal(Stage.inst.touchPosition);
                    _resizeLastPointer = _resizePointer;
                    _resizeRect = new Rect(_root.x, _root.y, _panelWidth, _panelHeight);
                    e.CaptureTouch(); e.StopPropagation(); e.PreventDefault();
                    MarkInputConsume.Consume();
                    Stage.inst.CancelClick(e.inputEvent.touchId);
                });
                handle.Graph.onTouchMove.Add((EventContext e) => { if (_resizing) { ResizeToPointer(); MarkInputConsume.Consume(); e.StopPropagation(); e.PreventDefault(); } });
                handle.Graph.onTouchEnd.Add((EventContext e) => {
                    if (_resizing) { ResizeToPointer(); EndResize(); MarkInputConsume.Consume(); e.StopPropagation(); e.PreventDefault(); }
                    if (e.inputEvent != null) Stage.inst.CancelClick(e.inputEvent.touchId);
                });
                handle.Graph.onRollOver.Add((EventCallback0)(() => { handle.Hover = true; DrawHandle(handle); }));
                handle.Graph.onRollOut.Add((EventCallback0)(() => { handle.Hover = false; DrawHandle(handle); }));
                _handles.Add(handle); _root!.AddChild(handle.Graph);
            }
        }

        private void LayoutHandles() {
            foreach (var h in _handles) {
                float w = h.X == 0 ? Mathf.Max(1f, _panelWidth - Edge * 2f) : Edge;
                float height = h.Y == 0 ? Mathf.Max(1f, _panelHeight - Edge * 2f) : Edge;
                h.Graph.SetXY(h.X < 0 ? 0f : h.X > 0 ? _panelWidth - Edge : Edge,
                    h.Y < 0 ? 0f : h.Y > 0 ? _panelHeight - Edge : Edge);
                h.Graph.SetSize(w, height);
                h.Visual.SetSize(w, height);
                DrawHandle(h);
                _root!.SetChildIndex(h.Graph, _root.numChildren - 1);
            }
        }
        private static void DrawHandle(ResizeHandle h) {
            Color tint = h.Hover ? new Color(1f, .86f, .48f, .40f) : new Color(1f, 1f, 1f, .025f);
            h.Visual.DrawRect(h.Graph.width, h.Graph.height, 0, Color.clear, tint);
            h.Graph.opaque = true;
            h.Graph.touchable = true;
        }
        private void ResizeToPointer() {
            if (!_resizing || _root == null || _owner == null) return;
            Vector2 pointer = _owner.GlobalToLocal(Stage.inst.touchPosition);
            if (pointer == _resizeLastPointer) return;
            _resizeLastPointer = pointer;
            Vector2 d = pointer - _resizePointer;
            float l = _resizeRect.xMin, r = _resizeRect.xMax, t = _resizeRect.yMin, b = _resizeRect.yMax;
            float minW = Mathf.Min(440f, _owner.width - Margin * 2f);
            float minH = Mathf.Min(MinimumHeight(Mathf.CeilToInt(_tiles.Count / (float)Columns)), _owner.height - Margin * 2f);
            if (_resizeX < 0) l = Mathf.Clamp(l + d.x, Margin, Mathf.Max(Margin, r - minW));
            if (_resizeX > 0) r = Mathf.Clamp(r + d.x, Mathf.Min(_owner.width - Margin, l + minW), _owner.width - Margin);
            if (_resizeY < 0) t = Mathf.Clamp(t + d.y, Margin, Mathf.Max(Margin, b - minH));
            if (_resizeY > 0) b = Mathf.Clamp(b + d.y, Mathf.Min(_owner.height - Margin, t + minH), _owner.height - Margin);
            _requestedWidth = r - l; _requestedHeight = b - t; _userSized = true;
            Layout(); ClampPosition(l, t);
        }
        private void EndResize() {
            if (!_resizing) return;
            _resizing = false;
            if (_hasAnchor && _root != null) _offset = _root.xy - _anchor;
        }

        private static List<CardGroup> GroupCards(NativeContext native, IReadOnlyList<UIHandCard_Button_Card> cards) {
            var groups = new List<CardGroup>();
            var byKey = new Dictionary<string, CardGroup>(StringComparer.Ordinal);
            long playerId = native.Self?.player?.Id ?? 0L;
            foreach (var item in cards) {
                if (item == null || item.isDisposed || item.IsRelease || item.CardData == null) continue;
                var data = item.CardData;
                var action = native.Logic!.card.cardActions.TryGetValue(item._config.Id, out var found) ? found : null;
                int cost = action != null ? action.GetCostValue(playerId, data) : item._config.Cost;
                string description = action != null ? action.CardDescription(playerId, data) : string.Empty;
                // Do not merge a temporary, purified or differently priced card with a normal one.
                string identity = data.CardId + ":" + data.IsTemp + ":" + data.PurifyNum + ":" + cost;
                string key = identity + ":" + description;
                if (!byKey.TryGetValue(key, out var group)) {
                    group = new CardGroup { Item = item, Count = 0, Key = key, Identity = identity };
                    byKey.Add(key, group); groups.Add(group);
                }
                group.Count++;
                group.Guids.Add(data.Guid);
            }
            return groups;
        }

        // Keep one fixed slot per card group for the lifetime of the current target.
        // A refresh may reorder the native hand or change a count; existing slots must
        // keep their position. Completed groups stay as disabled ×0 placeholders so
        // the remaining cards never slide under the pointer.
        private bool SyncCardSlots(NativeContext native, List<CardGroup> groups,
            IReadOnlyList<UIHandCard_Button_Card> directCards, long cardOrderKey) {
            bool changed = false;
            if (!_cardSlotsValid || _cardSlotKey != cardOrderKey) {
                ClearCardTiles();
                _cardSlots.Clear();
                _cardSlotsValid = true;
                _cardSlotKey = cardOrderKey;
                _cardPage = 0;
                _renderedCardPage = -1;
                changed = true;
            }
            var directKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in GroupCards(native, directCards)) directKeys.Add(group.Key);
            if (!_directExpanded && RemoveDirectSlots()) changed = true;
            var currentKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in groups) currentKeys.Add(group.Key);
            foreach (var slot in _cardSlots) slot.Present = false;

            foreach (var group in groups) {
                bool isDirect = directKeys.Contains(group.Key);
                CardSlot? slot = null;
                // Prefer member GUIDs: they survive description/cost changes and a
                // consumed representative (the remaining copy becomes the new one).
                foreach (var candidate in _cardSlots) {
                    if (candidate.Present || candidate.IsDirect != isDirect) continue;
                    foreach (int guid in group.Guids)
                        if (candidate.Guids.Contains(guid)) { slot = candidate; break; }
                    if (slot != null) break;
                }
                if (slot == null) {
                    foreach (var candidate in _cardSlots) {
                        if (candidate.Present || candidate.IsDirect != isDirect) continue;
                        if (candidate.Key == group.Key) { slot = candidate; break; }
                    }
                }
                if (slot == null) {
                    foreach (var candidate in _cardSlots) {
                        if (candidate.Present || candidate.IsDirect != isDirect) continue;
                        if (candidate.Identity == group.Identity && !currentKeys.Contains(candidate.Key)) { slot = candidate; break; }
                    }
                }
                if (slot == null) {
                    slot = new CardSlot { IsDirect = isDirect };
                    _cardSlots.Add(slot);
                    changed = true;
                }
                slot.Present = true;
                slot.IsDirect = isDirect;
                slot.Key = group.Key;
                slot.Identity = group.Identity;
                slot.Item = group.Item;
                slot.Guid = group.Item.CardData.Guid;
                slot.Count = group.Count;
                slot.Guids.Clear();
                slot.Guids.AddRange(group.Guids);
            }

            var handGuids = new HashSet<int>();
            if (native.Cards != null) foreach (var item in native.Cards)
                if (item != null && !item.isDisposed && item.CardData != null) handGuids.Add(item.CardData.Guid);
            for (int i = _cardSlots.Count - 1; i >= 0; i--) {
                var slot = _cardSlots[i];
                if (slot.Present) continue;
                if (slot.IsDirect && !_directExpanded) { RemoveSlotAt(i); changed = true; continue; }
                int remaining = 0;
                foreach (int guid in slot.Guids) if (handGuids.Contains(guid)) remaining++;
                slot.Count = remaining;
                if (slot.Tile == null) { RemoveSlotAt(i); changed = true; }
            }

            // Limit cards per page, leaving room for full-size target portraits and
            // the skill button on short screens. Keep card hit targets distinct.
            int pageSize = _owner!.height < 850f ? Columns : Columns * 2;
            int pageBefore = _cardPage, pagesBefore = _cardPageCount;
            _cardPageCount = Mathf.Max(1, (_cardSlots.Count + pageSize - 1) / pageSize);
            _cardPage = Mathf.Clamp(_cardPage, 0, _cardPageCount - 1);
            if (_cardPage != pageBefore || _cardPageCount != pagesBefore) changed = true;
            int start = _cardPage * pageSize;
            int end = Mathf.Min(_cardSlots.Count, start + pageSize);
            long playerId = native.Self?.player?.Id ?? 0L;
            _tiles.Clear();
            for (int i = 0; i < _cardSlots.Count; i++) {
                var slot = _cardSlots[i];
                bool inPage = i >= start && i < end;
                CardTile? tile = slot.Tile;
                if (tile == null) {
                    if (!inPage || !slot.Present || slot.Item == null) continue;
                    tile = BuildCard(native, slot.Item, playerId, slot.Count, slot.Key);
                    slot.Tile = tile;
                    changed = true;
                } else if (slot.Present && slot.Item != null &&
                    (tile.Item != slot.Item || tile.Guid != slot.Guid || tile.Key != slot.Key)) {
                    DestroyCardTile(tile);
                    tile = BuildCard(native, slot.Item, playerId, slot.Count, slot.Key);
                    slot.Tile = tile;
                    changed = true;
                }
                UpdateTileCount(tile, slot.Count, slot.Present);
                if (tile.Root.visible != inPage) { tile.Root.visible = inPage; changed = true; }
                if (inPage) _tiles.Add(tile);
            }
            if (_renderedCardPage != _cardPage) { _renderedCardPage = _cardPage; changed = true; }
            return changed;
        }

        private static void UpdateTileCount(CardTile tile, int count, bool available) {
            tile.Count = count;
            if (tile.CountLabel != null) tile.CountLabel.text = "×" + count;
            tile.Root.alpha = available ? 1f : count <= 0 ? .35f : .55f;
            tile.Hit.touchable = available;
            if (!available && tile.Hover) { tile.Hover = false; PaintTile(tile); }
        }

        private bool RemoveDirectSlots() {
            bool removed = false;
            for (int i = _cardSlots.Count - 1; i >= 0; i--) {
                if (!_cardSlots[i].IsDirect) continue;
                RemoveSlotAt(i);
                removed = true;
            }
            return removed;
        }

        private void RemoveSlotAt(int index) {
            var slot = _cardSlots[index];
            if (slot.Tile != null) DestroyCardTile(slot.Tile);
            _cardSlots.RemoveAt(index);
        }

        private void DestroyCardTile(CardTile tile) {
            if (_aimOrigins.TryGetValue(tile.Guid, out var origin) && ReferenceEquals(origin, tile.Root))
                _aimOrigins.Remove(tile.Guid);
            _tiles.Remove(tile);
            _dynamic.Remove(tile.Root);
            if (tile.Root.isDisposed) return;
            try {
                if (_root != null && !_root.isDisposed) _root.RemoveChild(tile.Root, true);
                else tile.Root.Dispose();
            } catch (Exception) { }
        }

        private void ClearCardTiles() {
            for (int i = _dynamic.Count - 1; i >= 0; i--) {
                var item = _dynamic[i];
                if (_skillComponent != null && ReferenceEquals(item, _skillComponent)) continue;
                _dynamic.RemoveAt(i);
                if (item == null || item.isDisposed) continue;
                try {
                    if (_root != null && !_root.isDisposed) _root.RemoveChild(item, true);
                    else item.Dispose();
                } catch (Exception) { }
            }
            _tiles.Clear();
            _aimOrigins.Clear();
            foreach (var slot in _cardSlots) slot.Tile = null;
        }

        internal void ResetCardLayout() {
            ClearCardTiles();
            _cardSlots.Clear();
            _cardSlotsValid = false;
            _cardSlotKey = long.MinValue;
            _renderedCardPage = -1;
            _cardPage = 0;
            _cardPageCount = 1;
            if (_root != null && !_root.isDisposed) UpdateExtraControls();
        }

        internal GObject? GetAimOrigin(UIHandCard_Button_Card? card) {
            if (card == null) return _skillButton;
            return card.CardData != null && _aimOrigins.TryGetValue(card.CardData.Guid, out var tile) && !tile.isDisposed ? tile : null;
        }

        private string FormatTargetTitle(string? targetName) {
            if (targetName == null) return Lang.Get("target_action_reselect");
            string name = StripNameUbb(targetName);
            if (string.IsNullOrWhiteSpace(name)) name = "?";
            // GRichTextField passes raw text to its HTML parser, unlike GTextField.
            if (_title is GRichTextField) name = XMLUtils.EncodeString(name);
            return Lang.Format("target_action_list_title", "[color=#FF6060]" + name + "[/color]");
        }

        // Keep the visible name, not the formatting instructions. Only the UBB
        // tags supported by the game's FairyGUI parser are stripped; unknown
        // bracketed text is preserved as literal text and cannot inject markup.
        internal static string StripNameUbb(string name) {
            var result = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++) {
                char c = name[i];
                if (c == '\\' && i + 1 < name.Length && name[i + 1] == '[') {
                    result.Append('［');
                    i++;
                    continue;
                }
                if (c == '[') {
                    int end = name.IndexOf(']', i + 1);
                    if (end >= 0) {
                        string token = name.Substring(i + 1, end - i - 1);
                        bool closing = token.StartsWith("/", StringComparison.Ordinal);
                        if (closing) token = token.Substring(1);
                        int equals = token.IndexOf('=');
                        string tag = (equals < 0 ? token : token.Substring(0, equals)).ToLowerInvariant();
                        switch (tag) {
                            case "img":
                                if (!closing) {
                                    int imageEnd = name.IndexOf("[/img]", end + 1, StringComparison.OrdinalIgnoreCase);
                                    if (imageEnd >= 0) end = imageEnd + "[/img]".Length - 1;
                                }
                                i = end;
                                continue;
                            case "url": case "b": case "i": case "u": case "sup": case "sub":
                            case "color": case "font": case "size": case "align": case "strike":
                                i = end;
                                continue;
                        }
                    }
                }
                switch (c) {
                    case '[': result.Append('［'); break;
                    case ']': result.Append('］'); break;
                    case '\\': result.Append('＼'); break;
                    case '\r': case '\n': case '\t': result.Append(' '); break;
                    default: result.Append(c); break;
                }
            }
            return result.ToString();
        }

        internal void SetTitle(string title) {
            if (_title == null || _title.isDisposed) return;
            ClearTargetChoices();
            _emptyActions = false;
            _directCount = 0; _directExpanded = false; _cardPage = 0; _cardPageCount = 1;
            UpdateExtraControls();
            if (_emptyLabel != null) _emptyLabel.visible = false;
            _titleText = title ?? string.Empty;
            _title.text = "[color=#FFFFFF]" + _titleText + "[/color]";
            Layout();
        }

        internal void SetWaiting(bool waiting) {
            _waiting = waiting;
            if (_root == null || _root.isDisposed) return;
            _root.alpha = waiting ? .78f : 1f;
            _root.sortingOrder = 32760;
            if (waiting) EndResize();
            if (waiting && _title != null) {
                _title.text = Lang.Get("target_action_waiting");
                _titleText = string.Empty;
            }
        }

        internal void UpdateCardUseCount(NativeContext native) {
            if (_useCount == null || _useCount.isDisposed || native.Self?.Property == null) return;
            var p = native.Self.Property;
            _useCount.text = Lang.Format("target_action_card_count", p.cardUseTimes.Value, p.CardMaxVailUseCount.Value);
        }

        internal void AcknowledgeUsedCard(int guid) {
            if (!Visible || !_waiting) return;
            foreach (var slot in _cardSlots) {
                if (slot.Count <= 0 || !slot.Guids.Contains(guid)) continue;
                slot.Count--;
                if (slot.Tile != null) UpdateTileCount(slot.Tile, slot.Count, slot.Count > 0);
                break;
            }
        }

        private void BuildExtraControls(GComponent root) {
            _useCount = ChoiceText(string.Empty, Color.white, 20, AlignType.Center);
            root.AddChild(_useCount);
            _directToggle = new GComponent { touchable = true, opaque = true };
            var background = new GGraph { touchable = false };
            background.DrawRect(1f, 1f, 1, Border, TileHover);
            _directToggle.AddChild(background);
            _directLabel = ChoiceText(string.Empty, Color.white, 20, AlignType.Center);
            _directToggle.AddChild(_directLabel);
            _directToggle.onClick.Add((EventCallback0)(() => {
                if (!Visible || _waiting || InputCaptured || !_hasDirect) return;
                _directExpanded = !_directExpanded; _cardPage = 0;
                UpdateExtraControls(); MarkInputConsume.Consume();
            }));
            root.AddChild(_directToggle);
            _cardPrev = BuildChoicePagerButton("‹", () => { if (_cardPage > 0) _cardPage--; });
            _cardNext = BuildChoicePagerButton("›", () => { if (_cardPage + 1 < _cardPageCount) _cardPage++; });
            _cardPageLabel = ChoiceText(string.Empty, Color.white, 18, AlignType.Center);
            root.AddChild(_cardPageLabel);
            UpdateExtraControls();
        }

        private void UpdateExtraControls() {
            if (_directToggle != null && _directLabel != null) {
                _directToggle.visible = _hasDirect;
                _directLabel.text = (_directExpanded ? "▾ " : "▸ ") + Lang.Format("target_action_direct_cards", _directCount);
            }
            if (_cardPrev != null && _cardNext != null && _cardPageLabel != null) {
                _cardPrev.visible = _cardNext.visible = _cardPageLabel.visible = _cardPageCount > 1;
                _cardPrev.grayed = _cardPage == 0;
                _cardNext.grayed = _cardPage + 1 >= _cardPageCount;
                _cardPageLabel.text = (_cardPage + 1) + "/" + _cardPageCount;
            }
        }

        private void LayoutExtraControls() {
            float y = HeaderHeight;
            float width = Mathf.Max(1f, _panelWidth - Padding * 2f);
            if (_useCount != null) { _useCount.SetXY(Padding, y); _useCount.SetSize(width, CountHeight); }
            y += CountHeight;
            if (_hasDirect && _directToggle != null && _directLabel != null) {
                _directToggle.SetXY(Padding, y + 2f); _directToggle.SetSize(width, DirectHeight - 6f);
                if (_directToggle.GetChildAt(0) is GGraph background)
                    background.DrawRect(width, DirectHeight - 6f, 1, Border, TileHover);
                _directLabel.SetSize(width, DirectHeight - 6f);
                y += DirectHeight;
            }
            if (_cardPageCount > 1 && _cardPrev != null && _cardNext != null && _cardPageLabel != null) {
                _cardPrev.SetXY(_panelWidth * .5f - 88f, y + 2f);
                _cardNext.SetXY(_panelWidth * .5f + 48f, y + 2f);
                _cardPageLabel.SetXY(_panelWidth * .5f - 43f, y + 2f);
                _cardPageLabel.SetSize(86f, 26f);
            }
        }

        private bool EnsureRoot() {
            if (_root != null && !_root.isDisposed && _owner == GRoot.inst && _root.parent == _owner &&
                _title != null && !_title.isDisposed && _background != null && !_background.isDisposed) return true;
            DisposeRoot();
            _owner = GRoot.inst;
            if (_owner == null || _owner.width < 180f || _owner.height < 160f) return false;
            // The stock package can be loaded even if the mark menu has never opened.
            // Do not require an existing instance of the mark HUD.
            if (UIPackage.GetByName("Expression") == null) return false;
            var root = UIExpression_Com_Preview.CreateInstance();
            if (root == null || root.txt_Tip == null || root.numChildren == 0) return false;
            root.name = "DirectTargetCast.WorldTargetSelection";
            root.touchable = true;
            root.opaque = true;
            root.SetPivot(0f, 0f, false);
            root.sortingOrder = 32760;
            _root = root;
            _background = root.GetChildAt(0);
            // Use the real Common/Com_BuffInfo background (the same di used by the
            // native monster Buff popup), not a hand-drawn replacement for it.
            if (UIPackage.GetByName("Common") != null) {
                UICom_BuffInfo? candidate = null;
                try {
                    candidate = UICom_BuffInfo.CreateInstance();
                    if (candidate != null && candidate.di != null && candidate.list_Buff != null) {
                        candidate.list_Buff.visible = false;
                        SetTouchableTree(candidate, false);
                        candidate.SetPivot(0f, 0f, false);
                        candidate.di.relations.ClearAll();
                        root.AddChildAt(candidate, 0);
                        _background.visible = false;
                        _background = candidate;
                        _buffBackground = candidate;
                        candidate = null;
                    }
                } catch (Exception) { /* Fall back to the stock mark-preview background. */ }
                finally { if (candidate != null && !candidate.isDisposed) candidate.Dispose(); }
            }
            _background.touchable = false;
            _glowOuter = new GGraph { touchable = false };
            _glowInner = new GGraph { touchable = false };
            root.AddChildAt(_glowOuter, 0);
            root.AddChildAt(_glowInner, root.GetChildIndex(_background) + 1);
            _title = root.txt_Tip;
            _title.touchable = false;
            _title.relations.ClearAll();
            _title.UBBEnabled = true;
            _title.autoSize = AutoSizeType.None;
            _title.singleLine = false;
            _title.color = Color.white;
            var titleFormat = _title.textFormat; titleFormat.size = 24; _title.textFormat = titleFormat;
            BuildExtraControls(root);
            _emptyLabel = ChoiceText(Lang.Get("target_action_no_available"), Color.white, 17, AlignType.Center);
            _emptyLabel.visible = false;
            root.AddChild(_emptyLabel);
            BuildCloseButton();
            BuildDragHandle();
            BuildResizeHandles();
            _owner.AddChild(root);
            root.visible = false;
            return true;
        }

        private CardTile BuildCard(NativeContext native, UIHandCard_Button_Card item, long playerId, int count, string key) {
            var tile = new GComponent { name = "DirectTargetCast.WorldCard." + item.CardData.Guid, touchable = true, opaque = false };
            var tileBackground = new GGraph { touchable = false };
            tile.AddChild(tileBackground);
            var visual = UICom_Card.CreateInstance();
            if (visual == null) throw new InvalidOperationException(Lang.Get("error_card_thumbnail_create"));
            visual.name = "DirectTargetCast.WorldCardVisual." + item.CardData.Guid;
            SetTouchableTree(visual, false);
            visual.tooltips = string.Empty;

            var config = item._config;
            var action = native.Logic!.card.cardActions.TryGetValue(config.Id, out var found) ? found : null;
            string name = config.NameID.GetLocal(UIStringType.Card);
            string description = action != null ? action.CardDescription(playerId, item.CardData) :
                config.DescId == 0 ? string.Empty : config.DescId.GetLocal(UIStringType.Card);
            string index = config.CardNumb == 0 ? string.Empty : config.CardNumb.GetLocal(UIStringType.Card);
            string comment = config.CommentId == 0 ? string.Empty : config.CommentId.GetLocal(UIStringType.Card);
            int cost = action != null ? action.GetCostValue(playerId, item.CardData) : config.Cost;
            CardView view = config.GetBattlePlayerCardView(playerId);
            CommonUIManager.RendererCardInRoom(playerId, visual, view, name, description, index, comment,
                cost, config.CardType, config.CardTargetType);
            SetTouchableTree(visual, false);
            visual.tooltips = string.Empty;
            tile.AddChild(visual);
            var entry = new CardTile { Root = tile, Background = tileBackground, Visual = visual,
                Item = item, Guid = item.CardData.Guid, Count = count, Key = key };
            {
                var countBack = new GGraph { touchable = false };
                countBack.DrawRect(42f, 27f, 1, Border, new Color(.10f, .10f, .12f, .94f));
                tile.AddChild(countBack);
                var amount = new GTextField {
                    touchable = false, text = "×" + count, color = new Color(1f, .83f, .42f),
                    align = AlignType.Center, verticalAlign = VertAlignType.Middle, autoSize = AutoSizeType.None, singleLine = true
                };
                var amountFormat = amount.textFormat; amountFormat.size = 20; amountFormat.bold = true; amount.textFormat = amountFormat;
                amount.SetSize(42f, 27f); tile.AddChild(amount);
                entry.CountBackground = countBack; entry.CountLabel = amount;
            }
            var frame = new GGraph { touchable = false, visible = false };
            tile.AddChild(frame); entry.Frame = frame;
            var hit = new GGraph { name = "DirectTargetCast.WorldCardHit." + entry.Guid, touchable = true };
            entry.Hit = hit;
            hit.onClick.Set((EventCallback0)(() => {
                if (Visible && !_waiting && !InputCaptured && !item.isDisposed && !item.IsRelease && item.CardData != null && item.CardData.Guid == entry.Guid)
                    _onCardSelected?.Invoke(item);
            }));
            hit.onRollOver.Add((EventCallback0)(() => { entry.Hover = true; PaintTile(entry); }));
            hit.onRollOut.Add((EventCallback0)(() => { entry.Hover = false; PaintTile(entry); }));
            tile.AddChild(hit);
            _dynamic.Add(tile);
            _aimOrigins[entry.Guid] = tile;
            _root!.AddChild(tile);
            return entry;
        }

        private static void PaintTile(CardTile tile) {
            tile.Background.DrawRect(tile.Root.width, tile.Root.height, 1, tile.Hover ? Border : new Color(.48f, .52f, .60f, .7f), tile.Hover ? TileHover : TileFill);
            tile.Frame.visible = tile.Hover;
        }
        private static void ResizeTile(CardTile tile, float x, float y, float w, float h) {
            tile.Root.SetXY(x, y); tile.Root.SetSize(w, h);
            float scale = Mathf.Min(Mathf.Max(1f, w - 10f) / Mathf.Max(1f, tile.Visual.width), Mathf.Max(1f, h - 10f) / Mathf.Max(1f, tile.Visual.height));
            tile.Visual.SetScale(scale, scale);
            tile.Visual.SetXY((w - tile.Visual.width * scale) * .5f, (h - tile.Visual.height * scale) * .5f);
            if (tile.CountBackground != null && tile.CountLabel != null) {
                tile.CountBackground.SetXY(2f, Mathf.Max(0f, h - 29f));
                tile.CountLabel.SetXY(2f, Mathf.Max(0f, h - 29f));
            }
            tile.Frame.DrawRect(w, h, 2, Border, Color.clear);
            tile.Hit.DrawRect(w, h, 0, Color.clear, new Color(1f, 1f, 1f, .003f));
            PaintTile(tile);
        }

        private void BuildSkillButton(NativeContext native) {
            var source = native.View?.com_Skill;
            var sourceButton = source?.btn_Skill;
            if (source == null || source.isDisposed || sourceButton == null || sourceButton.isDisposed)
                throw new InvalidOperationException(Lang.Get("error_native_skill_button_missing"));

            // Clone the complete native HandCard_Com_Skill component, not just the
            // button resource. Keep its original skin, label and cooldown display, while
            // deriving the picker's enabled state from the live skill rules below.
            var component = UIHandCard_Com_Skill.CreateInstance();
            if (component == null || component.btn_Skill == null)
                throw new InvalidOperationException(Lang.Get("error_native_skill_button_missing"));
            component.name = "DirectTargetCast.NativeSkillComponent";
            component.SetSize(source.width, source.height);
            int cooldown = Mathf.Max(0, native.Self?.Property?.activeSkillCD.Value ?? 0);
            component.showCD.selectedIndex = cooldown > 0 ? 1 : 0;
            component.txt_CD.text = cooldown.ToString();
            component.image_Tip.visible = false;
            component.image_Hover.visible = false;
            component.di_zhezhao.visible = false;
            component.txt_CD.visible = cooldown > 0;
            component.btn_Skill.title = sourceButton.title;
            component.btn_Skill.selectedTitle = sourceButton.selectedTitle;
            if (component.btn_Skill.txt_Name != null && sourceButton.txt_Name != null) {
                component.btn_Skill.txt_Name.text = sourceButton.txt_Name.text;
                component.btn_Skill.txt_Name.UBBEnabled = sourceButton.txt_Name.UBBEnabled;
            }
            component.btn_Skill.icon = sourceButton.icon;
            component.btn_Skill.selectedIcon = sourceButton.selectedIcon;
            component.btn_Skill.selected = sourceButton.selected;
            // The picker is driven by the live SkillUsable/activeSkillCD checks. The
            // native button can still carry a stale disabled state after a card reduces
            // cooldown, so do not copy that stale state into the independent picker.
            component.btn_Skill.grayed = false;
            component.btn_Skill.touchable = true;
            component.btn_Skill.tooltips = sourceButton.tooltips;
            component.btn_Skill.onClick.Set((EventCallback0)(() => {
                if (Visible && !_waiting && !InputCaptured && component.btn_Skill.touchable && !component.btn_Skill.grayed)
                    _onSkillSelected?.Invoke();
            }));
            _skillComponent = component;
            _skillButton = component.btn_Skill;
            _dynamic.Add(component);
            _root!.AddChild(component);
        }

        private void SyncSkillButton(NativeContext native, bool usable) {
            var source = native.View?.com_Skill;
            var sourceButton = source?.btn_Skill;
            var component = _skillComponent;
            if (source == null || sourceButton == null || component == null || component.isDisposed) return;
            int cooldown = Mathf.Max(0, native.Self?.Property?.activeSkillCD.Value ?? 0);
            component.showCD.selectedIndex = cooldown > 0 ? 1 : 0;
            component.txt_CD.text = cooldown.ToString();
            component.txt_CD.visible = cooldown > 0;
            component.di_zhezhao.visible = false;
            component.btn_Skill.title = sourceButton.title;
            component.btn_Skill.selectedTitle = sourceButton.selectedTitle;
            component.btn_Skill.selected = sourceButton.selected;
            component.btn_Skill.grayed = !usable;
            component.btn_Skill.touchable = usable;
            component.btn_Skill.tooltips = sourceButton.tooltips;
            if (component.btn_Skill.txt_Name != null && sourceButton.txt_Name != null)
                component.btn_Skill.txt_Name.text = sourceButton.txt_Name.text;
        }

        private void RemoveSkillButton() {
            var component = _skillComponent;
            _skillComponent = null;
            _skillButton = null;
            if (component == null) return;
            _dynamic.Remove(component);
            if (component.isDisposed) return;
            try {
                if (_root != null && !_root.isDisposed) _root.RemoveChild(component, true);
                else component.Dispose();
            } catch (Exception) { }
        }

        private static GComponent? CloneNativeCloseButton() {
            GButton? Clone(GButton? source) {
                if (source == null || source.isDisposed || string.IsNullOrEmpty(source.resourceURL)) return null;
                try { return UIPackage.CreateObjectFromURL(source.resourceURL) as GButton; }
                catch (Exception) { return null; }
            }
            GComponent? sample = null;
            try {
                if (UIPackage.GetByName("BattleRelicInfo") != null) {
                    sample = UIBattleRelicInfoWindow.CreateInstance();
                    var result = Clone((sample as UIBattleRelicInfoWindow)?.btn_Close);
                    if (result != null) return result;
                }
            } catch (Exception) { }
            finally { if (sample != null && !sample.isDisposed) sample.Dispose(); sample = null; }
            try {
                if (UIPackage.GetByName("Rule") != null) {
                    sample = UIRuleWindow.CreateInstance();
                    var result = Clone((sample as UIRuleWindow)?.btn_Close);
                    if (result != null) return result;
                }
            } catch (Exception) { }
            finally { if (sample != null && !sample.isDisposed) sample.Dispose(); sample = null; }
            try {
                if (UIPackage.GetByName("ActivityPopup") != null) {
                    sample = UIActivityPopupWindow.CreateInstance();
                    var result = Clone((sample as UIActivityPopupWindow)?.btn_Close);
                    if (result != null) return result;
                }
            } catch (Exception) { }
            finally { if (sample != null && !sample.isDisposed) sample.Dispose(); sample = null; }
            return null;
        }

        private static GComponent CreateFallbackCloseButton() {
            var button = new GComponent {
                name = "DirectTargetCast.FallbackCloseButton",
                touchable = true,
                opaque = true
            };
            button.SetSize(30f, 30f);

            var background = new GGraph { touchable = false };
            background.DrawRect(30f, 30f, 1, new Color(.78f, .67f, .52f, .95f), new Color(.12f, .14f, .18f, .96f));
            button.AddChild(background);

            var label = new GTextField {
                text = "×",
                color = Color.white,
                align = AlignType.Center,
                verticalAlign = VertAlignType.Middle,
                autoSize = AutoSizeType.None,
                singleLine = true,
                touchable = false
            };
            var format = label.textFormat;
            format.size = 22;
            format.bold = true;
            label.textFormat = format;
            label.SetSize(30f, 30f);
            button.AddChild(label);
            return button;
        }

        private void BuildCloseButton() {
            // Prefer the game's own button skin, but do not make the entire picker
            // depend on optional UI packages or a non-empty resourceURL.
            var button = CloneNativeCloseButton() ?? CreateFallbackCloseButton();
            button.name = "DirectTargetCast.NativeCloseButton";
            if (button.width <= 0f || button.height <= 0f) button.SetSize(30f, 30f);
            button.touchable = true;
            button.tooltips = Lang.Get("target_action_close");
            button.onClick.Set((EventCallback0)(() => _onClose?.Invoke()));
            _closeButton = button;
            _root!.AddChild(button);
        }

        private void ClearDynamic() {
            for (int i = _dynamic.Count - 1; i >= 0; i--) {
                var item = _dynamic[i];
                if (item != null && !item.isDisposed) {
                    try { _root?.RemoveChild(item, true); } catch (Exception) { }
                }
            }
            _dynamic.Clear(); _tiles.Clear();
            _aimOrigins.Clear();
            _skillButton = null;
            _skillComponent = null;
            foreach (var slot in _cardSlots) slot.Tile = null;
        }

        private static void SetTouchableTree(GObject item, bool touchable) {
            if (item == null || item.isDisposed) return;
            item.touchable = touchable;
            if (!touchable) item.tooltips = string.Empty;
            if (item is GComponent component) {
                for (int i = 0; i < component.numChildren; i++) SetTouchableTree(component.GetChildAt(i), touchable);
            }
        }

        internal void Hide() {
            if (_root != null && !_root.isDisposed) _root.visible = false;
            _onCardSelected = null;
            _onSkillSelected = null;
            _onClose = null;
            ClearTargetChoices();
            _emptyActions = false;
            _directCount = 0; _directExpanded = false; _cardPage = 0; _cardPageCount = 1;
            UpdateExtraControls();
            if (_emptyLabel != null) _emptyLabel.visible = false;
            _waiting = false;
            EndResize(); EndDrag(); _positioned = false; _hasAnchor = false;
            foreach (var tile in _tiles) if (!tile.Root.isDisposed && tile.Hover) { tile.Hover = false; PaintTile(tile); }
        }

        private void DisposeRoot() {
            ClearTargetChoices();
            _emptyLabel = null; _emptyActions = false;
            _useCount = null; _directLabel = null; _directToggle = null;
            _cardPrev = null; _cardNext = null; _cardPageLabel = null;
            _directCount = 0; _directExpanded = false; _cardPage = 0; _cardPageCount = 1;
            ClearDynamic();
            _cardSlots.Clear(); _cardSlotsValid = false; _cardSlotKey = long.MinValue; _renderedCardPage = -1;
            var root = _root;
            _root = null; _background = null; _buffBackground = null; _glowOuter = null; _glowInner = null;
            _title = null; _owner = null; _closeButton = null; _dragHandle = null; _handles.Clear(); _positioned = false; _hasAnchor = false; _resizing = false; _dragging = false;
            _titleText = string.Empty; _panelWidth = 0f; _panelHeight = 0f;
            if (root != null && !root.isDisposed) {
                try { root.RemoveFromParent(); root.Dispose(); } catch (Exception) { }
            }
        }

        public void Dispose() {
            Hide();
            DisposeRoot();
        }
    }
}
