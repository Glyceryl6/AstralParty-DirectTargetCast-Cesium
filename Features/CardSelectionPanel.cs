using System;
using System.Collections.Generic;
using System.Text;
using FairyGUI;
using GameLogic;
using Tools;
using UI;
using UnityEngine;

namespace DirectTargetCast.Features {
    /// <summary>Expandable quick-use panel. All objects are owned by this mod.</summary>
    internal sealed class CardSelectionPanel : IDisposable {
        private const float PanelWidth = 680f;
        private const float HeaderWidth = 330f;
        private const float HeaderHeight = 54f;
        private const float TileWidth = 82f;
        private const float TileHeight = 118f;
        private const float CardWidth = 72f;
        private const float CardHeight = 98f;
        private const int CardsPerGroupRow = 3;

        private static readonly Color Border = new Color(.98f, .79f, .42f, 1f);
        private static readonly Color HeaderFill = new Color(.02f, .025f, .035f, .86f);
        private static readonly Color BodyFill = new Color(.055f, .08f, .14f, .91f);
        private static readonly Color GroupFill = new Color(.10f, .13f, .19f, .76f);
        private static readonly Color EnabledFill = new Color(.18f, .34f, .25f, .96f);
        private static readonly Color DisabledFill = new Color(.23f, .18f, .21f, .92f);
        private static readonly Color PrimaryText = new Color(1f, .93f, .78f, 1f);
        private static readonly Color SecondaryText = new Color(.93f, .86f, .69f, 1f);

        private sealed class Entry {
            internal UIHandCard_Button_Card Item = null!;
            internal int CardId;
            internal int Count;
            internal string Name = string.Empty;
            internal UICom_Card Visual = null!;
            internal Card? Action;
            internal bool InfoVisible;
            internal GComponent Tile = null!;
            internal GGraph Frame = null!;
            internal GGraph HitArea = null!;
            internal bool Enabled;
        }

        private enum CardCategory {
            PlayerSelf = 0,
            PlayerTeammate = 1,
            PlayerSelfAndTeammate = 2,
            PlayerEnemy = 3,
            PlayerOther = 4,
            Monster = 5,
            PlayerAndMonster = 6,
            Land = 7,
            Building = 8
        }

        private sealed class Group {
            internal CardCategory Category;
            internal readonly List<Entry> Entries = new List<Entry>();
            internal float Height;
        }

        private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();
        private readonly LocalTooltip _tooltip = new LocalTooltip();
        private GComponent? _root;
        private GComponent? _header;
        private GGraph? _headerBackground;
        private GComponent? _body;
        private GTextField? _heading;
        private GTextField? _confirmText;
        private GGraph? _confirmFrame;
        private GComponent? _confirmButton;
        private GRoot? _owner;
        private string _signature = string.Empty;
        private bool _expanded;
        private float _bodyHeight;
        private int _lastEnabledRefresh = -1000;

        internal Action<UIHandCard_Button_Card>? OnSelect;
        internal Action? OnConfirm;
        internal bool Expanded => _expanded;
        internal GObject? Root => _root;
        internal void ToggleExpanded() => _expanded = !_expanded;

        internal bool ContainsPointer {
            get {
                if (_root == null || _root.isDisposed || !_root.onStage || !_root.visible) return false;
                if (Targeting.Contains(_root, Stage.inst.touchPosition)) return true;
                GObject? target = GRoot.inst.touchTarget;
                if (target == null) return false;
                for (GObject? node = target; node != null; node = node.parent)
                    if (ReferenceEquals(node, _root)) return true;
                return false;
            }
        }

        internal bool IsPointerOnControl {
            get {
                if (!ContainsPointer) return false;
                GObject? target = GRoot.inst.touchTarget;
                if (target == null) return false;
                for (GObject? node = target; node != null; node = node.parent) {
                    if (ReferenceEquals(node, _header) || ReferenceEquals(node, _confirmButton)) return true;
                    foreach (var entry in _entries.Values)
                        if (ReferenceEquals(node, entry.Tile) || ReferenceEquals(node, entry.Visual) ||
                            ReferenceEquals(node, entry.HitArea)) return true;
                    if (ReferenceEquals(node, _root)) break;
                }
                return false;
            }
        }

