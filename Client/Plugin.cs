using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;

namespace HideoutShoppingList
{
    public enum ViewMode { ByItem, ByStation }
    public enum BadgeCorner { BottomLeft, TopLeft, TopRight, BottomRight }

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.kentonftw.hideoutshoppinglist";
        public const string PluginName = "Hideout Shopping List";
        public const string PluginVersion = "1.0.3";
        private const string Route = "/hideoutshoppinglist/get";

        // Roubles, dollars, euros. GP coins are lootable, so they stay in the list.
        private static readonly HashSet<string> MoneyTpls = new HashSet<string>
        {
            "5449016a4bdc2d6f028b456f", "5696686a4bdc2da3298b456a", "569668774bdc2da2298b4568"
        };

        private static readonly Regex TagPattern = new Regex("<[^<>]*>", RegexOptions.Compiled);

        internal static ManualLogSource Log;

        // ---- Config ----
        private ConfigEntry<KeyboardShortcut> _toggleKey, _refreshKey, _scrollUpKey, _scrollDownKey;
        private ConfigEntry<float> _scrollSpeed;
        private ConfigEntry<bool> _onlyInRaid;
        private ConfigEntry<ViewMode> _viewMode;
        private ConfigEntry<bool> _hideMoney, _hideCompleted, _includeLocked, _showStationsUnderItems, _keepNameColors;
        private ConfigEntry<bool> _countCarried;
        private ConfigEntry<bool> _markItems, _markGroundLoot;
        private ConfigEntry<Color> _markColor, _markFilledColor;
        private ConfigEntry<bool> _markFilled;
        private ConfigEntry<BadgeCorner> _badgeCorner;
        private ConfigEntry<int> _badgeSize;
        private ConfigEntry<float> _x, _y, _width, _maxHeight;
        private ConfigEntry<int> _fontSize;
        private ConfigEntry<float> _backgroundAlpha;

        // ---- State ----
        private bool _visible;
        private bool _wasInRaid;
        private Task<string> _pending;
        private ShoppingListResponse _data;
        private string _status = "Press the toggle key to load.";
        private Vector2 _scroll;
        private float _scrollMax;
        private float _measuredListHeight, _measuredHeaderHeight;
        private float _scrollHeldSince;

        // What you're carrying (in raid), by template id
        private readonly Dictionary<string, int> _carriedAll = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _carriedFir = new Dictionary<string, int>();
        private float _nextCarriedScan;

        // Computed view
        private List<Row> _rows = new List<Row>();                 // merged by item
        private Dictionary<string, List<Row>> _rowsByTpl = new Dictionary<string, List<Row>>();
        private List<string> _lines = new List<string>();
        private string _header = "Hideout shopping list";
        private bool _dirty = true;

        // Item marks
        // Badges live on the game's own item views (like checkmark mods), so they scroll with them for free.
        internal static Plugin Instance;
        private const string BadgeName = "HideoutShoppingList_Badge";
        private readonly HashSet<ItemView> _trackedViews = new HashSet<ItemView>();
        private readonly Dictionary<ItemView, Badge> _badges = new Dictionary<ItemView, Badge>();
        private bool _badgesDirty;
        private int _badgeStyleVersion;
        private float _nextBadgeRefresh;
        private Sprite _badgeSprite;
        private Row _hoverRow;
        private static bool _loggedBadgeError;
        private string _groundText;

        // Styles
        private GUIStyle _textStyle, _headerStyle, _boxStyle, _tipStyle, _groundStyle;
        private int _styleFontSize = -1;
        private float _styleAlpha = -1;
        private Color _styleMarkColor;
        private Texture2D _bg, _tipBg;

