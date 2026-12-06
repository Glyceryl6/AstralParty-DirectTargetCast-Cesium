using Core;
using CesiumLoader.SDK.Inputs;
using System;
using System.Collections.Generic;
using FairyGUI;
using GameLogic;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>World-click card picker using the stock rounded mark-preview component.</summary>
    internal sealed class WorldTargetSelectionPanel : IDisposable {
        private const int Columns = 3;
        private const float DefaultTileWidth = 126f;
        private const float DefaultTileHeight = 172f;
        private const float Padding = 16f;
        private const float TitleHeight = 58f;
        private const float SkillHeight = 46f;
        private const float Gap = 8f;
        private const float Edge = 12f;
        private const float Margin = 8f;

        private static readonly Color Border = new Color(.91f, .75f, .48f, 1f);
        private static readonly Color TileFill = new Color(.08f, .10f, .15f, .90f);
        private static readonly Color TileHover = new Color(.18f, .27f, .35f, .98f);
        private static readonly Color SkillFill = new Color(.18f, .32f, .25f, .96f);
        private static readonly Color SkillHover = new Color(.27f, .46f, .34f, 1f);

        private UIExpression_Com_Preview? _root;
        private GObject? _background;
        private UICom_BuffInfo? _buffBackground;
        private GGraph? _glowOuter, _glowInner;
        private GGraph? _skillBackground;
        private GTextField? _skillLabel;
        private readonly List<CardTile> _tiles = new List<CardTile>();
        private readonly List<ResizeHandle> _handles = new List<ResizeHandle>();
        private bool _positioned, _hasAnchor, _userSized, _resizing;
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
            internal int Guid;
            internal bool Hover;
        }
        private sealed class ResizeHandle {
            internal GGraph Graph = null!;
            internal int X, Y;
            internal bool Hover;
        }
        private GTextField? _title;
        private GComponent? _skillButton;
        private GComponent? _closeButton;
        private readonly Dictionary<int, GObject> _aimOrigins = new Dictionary<int, GObject>();
        private readonly Dictionary<int, UIHandCard_Button_Card> _representatives = new Dictionary<int, UIHandCard_Button_Card>();
        private Action? _onClose;
        private bool _waiting;
        private sealed class CardGroup {
            internal UIHandCard_Button_Card Item = null!;
            internal int Count;
            internal string Key = string.Empty;
        }
        private readonly List<GObject> _dynamic = new List<GObject>();
        private GRoot? _owner;
        private string _signature = string.Empty;
        private string _titleText = string.Empty;
        private float _panelWidth, _panelHeight;
        private Action<UIHandCard_Button_Card>? _onCardSelected;
        private Action? _onSkillSelected;

        internal bool Visible => _root != null && !_root.isDisposed && _root.onStage && _root.visible;

        internal bool ContainsPointer {
            get {
                if (!Visible) return false;
                if (_resizing) return true;
                Vector2 point = Stage.inst.touchPosition;
                if (Targeting.Contains(_root, point)) return true;
                GObject? target = GRoot.inst.touchTarget;
                for (GObject? node = target; node != null; node = node.parent)
                    if (ReferenceEquals(node, _root)) return true;
                return false;
            }
        }

        internal bool Show(NativeContext native, string title,
            IReadOnlyList<UIHandCard_Button_Card> cards, bool showSkill,
            Action<UIHandCard_Button_Card> onCardSelected, Action onSkillSelected, Action onClose, Vector2 screenPoint) {
            if (native == null || native.Logic == null || cards == null || (cards.Count == 0 && !showSkill)) {
                Hide(); return false;
            }
            if (!EnsureRoot()) return false;
            try {
                var groups = GroupCards(native, cards);
                string signature = MakeSignature(groups, showSkill);
                _onCardSelected = onCardSelected;
                _onSkillSelected = onSkillSelected;
                _onClose = onClose;
                _waiting = false;
                bool changed = signature != _signature || _dynamic.Count == 0 || !SameRepresentatives(groups);
                if (changed) {
                    ClearDynamic();
                    long playerId = native.Self?.player?.Id ?? 0L;
                    foreach (var group in groups) BuildCard(native, group.Item, playerId, group.Count);
                    if (showSkill) BuildSkillButton();
                    _signature = signature;
                }
                if (_titleText != title) {
                    _titleText = title;
                    _title!.text = "[color=#FFFFFF]" + title + "[/color]";
                }
                if (changed || !_positioned || _ownerWidth != _owner!.width || _ownerHeight != _owner.height) Layout();
                if (!_positioned) PlaceInitially(screenPoint);
                _root!.alpha = 1f;
                _root.visible = true;
                _root.sortingOrder = 32760;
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
            _panelWidth = Mathf.Clamp(_userSized ? _requestedWidth : defaultWidth, Mathf.Min(320f, maxWidth), maxWidth);
            _panelHeight = Mathf.Clamp(_userSized ? _requestedHeight : defaultHeight, Mathf.Min(MinimumHeight(rows), maxHeight), maxHeight);
            _root.SetScale(1f, 1f);
            _root.SetSize(_panelWidth, _panelHeight);
            _background!.SetXY(0f, 0f);
            _background.SetSize(_panelWidth, _panelHeight);
            if (_buffBackground != null) {
                _buffBackground.di.SetXY(0f, 0f);
                _buffBackground.di.SetSize(_panelWidth, _panelHeight);
            }
            _title!.SetXY(Padding, 8f);
            _title.SetSize(Mathf.Max(1f, _panelWidth - Padding * 2f - 36f), TitleHeight);
            _closeButton!.SetXY(_panelWidth - Padding - 28f, 12f);
            float tileWidth = Mathf.Max(1f, (_panelWidth - Padding * 2f - (Columns - 1) * Gap) / Columns);
            float tileHeight = rows == 0 ? 0f : Mathf.Max(1f, (_panelHeight - chrome - (rows - 1) * Gap) / rows);
            for (int i = 0; i < _tiles.Count; i++) {
                int col = i % Columns, row = i / Columns;
                int rowCount = Mathf.Min(Columns, _tiles.Count - row * Columns);
                float left = (_panelWidth - rowCount * tileWidth - (rowCount - 1) * Gap) * .5f;
                ResizeTile(_tiles[i], left + col * (tileWidth + Gap), Padding + TitleHeight + row * (tileHeight + Gap), tileWidth, tileHeight);
            }
            if (_skillButton != null) {
                _skillButton.SetXY(Padding, _panelHeight - Padding - SkillHeight);
                _skillButton.SetSize(_panelWidth - Padding * 2f, SkillHeight);
                _skillBackground!.DrawRect(_skillButton.width, SkillHeight, 1, Border, SkillFill);
                _skillLabel!.SetSize(_skillButton.width - 12f, SkillHeight);
            }
            // Decorative outline must not stop selection if a native mesh API is unavailable.
            try {
                DrawGlow(_glowOuter, 5f, new Color(1f, .78f, .32f, .16f), 4f);
                DrawGlow(_glowInner, 1f, new Color(1f, .83f, .42f, .85f), 2f);
            } catch (Exception) {
                if (_glowOuter != null) _glowOuter.visible = false;
                if (_glowInner != null) _glowInner.visible = false;
            }
            _root.SetChildIndex(_closeButton, _root.numChildren - 1);
            LayoutHandles();
            if (_positioned) ClampPosition(_root.x, _root.y);
        }

        private float ChromeHeight => Padding * 2f + TitleHeight + (_skillButton != null ? SkillHeight + Gap : 0f);
        private float MinimumHeight(int rows) => ChromeHeight + rows * 100f + Mathf.Max(0, rows - 1) * Gap;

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
                if (!InputService.IsMouseButtonHeld(0)) EndResize();
            }
            if (!screenPoint.HasValue || _resizing) return;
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
            if (!Visible || _waiting || _resizing) return null;
            Vector2 point = Stage.inst.touchPosition;
            foreach (var handle in _handles) if (Targeting.Contains(handle.Graph, point)) return null;
            foreach (var tile in _tiles)
                if (Targeting.Contains(tile.Hit, point) && !tile.Item.isDisposed && !tile.Item.IsRelease &&
                    tile.Item.CardData != null && tile.Item.CardData.Guid == tile.Guid) return tile.Item;
            return null;
        }

        private void BuildResizeHandles() {
            for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
                if (x == 0 && y == 0) continue;
                var handle = new ResizeHandle { X = x, Y = y, Graph = new GGraph { touchable = true } };
                handle.Graph.name = "DirectTargetCast.Resize." + x + "." + y;
                handle.Graph.onTouchBegin.Add((EventContext e) => {
                    if (!Visible || e.inputEvent == null || e.inputEvent.button != 0 || _owner == null || _root == null) return;
                    _resizing = true; _resizeX = handle.X; _resizeY = handle.Y;
                    _resizePointer = _owner.GlobalToLocal(Stage.inst.touchPosition);
                    _resizeLastPointer = _resizePointer;
                    _resizeRect = new Rect(_root.x, _root.y, _panelWidth, _panelHeight);
                    e.CaptureTouch(); e.StopPropagation();
                    Stage.inst.CancelClick(e.inputEvent.touchId);
                });
                handle.Graph.onTouchMove.Add((EventContext e) => { if (_resizing) { ResizeToPointer(); e.StopPropagation(); } });
                handle.Graph.onTouchEnd.Add((EventContext e) => {
                    if (_resizing) { ResizeToPointer(); EndResize(); e.StopPropagation(); }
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
                DrawHandle(h);
                _root!.SetChildIndex(h.Graph, _root.numChildren - 1);
            }
        }
        private static void DrawHandle(ResizeHandle h) {
            Color tint = h.Hover ? new Color(1f, .86f, .48f, .40f) : new Color(1f, 1f, 1f, h.X == 1 && h.Y == 1 ? .18f : .003f);
            h.Graph.DrawRect(h.Graph.width, h.Graph.height, 0, Color.clear, tint);
        }
        private void ResizeToPointer() {
            if (!_resizing || _root == null || _owner == null) return;
            Vector2 pointer = _owner.GlobalToLocal(Stage.inst.touchPosition);
            if (pointer == _resizeLastPointer) return;
            _resizeLastPointer = pointer;
            Vector2 d = pointer - _resizePointer;
            float l = _resizeRect.xMin, r = _resizeRect.xMax, t = _resizeRect.yMin, b = _resizeRect.yMax;
            float minW = Mathf.Min(320f, _owner.width - Margin * 2f);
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
                string key = data.CardId + ":" + data.IsTemp + ":" + data.PurifyNum + ":" + cost + ":" + description;
                if (!byKey.TryGetValue(key, out var group)) {
                    group = new CardGroup { Item = item, Count = 0, Key = key };
                    byKey.Add(key, group); groups.Add(group);
                }
                group.Count++;
            }
            return groups;
        }

        private bool SameRepresentatives(List<CardGroup> groups) {
            if (_representatives.Count != groups.Count) return false;
            foreach (var group in groups)
                if (!_representatives.TryGetValue(group.Item.CardData.Guid, out var item) || !ReferenceEquals(item, group.Item)) return false;
            return true;
        }

        private static string MakeSignature(List<CardGroup> groups, bool showSkill) {
            var values = new List<string>(groups.Count + 2) { Lang.Code, showSkill ? "skill" : "no-skill" };
            foreach (var group in groups)
                values.Add(group.Item.CardData.Guid + ":" + group.Count + ":" + group.Key);
            return string.Join(";", values);
        }

        internal GObject? GetAimOrigin(UIHandCard_Button_Card? card) {
            if (card == null) return _skillButton;
            return card.CardData != null && _aimOrigins.TryGetValue(card.CardData.Guid, out var tile) && !tile.isDisposed ? tile : null;
        }

        internal void SetWaiting(bool waiting) {
            _waiting = waiting;
            if (_root == null || _root.isDisposed) return;
            _root.alpha = waiting ? .70f : 1f;
            _root.sortingOrder = waiting ? 0 : 32760;
            if (waiting) EndResize();
            if (waiting && _title != null) {
                _title.text = Lang.Get("target_action_waiting");
                _titleText = string.Empty;
            }
        }

        private bool EnsureRoot() {
            if (_root != null && !_root.isDisposed && _owner == GRoot.inst && _root.parent == _owner &&
                _title != null && !_title.isDisposed && _background != null && !_background.isDisposed && _closeButton != null && !_closeButton.isDisposed) return true;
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
            BuildCloseButton();
            BuildResizeHandles();
            _owner.AddChild(root);
            root.visible = false;
            return true;
        }

        private void BuildCard(NativeContext native, UIHandCard_Button_Card item, long playerId, int count) {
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
                Item = item, Guid = item.CardData.Guid };
            if (count > 1) {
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
                if (Visible && !_waiting && !_resizing && !item.isDisposed && !item.IsRelease && item.CardData != null && item.CardData.Guid == entry.Guid)
                    _onCardSelected?.Invoke(item);
            }));
            hit.onRollOver.Add((EventCallback0)(() => { entry.Hover = true; PaintTile(entry); }));
            hit.onRollOut.Add((EventCallback0)(() => { entry.Hover = false; PaintTile(entry); }));
            tile.AddChild(hit);
            _tiles.Add(entry); _dynamic.Add(tile);
            _aimOrigins[entry.Guid] = tile; _representatives[entry.Guid] = item;
            _root!.AddChild(tile);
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

        private void BuildSkillButton() {
            var button = new GComponent {
                name = "DirectTargetCast.WorldSkillButton",
                touchable = true,
                opaque = true
            };
            button.SetSize(320f, SkillHeight);
            var background = new GGraph { touchable = false };
            background.SetSize(button.width, button.height);
            background.DrawRect(button.width, button.height, 1, Border, SkillFill);
            button.AddChild(background);
            var label = new GTextField {
                text = Lang.Get("target_action_skill_button"),
                touchable = false,
                autoSize = AutoSizeType.None,
                singleLine = true,
                align = AlignType.Center,
                verticalAlign = VertAlignType.Middle,
                color = Color.white
            };
            var format = label.textFormat;
            format.size = 20;
            format.bold = true;
            label.textFormat = format;
            label.SetSize(button.width - 12f, button.height);
            label.SetXY(6f, 0f);
            button.AddChild(label);
            button.onRollOver.Add((EventCallback0)(() => background.DrawRect(button.width, button.height, 1, Border, SkillHover)));
            button.onRollOut.Add((EventCallback0)(() => background.DrawRect(button.width, button.height, 1, Border, SkillFill)));
            button.onClick.Set((EventCallback0)(() => { if (Visible && !_waiting && !_resizing) _onSkillSelected?.Invoke(); }));
            _skillButton = button; _skillBackground = background; _skillLabel = label;
            _dynamic.Add(button);
            _root!.AddChild(button);
        }

        private void BuildCloseButton() {
            var button = new GComponent { name = "DirectTargetCast.WorldClose", touchable = true, opaque = true };
            button.SetSize(26f, 26f);
            var bg = new GGraph { touchable = false };
            bg.SetSize(26f, 26f); bg.DrawRect(26f, 26f, 1, Border, TileFill);
            button.AddChild(bg);
            var label = new GTextField { text = "×", touchable = false, color = Color.white, align = AlignType.Center,
                verticalAlign = VertAlignType.Middle, autoSize = AutoSizeType.Shrink };
            var fmt = label.textFormat; fmt.size = 22; fmt.bold = true; label.textFormat = fmt;
            label.SetSize(26f, 26f); button.AddChild(label);
            button.onClick.Set((EventCallback0)(() => _onClose?.Invoke()));
            button.onRollOver.Add((EventCallback0)(() => bg.DrawRect(26f, 26f, 1, Border, TileHover)));
            button.onRollOut.Add((EventCallback0)(() => bg.DrawRect(26f, 26f, 1, Border, TileFill)));
            _closeButton = button; _root!.AddChild(button);
        }

        private void ClearDynamic() {
            _signature = string.Empty;
            for (int i = _dynamic.Count - 1; i >= 0; i--) {
                var item = _dynamic[i];
                if (item != null && !item.isDisposed) {
                    try { _root?.RemoveChild(item, true); } catch (Exception) { }
                }
            }
            _dynamic.Clear(); _tiles.Clear();
            _aimOrigins.Clear();
            _representatives.Clear();
            _skillButton = null; _skillBackground = null; _skillLabel = null;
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
            _waiting = false;
            EndResize(); _positioned = false; _hasAnchor = false;
            foreach (var tile in _tiles) if (!tile.Root.isDisposed && tile.Hover) { tile.Hover = false; PaintTile(tile); }
        }

        private void DisposeRoot() {
            ClearDynamic();
            var root = _root;
            _root = null; _background = null; _buffBackground = null; _glowOuter = null; _glowInner = null;
            _title = null; _owner = null; _closeButton = null; _handles.Clear(); _positioned = false; _hasAnchor = false; _resizing = false;
            _signature = string.Empty; _titleText = string.Empty; _panelWidth = 0f; _panelHeight = 0f;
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