        internal GObject? GetAnchor(int cardId) {
            return _entries.TryGetValue(cardId, out var entry) && entry.Tile != null && !entry.Tile.isDisposed
                ? entry.Tile : null;
        }

        internal void Tick(NativeContext native, bool visible,
            Func<UIHandCard_Button_Card, bool> canUse,
            UIHandCard_Button_Card? selected, bool canConfirm, bool aiming) {
            if (native?.View == null || native.Cards == null) {
                Clear(); return;
            }
            try {
                string signature = MakeSignature(native.Cards);
                if (_root == null || _root.isDisposed || _owner != GRoot.inst || !_root.onStage) {
                    // Some game windows temporarily detach/recreate UI layers. Rebuild the
                    // panel without losing the player's expanded/collapsed preference.
                    bool wasExpanded = _expanded;
                    Clear(preserveExpanded: true);
                    if (!TryBuild()) return;
                    _expanded = wasExpanded;
                    signature = string.Empty;
                }
                if (signature != _signature) Rebuild(native);
                if (_root == null || _owner == null || _body == null || _header == null) return;
                _root.visible = visible;
                if (visible) _tooltip.Tick();
                else {
                    _tooltip.Hide();
                    foreach (var entry in _entries.Values) HideEntryInfo(entry);
                }

                if (Time.frameCount - _lastEnabledRefresh >= 8) {
                    foreach (var entry in _entries.Values) {
                        entry.Enabled = canUse(entry.Item);
                        entry.Visual.grayed = !entry.Enabled;
                        entry.Visual.alpha = entry.Enabled ? 1f : .58f;
                    }
                    _lastEnabledRefresh = Time.frameCount;
                }

                int selectedGuid = selected?.CardData?.Guid ?? 0;
                foreach (var entry in _entries.Values) {
                    bool active = selectedGuid != 0 && entry.Item.CardData != null && entry.Item.CardData.Guid == selectedGuid;
                    entry.Frame.visible = active;
                }

                if (_confirmText != null) {
                    _confirmText.text = canConfirm ? Lang.Get("panel_confirm") : aiming ? Lang.Get("panel_aim") : Lang.Get("panel_select_card");
                }
                if (_confirmFrame != null) {
                    _confirmFrame.DrawRect(148f, 38f, 2, Border, canConfirm ? EnabledFill : DisabledFill);
                }
                if (_confirmButton != null) _confirmButton.touchable = canConfirm;

                Layout(native.View.com_Skill?.btn_Skill);
            } catch (Exception) {
                Clear(preserveExpanded: true);
                throw;
            }
        }

        private static string MakeSignature(List<UIHandCard_Button_Card> cards) {
            var sb = new StringBuilder(cards.Count * 20);
            sb.Append(Lang.Code).Append(':');
            foreach (var item in cards) {
                if (item == null || item.isDisposed || item.IsRelease || item.CardData == null) continue;
                var config = item._config;
                sb.Append(item.CardData.Guid).Append(':').Append(config.Id).Append(':')
                    .Append((int)config.CardType).Append(':').Append((int)config.CardTargetType).Append(':')
                    .Append(config.IsContainSelf ? '1' : '0')
                    .Append(config.IsContainPlayer ? '1' : '0')
                    .Append(config.IsContainMonster ? '1' : '0')
                    .Append(config.IsFriendly ? '1' : '0')
                    .Append(config.IsHostile ? '1' : '0').Append(';');
            }
            return sb.ToString();
        }

