using Core;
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
        private const float TileWidth = 88f;
        private const float TileHeight = 118f;
        private const float CardWidth = 76f;
        private const float CardHeight = 104f;
        private const float Padding = 12f;
        private const float TitleHeight = 42f;
        private const float SkillHeight = 42f;

        private static readonly Color Border = new Color(.91f, .75f, .48f, 1f);
        private static readonly Color TileFill = new Color(.08f, .10f, .15f, .90f);
        private static readonly Color TileHover = new Color(.18f, .27f, .35f, .98f);
        private static readonly Color SkillFill = new Color(.18f, .32f, .25f, .96f);
        private static readonly Color SkillHover = new Color(.27f, .46f, .34f, 1f);

        private UIExpression_Com_Preview? _root;
        private GObject? _background;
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
                if (signature != _signature || _dynamic.Count == 0 || !SameRepresentatives(groups)) {
                    ClearDynamic();
                    int rows = Mathf.CeilToInt(groups.Count / (float)Columns);
                    float gridHeight = rows * TileHeight + Mathf.Max(0, rows - 1) * 6f;
                    float skillHeight = showSkill ? SkillHeight + 10f : 0f;
                    float width = Padding * 2f + Columns * TileWidth + (Columns - 1) * 6f;
                    float height = Padding + TitleHeight + 5f + gridHeight + skillHeight + Padding;
                    width = Mathf.Min(width, Mathf.Max(180f, _owner!.width - 12f));
                    _panelWidth = width;
                    _panelHeight = height;
                    long playerId = native.Self?.player?.Id ?? 0L;
                    for (int i = 0; i < groups.Count; i++) {
                        var group = groups[i];
                        BuildCard(native, group.Item, playerId, group.Count, i % Columns, i / Columns,
                            Padding, Padding + TitleHeight + 5f);
                    }
                    if (showSkill) BuildSkillButton(width, Padding + TitleHeight + 5f + gridHeight + 8f);
                    _signature = signature;
                }
                if (_titleText != title) {
                    _titleText = title;
                    _title!.text = "[color=#FFFFFF]" + title + "[/color]";
                }
                _root!.SetSize(_panelWidth, _panelHeight);
                _background!.SetSize(_panelWidth, _panelHeight);
                _title!.SetXY(Padding, 5f);
                _title.SetSize(_panelWidth - Padding * 2f - 28f, TitleHeight);
                _closeButton!.SetXY(_panelWidth - Padding - 26f, 10f);
                _root.SetChildIndex(_closeButton, _root.numChildren - 1);
                _root.alpha = 1f;
                Position(screenPoint);
                _root.visible = true;
                _root.sortingOrder = 32760;
                return true;
            } catch {
                Hide();
                throw;
            }
        }

        private void Position(Vector2 screenPoint) {
            if (_root == null || _owner == null) return;
            float scale = Mathf.Min(1f, Mathf.Min((_owner.width - 8f) / Mathf.Max(1f, _panelWidth),
                (_owner.height - 8f) / Mathf.Max(1f, _panelHeight)));
            scale = Mathf.Max(.45f, scale);
            _root.SetScale(scale, scale);
            float renderedWidth = _panelWidth * scale;
            float renderedHeight = _panelHeight * scale;
            Vector2 anchor = _owner.GlobalToLocal(screenPoint);
            float x = Mathf.Clamp(anchor.x - renderedWidth * .5f, 4f, Mathf.Max(4f, _owner.width - renderedWidth - 4f));
            float y = anchor.y + 22f;
            if (y + renderedHeight > _owner.height - 4f) y = anchor.y - renderedHeight - 22f;
            y = Mathf.Clamp(y, 4f, Mathf.Max(4f, _owner.height - renderedHeight - 4f));
            _root.SetXY(x, y);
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
            root.opaque = false;
            root.sortingOrder = 32760;
            _root = root;
            _background = root.GetChildAt(0);
            _title = root.txt_Tip;
            _title.touchable = false;
            _title.UBBEnabled = true;
            _title.autoSize = AutoSizeType.Shrink;
            _title.singleLine = true;
            BuildCloseButton();
            _owner.AddChild(root);
            root.visible = false;
            return true;
        }

        private void BuildCard(NativeContext native, UIHandCard_Button_Card item, long playerId, int count,
            int column, int row, float left, float top) {
            var tile = new GComponent {
                name = "DirectTargetCast.WorldCard." + item.CardData.Guid,
                touchable = true,
                opaque = false
            };
            tile.SetSize(TileWidth, TileHeight);
            float x = left + column * (TileWidth + 6f);
            float y = top + row * (TileHeight + 6f);
            tile.SetXY(x, y);

            var tileBackground = new GGraph { touchable = false };
            tileBackground.SetSize(TileWidth, TileHeight);
            tileBackground.DrawRect(TileWidth, TileHeight, 1, new Color(.48f, .52f, .60f, .7f), TileFill);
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
            float sourceWidth = Mathf.Max(1f, visual.width);
            float sourceHeight = Mathf.Max(1f, visual.height);
            float scale = Mathf.Min(CardWidth / sourceWidth, CardHeight / sourceHeight);
            float renderedWidth = sourceWidth * scale;
            float renderedHeight = sourceHeight * scale;
            visual.SetScale(scale, scale);
            visual.SetXY((TileWidth - renderedWidth) * .5f, (TileHeight - renderedHeight) * .5f);
            tile.AddChild(visual);

            if (count > 1) {
                var countBack = new GGraph { touchable = false };
                countBack.SetSize(38f, 25f);
                countBack.SetXY(2f, TileHeight - 27f);
                countBack.DrawRect(38f, 25f, 1, Border, new Color(.10f, .10f, .12f, .94f));
                tile.AddChild(countBack);
                var amount = new GTextField {
                    touchable = false, text = "×" + count, color = new Color(1f, .83f, .42f),
                    align = AlignType.Center, verticalAlign = VertAlignType.Middle, autoSize = AutoSizeType.Shrink, singleLine = true
                };
                var amountFormat = amount.textFormat; amountFormat.size = 20; amountFormat.bold = true; amount.textFormat = amountFormat;
                amount.SetSize(38f, 25f); amount.SetXY(2f, TileHeight - 27f);
                tile.AddChild(amount);
            }
            var frame = new GGraph { touchable = false };
            frame.SetSize(TileWidth, TileHeight);
            frame.DrawRect(TileWidth, TileHeight, 2, Border, Color.clear);
            frame.visible = false;
            tile.AddChild(frame);

            var hit = new GGraph {
                name = "DirectTargetCast.WorldCardHit." + item.CardData.Guid,
                touchable = true
            };
            hit.SetSize(TileWidth, TileHeight);
            hit.DrawRect(TileWidth, TileHeight, 1, Color.clear, new Color(1f, 1f, 1f, .002f));
            int capturedGuid = item.CardData.Guid;
            hit.onClick.Set((EventCallback0)(() => {
                if (Visible && !_waiting && !item.isDisposed && !item.IsRelease && item.CardData != null && item.CardData.Guid == capturedGuid)
                    _onCardSelected?.Invoke(item);
            }));
            hit.onRollOver.Add((EventCallback0)(() => {
                frame.visible = true;
                tileBackground.DrawRect(TileWidth, TileHeight, 1, Border, TileHover);
            }));
            hit.onRollOut.Add((EventCallback0)(() => {
                frame.visible = false;
                tileBackground.DrawRect(TileWidth, TileHeight, 1, new Color(.48f, .52f, .60f, .7f), TileFill);
            }));
            tile.AddChild(hit);
            _dynamic.Add(tile);
            _aimOrigins[capturedGuid] = tile;
            _representatives[capturedGuid] = item;
            _root!.AddChild(tile);
        }

        private void BuildSkillButton(float width, float y) {
            var button = new GComponent {
                name = "DirectTargetCast.WorldSkillButton",
                touchable = true,
                opaque = true
            };
            button.SetSize(width - Padding * 2f, SkillHeight);
            button.SetXY(Padding, y);
            var background = new GGraph { touchable = false };
            background.SetSize(button.width, button.height);
            background.DrawRect(button.width, button.height, 1, Border, SkillFill);
            button.AddChild(background);
            var label = new GTextField {
                text = Lang.Get("target_action_skill_button"),
                touchable = false,
                autoSize = AutoSizeType.Shrink,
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
            button.onClick.Set((EventCallback0)(() => { if (Visible && !_waiting) _onSkillSelected?.Invoke(); }));
            _skillButton = button;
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
            _dynamic.Clear();
            _aimOrigins.Clear();
            _representatives.Clear();
            _skillButton = null;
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
        }

        private void DisposeRoot() {
            ClearDynamic();
            var root = _root;
            _root = null; _background = null; _title = null; _owner = null; _closeButton = null;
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