        private void Awake()
        {
            Log = Logger;

            _toggleKey = Config.Bind("1. General", "Toggle key", new KeyboardShortcut(KeyCode.F9),
                "Shows or hides the shopping list.");
            _refreshKey = Config.Bind("1. General", "Refresh key", new KeyboardShortcut(KeyCode.F10),
                "Reloads the list from the server (useful after handing items in at a station).");
            _scrollUpKey = Config.Bind("1. General", "Scroll up key", new KeyboardShortcut(KeyCode.UpArrow),
                "Scrolls the list up while it's open, no cursor needed. Hold to keep scrolling.");
            _scrollDownKey = Config.Bind("1. General", "Scroll down key", new KeyboardShortcut(KeyCode.DownArrow),
                "Scrolls the list down while it's open, no cursor needed. Hold to keep scrolling.");
            _scrollSpeed = Config.Bind("1. General", "Scroll speed", 12f,
                new ConfigDescription("How many lines per second the scroll keys move the list.", new AcceptableValueRange<float>(2f, 40f)));
            _onlyInRaid = Config.Bind("1. General", "Only in raid", true,
                "Only allow the list panel to be shown during a raid.");
            _viewMode = Config.Bind("1. General", "View", ViewMode.ByItem,
                "ByItem: one line per item with the total still missing. ByStation: grouped by hideout station.");

            _hideMoney = Config.Bind("2. Filter", "Hide money", true,
                "Hide roubles, dollars and euros (you don't loot those for the hideout).");
            _hideCompleted = Config.Bind("2. Filter", "Hide items you already have", true,
                "Hide items where you already have enough.");
            _includeLocked = Config.Bind("2. Filter", "Include locked stations", false,
                "Also include stations whose next level still needs another station, trader level or skill. They're marked (locked).");
            _showStationsUnderItems = Config.Bind("2. Filter", "Show station names", true,
                "In ByItem view, list which stations need each item.");
            _keepNameColors = Config.Bind("2. Filter", "Keep item name colors", true,
                "Show item names with the colors and stars other mods add to them. Turn off for plain names.");
            _countCarried = Config.Bind("2. Filter", "Count carried items", true,
                "In raid, add items in your backpack, rig, pockets and secure container to your stash count.");

            _markItems = Config.Bind("4. Loot marks", "Mark needed items", true,
                "Put a badge on needed items in containers, bodies and your inventory. Hover the badge for details. Unsearched items are never marked.");
            _markGroundLoot = Config.Bind("4. Loot marks", "Show needed loot you look at", true,
                "When you look at a loose item on the ground that's on the list, show a note under the crosshair.");
            _markColor = Config.Bind("4. Loot marks", "Badge color", new Color(1f, 0.6f, 0.1f, 1f),
                "Badge color for items you still need more of.");
            _markFilled = Config.Bind("4. Loot marks", "Keep badge when you have enough", false,
                "Keep the badge on hideout items after you have enough of them (shown in the second color), like checkmark mods do. Off: the badge disappears once you have enough.");
            _markFilledColor = Config.Bind("4. Loot marks", "Badge color when you have enough", new Color(0.35f, 0.85f, 0.35f, 1f),
                "Badge color for hideout items you already have enough of.");
            _badgeCorner = Config.Bind("4. Loot marks", "Badge corner", BadgeCorner.BottomLeft,
                "Which corner of the item the badge goes in.");
            _badgeSize = Config.Bind("4. Loot marks", "Badge size", 12,
                new ConfigDescription("Badge size in pixels.", new AcceptableValueRange<int>(8, 24)));

            _x = Config.Bind("3. Layout", "X", 20f, "Distance from the left edge of the screen.");
            _y = Config.Bind("3. Layout", "Y", 120f, "Distance from the top of the screen.");
            _width = Config.Bind("3. Layout", "Width", 430f, "Panel width.");
            _maxHeight = Config.Bind("3. Layout", "Max height", 600f, "Panel height limit; longer lists scroll.");
            _fontSize = Config.Bind("3. Layout", "Font size", 14,
                new ConfigDescription("", new AcceptableValueRange<int>(8, 32)));
            _backgroundAlpha = Config.Bind("3. Layout", "Background opacity", 0.8f,
                new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f)));

            Config.SettingChanged += (_, __) => { _dirty = true; _badgeStyleVersion++; };

            Instance = this;
            try
            {
                var target = AccessTools.Method(typeof(ItemView), nameof(ItemView.NewItemView));
                var postfix = new HarmonyMethod(AccessTools.Method(typeof(Plugin), nameof(NewItemViewPostfix)));
                new Harmony(PluginGuid).Patch(target, postfix: postfix);
            }
            catch (Exception ex)
            {
                Log.LogError("Couldn't hook item views, so loot badges are off: " + ex);
            }
            Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
        }

        // =====================================================================
        //  Update
        // =====================================================================

        private static Player GetPlayer()
        {
            try
            {
                return Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
            }
            catch
            {
                return null;
            }
        }

        private void Update()
        {
            Player player = GetPlayer();
            bool inRaid = player != null;

            // Load once when a raid starts, so it's ready when you need it.
            if (inRaid && !_wasInRaid)
            {
                ClearCarried();
                RequestList();
            }
            if (!inRaid && _wasInRaid)
            {
                ClearCarried();
                if (_onlyInRaid.Value) _visible = false;
            }
            _wasInRaid = inRaid;

            if (_toggleKey.Value.IsDown() && (inRaid || !_onlyInRaid.Value))
            {
                _visible = !_visible;
                if (_visible && (_data == null || !inRaid)) RequestList();
            }
            if (_refreshKey.Value.IsDown()) RequestList();
            if (_visible) ScrollWithKeys();

            CollectResponse();

            if (inRaid && _countCarried.Value && Time.time >= _nextCarriedScan)
            {
                _nextCarriedScan = Time.time + 1f;
                ScanCarried(player);
            }

            if (_dirty) Recompute();

            UpdateGroundLoot(player);
            // Re-check badges when the list changes, and every half second to catch items you've just searched.
            if (_badgesDirty || Time.unscaledTime >= _nextBadgeRefresh)
            {
                _badgesDirty = false;
                _nextBadgeRefresh = Time.unscaledTime + 0.5f;
                RefreshBadges();
            }
            UpdateHover();
        }

        private void RequestList()
        {
            if (_pending != null) return;
            if (_data == null) { _status = "Loading..."; _dirty = true; }
            try
            {
                _pending = RequestHandler.PostJsonAsync(Route, "{}");
            }
            catch (Exception ex)
            {
                _status = "Couldn't reach the SPT server.";
                _dirty = true;
                Log.LogError("Request failed: " + ex);
            }
        }

        private void CollectResponse()
        {
            if (_pending == null || !_pending.IsCompleted) return;
            try
            {
                if (_pending.IsFaulted) throw _pending.Exception?.GetBaseException() ?? new Exception("Request failed");
                var parsed = JsonConvert.DeserializeObject<ShoppingListResponse>(_pending.Result);
                if (parsed == null) throw new Exception("Empty response from server");
                if (!string.IsNullOrEmpty(parsed.Error))
                {
                    _status = "Server error, see BepInEx\\LogOutput.log.";
                    Log.LogError("Server returned an error: " + parsed.Error);
                }
                else
                {
                    _data = parsed;
                    _status = null;
                    _dirty = true;
                }
            }
            catch (Exception ex)
            {
                _status = "Couldn't load the list. Is the server mod installed?";
                Log.LogError("Failed to load shopping list: " + ex);
            }
            _pending = null;
            _dirty = true;
        }

        // ---------------- Carried items ----------------

        private void ClearCarried()
        {
            if (_carriedAll.Count == 0 && _carriedFir.Count == 0) return;
            _carriedAll.Clear();
            _carriedFir.Clear();
            _dirty = true;
        }

        private void ScanCarried(Player player)
        {
            try
            {
                var all = new Dictionary<string, int>();
                var fir = new Dictionary<string, int>();
                foreach (Item item in player.Inventory.GetPlayerItems(EPlayerItems.Equipment))
                {
                    if (item == null) continue;
                    string tpl = item.StringTemplateId;
                    if (string.IsNullOrEmpty(tpl)) continue;
                    int n = Math.Max(1, item.StackObjectsCount);
                    all[tpl] = (all.TryGetValue(tpl, out int a) ? a : 0) + n;
                    if (IsFir(item)) fir[tpl] = (fir.TryGetValue(tpl, out int f) ? f : 0) + n;
                }
                if (!SameCounts(all, _carriedAll) || !SameCounts(fir, _carriedFir))
                {
                    _carriedAll.Clear(); foreach (var kv in all) _carriedAll[kv.Key] = kv.Value;
                    _carriedFir.Clear(); foreach (var kv in fir) _carriedFir[kv.Key] = kv.Value;
                    _dirty = true;
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning("Couldn't count carried items: " + ex.Message);
                _nextCarriedScan = Time.time + 10f;
            }
        }

        private static bool IsFir(Item item) => item.SpawnedInSession || item.MarkedAsSpawnedInSession;

        private static bool SameCounts(Dictionary<string, int> a, Dictionary<string, int> b)
            => a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out int v) && v == kv.Value);

        private int Carried(string tpl, bool fir)
        {
            if (!_countCarried.Value) return 0;
            var d = fir ? _carriedFir : _carriedAll;
            return d.TryGetValue(tpl, out int n) ? n : 0;
        }

        // ---------------- Build the list ----------------

        private void Recompute()
        {
            _dirty = false;
            _badgesDirty = true;
            _rows = new List<Row>();
            _rowsByTpl = new Dictionary<string, List<Row>>();
            _lines = new List<string>();

            if (_data == null)
            {
                _header = "Hideout shopping list";
                _lines.Add(_status ?? "Loading...");
                return;
            }

            var stations = _data.Stations.Where(s => _includeLocked.Value || s.LockedBy.Count == 0).ToList();

            // Merge the same item across stations; your stash count is shared, so compare it to the total.
            var merged = new Dictionary<string, Row>();
            foreach (var s in stations)
            {
                foreach (var i in s.Items)
                {
                    if (_hideMoney.Value && MoneyTpls.Contains(i.Tpl)) continue;
                    string key = i.Tpl + (i.Fir ? "|fir" : "");
                    if (!merged.TryGetValue(key, out var row))
                    {
                        merged[key] = row = new Row
                        {
                            Tpl = i.Tpl, Name = i.Name, Fir = i.Fir, Tool = i.Tool,
                            Have = i.Have + Carried(i.Tpl, i.Fir)
                        };
                    }
                    row.Need += i.Count;
                    row.Stations.Add(s.LockedBy.Count > 0 ? $"{s.Name} {s.Level} (locked)" : $"{s.Name} {s.Level}");
                }
            }
            _rows = merged.Values
                .OrderByDescending(r => r.Need - r.Have)
                .ThenBy(r => Plain(r.Name))
                .ToList();
            foreach (var r in _rows)
            {
                if (!_rowsByTpl.TryGetValue(r.Tpl, out var list)) _rowsByTpl[r.Tpl] = list = new List<Row>();
                list.Add(r);
            }

            if (_viewMode.Value == ViewMode.ByStation)
            {
                int stationCount = 0;
                foreach (var s in stations)
                {
                    var items = s.Items
                        .Where(i => !(_hideMoney.Value && MoneyTpls.Contains(i.Tpl)))
                        .Select(i => new { i, have = i.Have + Carried(i.Tpl, i.Fir) })
                        .Where(x => !_hideCompleted.Value || x.have < x.i.Count)
                        .ToList();
                    if (items.Count == 0) continue;
                    stationCount++;
                    string locked = s.LockedBy.Count > 0
                        ? $" <color=#888888>(locked: {Esc(string.Join(", ", s.LockedBy))})</color>"
                        : "";
                    _lines.Add($"<b>{Esc(s.Name)} (level {s.Level})</b>{locked}");
                    foreach (var x in items)
                        _lines.Add("   " + ItemLine(x.i.Name, x.i.Count, x.have, x.i.Fir, x.i.Tool));
                }
                _header = $"<b>Hideout shopping list</b>  <color=#aaaaaa>{stationCount} stations</color>";
            }
            else
            {
                var shown = _rows.Where(r => !_hideCompleted.Value || r.Have < r.Need).ToList();
                foreach (var r in shown)
                {
                    _lines.Add(ItemLine(r.Name, r.Need, r.Have, r.Fir, r.Tool));
                    if (_showStationsUnderItems.Value)
                        _lines.Add($"      <color=#888888><size={Math.Max(8, _fontSize.Value - 2)}>{Esc(string.Join(", ", r.Stations))}</size></color>");
                }
                _header = $"<b>Hideout shopping list</b>  <color=#aaaaaa>{shown.Count} items</color>";
            }

            if (_countCarried.Value && _wasInRaid)
                _header += "  <color=#777777><size=" + Math.Max(8, _fontSize.Value - 3) + ">incl. carried</size></color>";
            if (_lines.Count == 0) _lines.Add("Nothing left to find.");
        }

        /// <summary>The list row this item counts toward, if it's still needed. FIR requirements only take FIR items.</summary>
        private Row NeededRow(Item item) => MatchingRow(item, onlyMissing: true);

        /// <summary>
        /// The list row this item counts toward. FIR requirements only take FIR items.
        /// Prefers a row that still needs more; with onlyMissing false it also returns a row you've already filled.
        /// </summary>
        private Row MatchingRow(Item item, bool onlyMissing)
        {
            if (item == null || _rowsByTpl.Count == 0) return null;
            string tpl = item.StringTemplateId;
            if (tpl == null || !_rowsByTpl.TryGetValue(tpl, out var rows)) return null;
            bool fir = IsFir(item);
            Row filled = null;
            foreach (var r in rows)
            {
                if (r.Fir && !fir) continue;
                if (r.Have < r.Need) return r;
                filled ??= r;
            }
            return onlyMissing ? null : filled;
        }

        // ---------------- Loot badges ----------------

        // Runs right after the game sets up any item icon (grids, slots, containers, bodies, stash).
        private static void NewItemViewPostfix(ItemView __instance)
        {
            try
            {
                if (Instance == null || __instance == null) return;
                Instance._trackedViews.Add(__instance);
                Instance.ApplyBadge(__instance);
            }
            catch (Exception ex)
            {
                if (_loggedBadgeError) return;
                _loggedBadgeError = true;
                Log.LogWarning("Badge error (shown once): " + ex);
            }
        }

        private void RefreshBadges()
        {
            if (_trackedViews.Count == 0) return;
            List<ItemView> dead = null;
            foreach (var view in _trackedViews)
            {
                if (view == null) { (dead ??= new List<ItemView>()).Add(view); continue; }
                if (!view.isActiveAndEnabled) continue;
                try { ApplyBadge(view); }
                catch { /* view is being torn down */ }
            }
            if (dead != null)
                foreach (var v in dead) { _trackedViews.Remove(v); _badges.Remove(v); }
            // Unity-destroyed keys compare equal to null; clear any left in the badge map too.
            if (_badges.Count > _trackedViews.Count * 2 + 50)
                foreach (var k in _badges.Keys.Where(k => k == null).ToList()) _badges.Remove(k);
        }

        private void ApplyBadge(ItemView view)
        {
            Row row = _markItems.Value && view.IsSearched ? MatchingRow(view.Item, onlyMissing: !_markFilled.Value) : null;
            _badges.TryGetValue(view, out Badge badge);

            if (row == null)
            {
                if (badge != null && badge.Go != null) badge.Go.SetActive(false);
                if (badge != null) badge.Row = null;
                return;
            }

            if (badge == null || badge.Go == null)
            {
                badge = CreateBadge(view);
                _badges[view] = badge;
            }

            badge.Row = row;
            bool filled = row.Have >= row.Need;
            // Only touch the UI when something changed, so the canvas isn't rebuilt for nothing.
            if (badge.StyleVersion != _badgeStyleVersion || badge.Filled != filled)
            {
                badge.Image.color = filled ? _markFilledColor.Value : _markColor.Value;
                LayoutBadge(badge.Rect);
                badge.StyleVersion = _badgeStyleVersion;
                badge.Filled = filled;
            }
            if (!badge.Go.activeSelf)
            {
                badge.Go.SetActive(true);
                badge.Go.transform.SetAsLastSibling();
            }
        }

        private Badge CreateBadge(ItemView view)
        {
            // Pooled views keep their badge child between uses; reuse it if it's there.
            Transform existing = view.transform.Find(BadgeName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(BadgeName, typeof(RectTransform));
            if (existing == null) go.transform.SetParent(view.transform, false);
            go.transform.SetAsLastSibling();

            var image = go.GetComponent<UnityEngine.UI.Image>();
            if (image == null) image = go.AddComponent<UnityEngine.UI.Image>();
            image.sprite = BadgeSprite();
            image.raycastTarget = false; // never block clicks or drags
            image.preserveAspect = true;

            var layout = go.GetComponent<UnityEngine.UI.LayoutElement>();
            if (layout == null) layout = go.AddComponent<UnityEngine.UI.LayoutElement>();
            layout.ignoreLayout = true;

            Canvas canvas = view.GetComponentInParent<Canvas>();
            if (canvas != null) canvas = canvas.rootCanvas;
            Camera cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

            return new Badge { Go = go, Rect = (RectTransform)go.transform, Image = image, View = view, Camera = cam, StyleVersion = -1 };
        }

        private void LayoutBadge(RectTransform rt)
        {
            bool right = _badgeCorner.Value == BadgeCorner.TopRight || _badgeCorner.Value == BadgeCorner.BottomRight;
            bool top = _badgeCorner.Value == BadgeCorner.TopLeft || _badgeCorner.Value == BadgeCorner.TopRight;
            var anchor = new Vector2(right ? 1f : 0f, top ? 1f : 0f);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = new Vector2(right ? -2f : 2f, top ? -2f : 2f);
            rt.sizeDelta = new Vector2(_badgeSize.Value, _badgeSize.Value);
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
        }

        // A white rounded square with a black "H"; the Image tints the white part with the badge color.
        private Sprite BadgeSprite()
        {
            if (_badgeSprite != null) return _badgeSprite;
            const int n = 32;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            const int r = 6;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int cx = x < r ? r : x >= n - r ? n - r - 1 : x;
                int cy = y < r ? r : y >= n - r ? n - r - 1 : y;
                float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                byte a = (byte)(Mathf.Clamp01(r + 0.5f - d) * 255);
                bool h = (y >= 7 && y <= 24) && ((x >= 9 && x <= 13) || (x >= 18 && x <= 22) || (y >= 14 && y <= 17 && x >= 9 && x <= 22));
                px[y * n + x] = h ? new Color32(15, 15, 15, 255) : new Color32(255, 255, 255, a);
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            _badgeSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            return _badgeSprite;
        }

        private void UpdateHover()
        {
            _hoverRow = null;
            if (!Cursor.visible || _badges.Count == 0) return;
            Vector2 mouse = Input.mousePosition;
            foreach (var b in _badges.Values)
            {
                if (b.Row == null || b.Go == null || !b.Go.activeInHierarchy || b.View == null) continue;
                if (RectTransformUtility.RectangleContainsScreenPoint(b.View.RectTransform, mouse, b.Camera))
                {
                    _hoverRow = b.Row;
                    return;
                }
            }
        }

        private void UpdateGroundLoot(Player player)
        {
            _groundText = null;
            if (player == null || !_markGroundLoot.Value || _rowsByTpl.Count == 0) return;
            try
            {
                if (player.InteractableObject is LootItem loot)
                {
                    var row = NeededRow(loot.Item);
                    if (row != null)
                        _groundText = $"Hideout: {ItemName(row.Name)}  {Math.Min(row.Have, row.Need)}/{row.Need}"
                                      + (row.Fir ? "  <color=#ffd36b>FIR</color>" : "");
                }
            }
            catch
            {
                // not looking at anything usable
            }
        }

        // =====================================================================
        //  Drawing
        // =====================================================================

        private void OnGUI()
        {
            bool anything = _visible || _hoverRow != null || _groundText != null;
            if (!anything) return;
            EnsureStyles();

            if (_visible) DrawPanel();
            if (_hoverRow != null) DrawTooltip(_hoverRow);
            if (_groundText != null)
            {
                var r = new Rect(0, Screen.height * 0.5f + 40, Screen.width, _fontSize.Value + 12);
                GUI.Label(r, _groundText, _groundStyle);
            }
        }

        // Keyboard scrolling, so the list can be scrolled in raid without opening the inventory for a cursor.
        // A tap moves one line; holding keeps scrolling at the configured speed.
        private void ScrollWithKeys()
        {
            float line = _fontSize.Value + 7;
            float dir = 0f;
            if (_scrollUpKey.Value.IsDown()) _scroll.y -= line;
            if (_scrollDownKey.Value.IsDown()) _scroll.y += line;
            if (_scrollUpKey.Value.IsPressed()) dir -= 1f;
            if (_scrollDownKey.Value.IsPressed()) dir += 1f;
            if (dir != 0f && Time.unscaledTime - _scrollHeldSince > 0.25f)
                _scroll.y += dir * _scrollSpeed.Value * line * Time.unscaledDeltaTime;
            if (dir == 0f) _scrollHeldSince = Time.unscaledTime;
            _scroll.y = Mathf.Clamp(_scroll.y, 0f, _scrollMax);
        }

        private void DrawPanel()
        {
            // Size the panel from what was actually drawn last frame (line heights vary with formatting);
            // fall back to an estimate on the first frame.
            float lineHeight = _fontSize.Value + 7;
            float contentHeight = _measuredListHeight > 0f
                ? _measuredHeaderHeight + _measuredListHeight + 20f
                : lineHeight * (_lines.Count + 1) + 16;
            float height = Mathf.Min(contentHeight, _maxHeight.Value);
            var rect = new Rect(_x.Value, _y.Value, _width.Value, height);

            GUI.Box(rect, GUIContent.none, _boxStyle);
            GUILayout.BeginArea(new Rect(rect.x + 8, rect.y + 6, rect.width - 16, rect.height - 12));
            string header = _header;
            if (_scrollMax > 0f)
                header += $"  <color=#777777><size={Math.Max(8, _fontSize.Value - 3)}>{KeyName(_scrollUpKey.Value)}/{KeyName(_scrollDownKey.Value)} to scroll</size></color>";
            GUILayout.Label(header, _headerStyle);
            bool repaint = Event.current.type == EventType.Repaint;
            if (repaint) _measuredHeaderHeight = GUILayoutUtility.GetLastRect().height;

            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            foreach (string line in _lines)
                GUILayout.Label(line, _textStyle);
            float listBottom = repaint && _lines.Count > 0 ? GUILayoutUtility.GetLastRect().yMax + _textStyle.margin.bottom : 0f;
            GUILayout.EndScrollView();
            if (repaint)
            {
                // Real scroll range = drawn list height minus the visible part of the scroll view.
                float visible = GUILayoutUtility.GetLastRect().height;
                _measuredListHeight = listBottom;
                _scrollMax = Mathf.Max(0f, listBottom - visible);
            }
            GUILayout.EndArea();
        }

        private static string KeyName(KeyboardShortcut k)
        {
            switch (k.MainKey)
            {
                case KeyCode.UpArrow: return "\u2191";
                case KeyCode.DownArrow: return "\u2193";
                default: return k.ToString();
            }
        }

        private void DrawTooltip(Row r)
        {
            string text = $"<b>Hideout</b>  {Math.Min(r.Have, r.Need)}/{r.Need}{(r.Fir ? "  <color=#ffd36b>FIR</color>" : "")}"
                          + (r.Have >= r.Need ? "  <color=#66dd66>have enough</color>" : "") + "\n"
                          + $"<color=#bbbbbb>{Esc(string.Join(", ", r.Stations))}</color>";
            var content = new GUIContent(text);
            float w = Mathf.Min(360f, _tipStyle.CalcSize(content).x + 4);
            float h = _tipStyle.CalcHeight(content, w);
            Vector2 mouse = Event.current.mousePosition;
            // Above-left of the cursor, so it doesn't cover the game's own item tooltip.
            float x = Mathf.Clamp(mouse.x - w - 12, 0, Screen.width - w);
            float y = mouse.y - h - 12;
            if (y < 0) y = mouse.y + 20;
            GUI.Label(new Rect(x, y, w, h), content, _tipStyle);
        }

        private string ItemLine(string name, int need, int have, bool fir, bool tool)
        {
            var sb = new StringBuilder();
            string color = have >= need ? "#66dd66" : have > 0 ? "#ffcc55" : "#ff7766";
            sb.Append($"<color={color}>{Math.Min(have, need)}/{need}</color>  {ItemName(name)}");
            if (fir) sb.Append("  <color=#ffd36b>FIR</color>");
            if (tool) sb.Append("  <color=#88bbff>tool</color>");
            return sb.ToString();
        }

        // Other mods may wrap item names in rich-text tags (e.g. <b><color=#FFD700>Name</color></b>).
        // Keep them so the colors render, or strip them for plain text.
        private string ItemName(string s) => _keepNameColors.Value ? (s ?? "") : Plain(s);

        private static string Plain(string s) => TagPattern.Replace(s ?? "", "");

        private static string Esc(string s) => (s ?? "").Replace("<", "(").Replace(">", ")");

        private void EnsureStyles()
        {
            if (_textStyle != null && _styleFontSize == _fontSize.Value
                && Mathf.Approximately(_styleAlpha, _backgroundAlpha.Value) && _styleMarkColor == _markColor.Value)
                return;
            _styleFontSize = _fontSize.Value;
            _styleAlpha = _backgroundAlpha.Value;
            _styleMarkColor = _markColor.Value;

            _textStyle = new GUIStyle(GUI.skin.label) { fontSize = _styleFontSize, richText = true, wordWrap = false };
            _textStyle.normal.textColor = new Color(0.92f, 0.92f, 0.92f);
            _textStyle.margin = new RectOffset(0, 0, 1, 1);

            _headerStyle = new GUIStyle(_textStyle) { fontSize = _styleFontSize + 2 };
            _headerStyle.normal.textColor = new Color(0.85f, 0.95f, 1f);

            _bg = Solid(_bg, new Color(0.05f, 0.06f, 0.07f, _styleAlpha));
            _boxStyle = new GUIStyle(GUI.skin.box);
            _boxStyle.normal.background = _bg;

            _tipBg = Solid(_tipBg, new Color(0.03f, 0.03f, 0.04f, 0.95f));
            _tipStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = _styleFontSize, richText = true, wordWrap = true,
                padding = new RectOffset(6, 6, 4, 4)
            };
            _tipStyle.normal.background = _tipBg;
            _tipStyle.normal.textColor = new Color(0.95f, 0.95f, 0.95f);

            _groundStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter, fontSize = _styleFontSize + 1, richText = true
            };
            _groundStyle.normal.textColor = _styleMarkColor;
        }

        private static Texture2D Solid(Texture2D tex, Color color)
        {
            if (tex == null) tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        private class Row
        {
            public string Tpl, Name;
            public int Need, Have;
            public bool Fir, Tool;
            public readonly List<string> Stations = new List<string>();
        }

        private class Badge
        {
            public GameObject Go;
            public RectTransform Rect;
            public UnityEngine.UI.Image Image;
            public int StyleVersion;
            public bool Filled;
            public ItemView View;
            public Camera Camera;
            public Row Row;
        }
    }

    // ---- Matches the JSON the server mod sends ----
    public class ShoppingListResponse
    {
        [JsonProperty("error")] public string Error;
        [JsonProperty("stations")] public List<StationEntry> Stations = new List<StationEntry>();
    }

    public class StationEntry
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("level")] public int Level;
        [JsonProperty("lockedBy")] public List<string> LockedBy = new List<string>();
        [JsonProperty("items")] public List<ItemEntry> Items = new List<ItemEntry>();
    }

    public class ItemEntry
    {
        [JsonProperty("tpl")] public string Tpl;
        [JsonProperty("name")] public string Name;
        [JsonProperty("shortName")] public string ShortName;
        [JsonProperty("count")] public int Count;
        [JsonProperty("have")] public int Have;
        [JsonProperty("fir")] public bool Fir;
        [JsonProperty("tool")] public bool Tool;
    }
}