        private static bool TryGetCategory(CardInfoConfigure config, out CardCategory category) {
            category = CardCategory.PlayerSelf;

            // Exclude battle cards first. Other self-target cards can still be
            // classified by CardTargetType; targeted and land effects use Effect.
            if (config.CardType == CardType.None || config.CardType == CardType.Attack ||
                config.CardType == CardType.Defend || config.CardType == CardType.Counter) return false;
            if (config.CardType == CardType.Build) {
                category = CardCategory.Building;
                return true;
            }
            if (config.CardTargetType == CardTargetType.Self) {
                category = CardCategory.PlayerSelf;
                return true;
            }
            if (config.CardType != CardType.Effect) return false;

            switch (config.CardTargetType) {
                case CardTargetType.Land:
                    category = CardCategory.Land;
                    return true;

                case CardTargetType.Target: {
                    bool containsPlayer = config.IsContainPlayer;
                    bool containsMonster = config.IsContainMonster;
                    if (containsPlayer && containsMonster) {
                        category = CardCategory.PlayerAndMonster;
                        return true;
                    }
                    if (containsMonster) {
                        category = CardCategory.Monster;
                        return true;
                    }
                    if (!containsPlayer) return false;

                    bool containsSelf = config.IsContainSelf;
                    bool containsTeammate = config.IsFriendly;
                    bool containsEnemy = config.IsHostile;
                    if (containsSelf && containsTeammate && !containsEnemy) {
                        category = CardCategory.PlayerSelfAndTeammate;
                        return true;
                    }
                    if (!containsSelf && containsTeammate && !containsEnemy) {
                        category = CardCategory.PlayerTeammate;
                        return true;
                    }
                    if (!containsSelf && !containsTeammate && containsEnemy) {
                        category = CardCategory.PlayerEnemy;
                        return true;
                    }
                    // Keep unusual combinations visible without mislabelling them
                    // as self-only, teammate-only or enemy-only cards.
                    if (containsSelf || containsTeammate || containsEnemy) {
                        category = CardCategory.PlayerOther;
                        return true;
                    }
                    return false;
                }

                default:
                    return false;
            }
        }

        private bool TryBuild() {
            _owner = GRoot.inst;
            if (_owner == null || _owner.width < 80f || _owner.height < 100f) return false;
            var root = new GComponent { name = "DirectTargetCast.QuickCardPanel", touchable = true, opaque = false };
            root.sortingOrder = 32750;
            root.SetSize(HeaderWidth, HeaderHeight);
            _owner.AddChild(root);
            _root = root;

            var header = new GComponent { name = "DirectTargetCast.QuickCardHeader", touchable = true, opaque = true };
            header.SetSize(HeaderWidth, HeaderHeight);
            _headerBackground = AddRect(header, HeaderWidth, HeaderHeight, 2, HeaderFill);
            _heading = AddText(header, Lang.Get("panel_title") + "  ▾", 30, 18f, 0f, HeaderWidth - 34f, HeaderHeight,
                PrimaryText, bold: true);
            header.onClick.Set((EventCallback0)(() => _expanded = !_expanded));
            root.AddChild(header);
            _header = header;

            var body = new GComponent { name = "DirectTargetCast.QuickCardBody", touchable = true, opaque = true };
            body.SetSize(PanelWidth, 80f);
            body.visible = false;
            root.AddChild(body);
            _body = body;
            return true;
        }

        private void Rebuild(NativeContext native) {
            if (_body == null || _body.isDisposed) return;
            foreach (var oldEntry in _entries.Values) HideEntryInfo(oldEntry);
            while (_body.numChildren > 0) _body.RemoveChildAt(_body.numChildren - 1, true);
            _entries.Clear();

            var logic = native.Logic;
            if (logic == null) return;
            var grouped = new Dictionary<int, Group>();
            foreach (var item in native.Cards!) {
                if (item == null || item.isDisposed || item.IsRelease || item.CardData == null) continue;
                var config = item._config;
                if (config == null || !TryGetCategory(config, out var category)) continue;

                int key = (int)category;
                if (!grouped.TryGetValue(key, out var group)) {
                    group = new Group { Category = category };
                    grouped.Add(key, group);
                }
                Entry? existing = null;
                foreach (var entry in group.Entries) if (entry.CardId == config.Id) { existing = entry; break; }
                if (existing != null) existing.Count++;
                else {
                    logic.card.cardActions.TryGetValue(config.Id, out var cardAction);
                    group.Entries.Add(new Entry {
                        Item = item, CardId = config.Id, Count = 1, Action = cardAction,
                        Name = config.NameID.GetLocal(UIStringType.Card) ?? config.Id.ToString()
                    });
                }
            }

            var groups = new List<Group>(grouped.Values);
            foreach (var group in groups) {
                group.Entries.Sort((a, b) => {
                    int aNum = a.Item._config.CardNumb;
                    int bNum = b.Item._config.CardNumb;
                    int compare = aNum.CompareTo(bNum);
                    return compare != 0 ? compare : a.CardId.CompareTo(b.CardId);
                });
                int rows = Mathf.Max(1, Mathf.CeilToInt(group.Entries.Count / (float)CardsPerGroupRow));
                group.Height = 31f + rows * TileHeight + 8f;
            }

            const float groupWidth = (PanelWidth - 38f) * .5f;
            const float groupGap = 10f;
            float y = 12f;
            for (int i = 0; i < groups.Count; i += 2) {
                var left = groups[i];
                var right = i + 1 < groups.Count ? groups[i + 1] : null;
                BuildGroup(_body, left, 12f, y, groupWidth, logic);
                if (right != null) BuildGroup(_body, right, 12f + groupWidth + groupGap, y, groupWidth, logic);
                y += Mathf.Max(left.Height, right?.Height ?? 0f) + 8f;
            }

            float confirmY = y + 2f;
            _bodyHeight = confirmY + 50f;
            _body.SetSize(PanelWidth, _bodyHeight);
            var background = new GGraph { touchable = false };
            background.SetSize(PanelWidth, _bodyHeight);
            background.DrawRect(PanelWidth, _bodyHeight, 2, Border, BodyFill);
            _body.AddChildAt(background, 0);

            _confirmButton = new GComponent { name = "DirectTargetCast.QuickCardConfirm", touchable = false, opaque = true };
            _confirmButton.SetSize(148f, 38f);
            _confirmFrame = new GGraph { touchable = false };
            _confirmFrame.SetSize(148f, 38f);
            _confirmFrame.DrawRect(148f, 38f, 2, Border, DisabledFill);
            _confirmButton.AddChild(_confirmFrame);
            _confirmText = AddText(_confirmButton, Lang.Get("panel_select_card"), 20, 4f, 0f, 140f, 38f,
                PrimaryText, center: true, bold: true);
            _confirmButton.SetXY(PanelWidth - 164f, confirmY);
            _confirmButton.onClick.Set((EventCallback0)(() => OnConfirm?.Invoke()));
            _body.AddChild(_confirmButton);

            _signature = MakeSignature(native.Cards!);
            _lastEnabledRefresh = -1000;
        }

        private void BuildGroup(GComponent parent, Group group, float x, float y, float width, GameLogicManager logic) {
            var section = new GComponent { name = "DirectTargetCast.CardGroup." + group.Category, touchable = true, opaque = false };
            section.SetSize(width, group.Height);
            section.SetXY(x, y);
            var bg = new GGraph { touchable = false };
            bg.SetSize(width, group.Height);
            bg.DrawRect(width, group.Height, 1, new Color(.43f, .48f, .56f, .66f), GroupFill);
            section.AddChild(bg);
            AddText(section, CategoryName(group.Category), 20, 10f, 2f, width - 18f, 25f,
                SecondaryText, bold: true);

            for (int i = 0; i < group.Entries.Count; i++) {
                var entry = group.Entries[i];
                int row = i / CardsPerGroupRow;
                int column = i % CardsPerGroupRow;
                float tileX = 9f + column * (TileWidth + 5f);
                float tileY = 29f + row * TileHeight;
                BuildEntry(section, entry, tileX, tileY, logic);
                _entries[entry.CardId] = entry;
            }
            parent.AddChild(section);
        }

        private void BuildEntry(GComponent parent, Entry entry, float x, float y, GameLogicManager logic) {
            var tile = new GComponent { name = "DirectTargetCast.Card." + entry.CardId, touchable = true, opaque = false };
            tile.SetSize(TileWidth, TileHeight);
            tile.SetXY(x, y);
            var card = UICom_Card.CreateInstance();
            if (card == null) throw new InvalidOperationException(Lang.Get("error_card_thumbnail_create"));
            card.name = "DirectTargetCast.CardImage." + entry.CardId;
            card.touchable = false;
            card.tooltips = string.Empty;
            SetTouchableTree(card, false);

            var config = entry.Item._config;
            var action = logic.card.cardActions.TryGetValue(config.Id, out var found) ? found : null;
            long playerId = logic.battle.GetSelfPlayerData()?.player?.Id ?? 0L;
            string description = action != null ? action.CardDescription(playerId, entry.Item.CardData) :
                config.DescId == 0 ? string.Empty : config.DescId.GetLocal(UIStringType.Card);
            string cardIndex = config.CardNumb == 0 ? string.Empty : config.CardNumb.GetLocal(UIStringType.Card);
            string comment = config.CommentId == 0 ? string.Empty : config.CommentId.GetLocal(UIStringType.Card);
            int cost = action != null ? action.GetCostValue(playerId, entry.Item.CardData) : config.Cost;
            CardView view = config.GetBattlePlayerCardView(playerId);
            try {
                CommonUIManager.RendererCardInRoom(playerId, card, view, entry.Name, description,
                    cardIndex, comment, cost, config.CardType, config.CardTargetType);
            } catch (Exception) {
                // Keep the selection list usable even if one card's artwork cannot be rendered.
            }
            // RendererCardInRoom may refresh child widgets; make sure none of them can
            // steal the click or display a competing tooltip above our hit surface.
            SetTouchableTree(card, false);

            float sourceWidth = Mathf.Max(1f, card.width);
            float sourceHeight = Mathf.Max(1f, card.height);
            float scale = Mathf.Min(CardWidth / sourceWidth, CardHeight / sourceHeight);
            float renderedWidth = sourceWidth * scale;
            float renderedHeight = sourceHeight * scale;
            card.SetScale(scale, scale);
            // SetScale does not change GObject.width/height. Position with the rendered
            // dimensions so the thumbnail stays centered instead of drifting left.
            card.SetXY((TileWidth - renderedWidth) * .5f,
                2f + (CardHeight - renderedHeight) * .5f, true);
            tile.AddChild(card);

            var countBg = new GGraph { touchable = false };
            countBg.SetSize(30f, 20f);
            countBg.SetXY(1f, TileHeight - 21f);
            countBg.DrawRect(30f, 20f, 1, Border, new Color(.025f, .03f, .045f, .94f));
            tile.AddChild(countBg);
            AddText(tile, entry.Count > 1 ? entry.Count.ToString() : "1", 16,
                2f, TileHeight - 21f, 28f, 20f, PrimaryText, center: true, bold: true);

            var frame = new GGraph { touchable = false };
            frame.SetSize(TileWidth, TileHeight);
            frame.DrawRect(TileWidth, TileHeight, 3, Border, Color.clear);
            frame.visible = false;
            tile.AddChild(frame);

            // The rendered UICom_Card contains its own children, so a click listener on
            // the parent tile is not guaranteed to receive the event. A transparent hit
            // surface on top owns both click selection and the built-in FairyGUI tooltip.
            var hitArea = new GGraph {
                name = "DirectTargetCast.CardHitArea." + entry.CardId,
                touchable = true,
                tooltips = string.Empty
            };
            hitArea.SetSize(TileWidth, TileHeight);
            hitArea.DrawRect(TileWidth, TileHeight, 1, Color.clear, new Color(1f, 1f, 1f, .002f));
            hitArea.onClick.Set((EventCallback0)(() => {
                if (entry.Enabled) OnSelect?.Invoke(entry.Item);
            }));
            hitArea.onRollOver.Add((EventCallback0)(() => {
                _tooltip.Show(entry.Name);
                try {
                    if (entry.Action is IShowHandCardInfo info) {
                        info.ShowCardInfo(card);
                        entry.InfoVisible = true;
                    }
                } catch (Exception) { entry.InfoVisible = false; }
            }));
            hitArea.onRollOut.Add((EventCallback0)(() => {
                _tooltip.Hide();
                HideEntryInfo(entry);
            }));
            tile.AddChild(hitArea);

            entry.Visual = card;
            entry.Tile = tile;
            entry.Frame = frame;
            entry.HitArea = hitArea;
            entry.Enabled = false;
            parent.AddChild(tile);
        }

        private static void HideEntryInfo(Entry entry) {
            if (!entry.InfoVisible) return;
            entry.InfoVisible = false;
            try { (entry.Action as IShowHandCardInfo)?.HideCardInfo(); } catch (Exception) { }
        }

        private static void SetTouchableTree(GObject item, bool touchable) {
            if (item == null || item.isDisposed) return;
            item.touchable = touchable;
            if (!touchable) item.tooltips = string.Empty;
            if (item is GComponent component) {
                for (int i = 0; i < component.numChildren; i++)
                    SetTouchableTree(component.GetChildAt(i), touchable);
            }
        }

        private void Layout(UIHandCard_Button_Skill? skillButton) {
            if (_root == null || _owner == null || _header == null || _body == null) return;
            float width = _expanded ? PanelWidth : HeaderWidth;
            float height = _expanded ? _bodyHeight + HeaderHeight : HeaderHeight;
            _root.SetSize(width, height);
            _body.visible = _expanded;
            _body.SetXY(0f, 0f);
            float headerWidth = _expanded ? PanelWidth : HeaderWidth;
            _header.SetSize(headerWidth, HeaderHeight);
            _header.SetXY(0f, _expanded ? _bodyHeight : 0f);
            if (_headerBackground != null) {
                _headerBackground.SetSize(headerWidth, HeaderHeight);
                _headerBackground.DrawRect(headerWidth, HeaderHeight, 2, Border, HeaderFill);
            }
            if (_heading != null) {
                _heading.text = _expanded ? Lang.Get("panel_title") + "  ▴" : Lang.Get("panel_title") + "  ▾";
                _heading.SetSize(_expanded ? PanelWidth - 34f : HeaderWidth - 34f, HeaderHeight);
            }
            float scale = Mathf.Min(1f, Mathf.Min((_owner.width - 12f) / Mathf.Max(1f, width),
                (_owner.height - 12f) / Mathf.Max(1f, height)));
            scale = Mathf.Max(.5f, scale);
            _root.SetScale(scale, scale);

            Vector2 anchor;
            if (skillButton != null && !skillButton.isDisposed && skillButton.onStage)
                anchor = _owner.GlobalToLocal(skillButton.LocalToGlobal(new Vector2(skillButton.width * .5f, 0f)));
            else anchor = new Vector2(_owner.width * .75f, _owner.height * .72f);
            float x = Mathf.Clamp(anchor.x - width * scale * .5f, 6f, Mathf.Max(6f, _owner.width - width * scale - 6f));
            float y = Mathf.Clamp(anchor.y - height * scale - 12f, 6f, Mathf.Max(6f, _owner.height - height * scale - 6f));
            _root.SetXY(x, y);
            _root.sortingOrder = 32750;
        }

        private static string CategoryName(CardCategory category) {
            switch (category) {
                case CardCategory.PlayerSelf: return Lang.Get("category_player_self");
                case CardCategory.PlayerTeammate: return Lang.Get("category_player_teammate");
                case CardCategory.PlayerSelfAndTeammate: return Lang.Get("category_player_self_or_teammate");
                case CardCategory.PlayerEnemy: return Lang.Get("category_player_enemy");
                case CardCategory.PlayerOther: return Lang.Get("category_player_other");
                case CardCategory.Monster: return Lang.Get("category_monster");
                case CardCategory.PlayerAndMonster: return Lang.Get("category_player_or_monster");
                case CardCategory.Land: return Lang.Get("category_land");
                case CardCategory.Building: return Lang.Get("category_building");
                default: return Lang.Get("category_other");
            }
        }

        private static GGraph AddRect(GComponent parent, float width, float height, int line, Color fill) {
            var frame = new GGraph { touchable = false };
            frame.SetSize(width, height);
            frame.DrawRect(width, height, line, Border, fill);
            parent.AddChild(frame);
            return frame;
        }

        private static GTextField AddText(GComponent parent, string text, int size,
            float x, float y, float width, float height, Color color, bool center = false, bool bold = false) {
            var field = new GTextField {
                text = text, touchable = false, autoSize = AutoSizeType.Shrink, singleLine = true,
                color = color, align = center ? AlignType.Center : AlignType.Left,
                verticalAlign = VertAlignType.Middle
            };
            TextFormat format = field.textFormat;
            format.size = size;
            format.bold = bold;
            field.textFormat = format;
            field.SetSize(width, height);
            field.SetXY(x, y);
            parent.AddChild(field);
            return field;
        }

        internal void Clear(bool preserveExpanded = false) {
            var root = _root;
            _root = null; _header = null; _headerBackground = null; _body = null; _heading = null;
            _confirmText = null; _confirmFrame = null; _confirmButton = null; _owner = null;
            _tooltip.Hide();
            foreach (var entry in _entries.Values) HideEntryInfo(entry);
            _entries.Clear(); _signature = string.Empty; _bodyHeight = 0f;
            if (!preserveExpanded) _expanded = false;
            _lastEnabledRefresh = -1000;
            if (root != null && !root.isDisposed) {
                root.RemoveFromParent();
                root.Dispose();
            }
        }

        public void Dispose() {
            Clear();
            _tooltip.Dispose();
        }
    }
}
