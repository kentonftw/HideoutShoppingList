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
        public const string PluginVersion = "1.0.0";
        private const string Route = "/hideoutshoppinglist/get";

        // Roubles, dollars, euros. GP coins are lootable, so they stay in the list.
        private static readonly HashSet<string> MoneyTpls = new HashSet<string>
        {
            "5449016a4bdc2d6f028b456f", "5696686a4bdc2da3298b456a", "569668774bdc2da2298b4568"
        };

        private static readonly Regex TagPattern = new Regex("<[^<>]*>", RegexOptions.Compiled);

        internal static ManualLogSource Log;

        // ---- Config ----
        private ConfigEntry<KeyboardShortcut> _toggleKey, _refreshKey;
        private ConfigEntry<bool> _onlyInRaid;
        private ConfigEntry<ViewMode> _viewMode;
        private ConfigEntry<bool> _hideMoney, _hideCompleted, _includeLocked, _showStationsUnderItems, _keepNameColors;
        private ConfigEntry<bool> _countCarried;
        private ConfigEntry<bool> _markItems, _markGroundLoot;
        private ConfigEntry<Color> _markColor;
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
        private readonly List<Mark> _marks = new List<Mark>();
        private float _nextMarkScan;
        private string _groundText;
        private readonly Vector3[] _corners = new Vector3[4];

        // Styles
        private GUIStyle _textStyle, _headerStyle, _boxStyle, _markStyle, _tipStyle, _groundStyle;
        private int _styleFontSize = -1;
        private float _styleAlpha = -1;
        private Color _styleMarkColor;
        private int _styleBadgeSize = -1;
        private Texture2D _bg, _markBg, _tipBg;

        private void Awake()
        {
            Log = Logger;

            _toggleKey = Config.Bind("1. General", "Toggle key", new KeyboardShortcut(KeyCode.F9),
                "Shows or hides the shopping list.");
            _refreshKey = Config.Bind("1. General", "Refresh key", new KeyboardShortcut(KeyCode.F10),
                "Reloads the list from the server (useful after handing items in at a station).");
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
                "Color of the badge on needed items.");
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

            Config.SettingChanged += (_, __) => _dirty = true;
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

            CollectResponse();

            if (inRaid && _countCarried.Value && Time.time >= _nextCarriedScan)
            {
                _nextCarriedScan = Time.time + 1f;
                ScanCarried(player);
            }

            if (_dirty) Recompute();

            UpdateGroundLoot(player);
            if (Time.unscaledTime >= _nextMarkScan)
            {
                _nextMarkScan = Time.unscaledTime + 0.25f;
                ScanItemViews();
            }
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
        private Row NeededRow(Item item)
        {
            if (item == null || _rowsByTpl.Count == 0) return null;
            string tpl = item.StringTemplateId;
            if (tpl == null || !_rowsByTpl.TryGetValue(tpl, out var rows)) return null;
            bool fir = IsFir(item);
            foreach (var r in rows)
                if (r.Have < r.Need && (!r.Fir || fir)) return r;
            return null;
        }

        // ---------------- Loot marks ----------------

        private void ScanItemViews()
        {
            _marks.Clear();
            if (!_markItems.Value || _rowsByTpl.Count == 0 || !Cursor.visible) return;
            try
            {
                foreach (ItemView view in FindObjectsOfType<ItemView>())
                {
                    if (view == null || !view.isActiveAndEnabled || !view.IsSearched) continue;
                    var row = NeededRow(view.Item);
                    if (row == null) continue;

                    RectTransform rt = view.RectTransform;
                    if (rt == null) continue;
                    Canvas canvas = view.GetComponentInParent<Canvas>();
                    if (canvas != null) canvas = canvas.rootCanvas;
                    Camera cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

                    rt.GetWorldCorners(_corners); // 0 bottom-left, 1 top-left, 2 top-right, 3 bottom-right
                    Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, _corners[0]);
                    Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, _corners[2]);
                    var rect = Rect.MinMaxRect(bl.x, Screen.height - tr.y, tr.x, Screen.height - bl.y);
                    if (rect.width < 4 || rect.height < 4) continue;
                    if (rect.xMax < 0 || rect.yMax < 0 || rect.xMin > Screen.width || rect.yMin > Screen.height) continue;
                    _marks.Add(new Mark { Rect = rect, Row = row });
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning("Item marks disabled for a bit: " + ex.Message);
                _nextMarkScan = Time.unscaledTime + 10f;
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
            bool anything = _visible || _marks.Count > 0 || _groundText != null;
            if (!anything) return;
            EnsureStyles();

            if (_visible) DrawPanel();
            if (_marks.Count > 0) DrawMarks();
            if (_groundText != null)
            {
                var r = new Rect(0, Screen.height * 0.5f + 40, Screen.width, _fontSize.Value + 12);
                GUI.Label(r, _groundText, _groundStyle);
            }
        }

        private void DrawPanel()
        {
            float lineHeight = _fontSize.Value + 7;
            float contentHeight = lineHeight * (_lines.Count + 1) + 16;
            float height = Mathf.Min(contentHeight, _maxHeight.Value);
            var rect = new Rect(_x.Value, _y.Value, _width.Value, height);

            GUI.Box(rect, GUIContent.none, _boxStyle);
            GUILayout.BeginArea(new Rect(rect.x + 8, rect.y + 6, rect.width - 16, rect.height - 12));
            GUILayout.Label(_header, _headerStyle);
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            foreach (string line in _lines)
                GUILayout.Label(line, _textStyle);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawMarks()
        {
            float size = _badgeSize.Value;
            Vector2 mouse = Event.current.mousePosition;
            Mark hovered = null;

            foreach (var m in _marks)
            {
                float bx = _badgeCorner.Value == BadgeCorner.TopRight || _badgeCorner.Value == BadgeCorner.BottomRight
                    ? m.Rect.xMax - size - 2 : m.Rect.xMin + 2;
                float by = _badgeCorner.Value == BadgeCorner.BottomLeft || _badgeCorner.Value == BadgeCorner.BottomRight
                    ? m.Rect.yMax - size - 2 : m.Rect.yMin + 2;
                var badge = new Rect(bx, by, size, size);
                GUI.Label(badge, "H", _markStyle);
                if (m.Rect.Contains(mouse)) hovered = m;
            }

            if (hovered != null)
            {
                var r = hovered.Row;
                string text = $"<b>Hideout</b>  {Math.Min(r.Have, r.Need)}/{r.Need}{(r.Fir ? "  <color=#ffd36b>FIR</color>" : "")}\n"
                              + $"<color=#bbbbbb>{Esc(string.Join(", ", r.Stations))}</color>";
                var content = new GUIContent(text);
                float w = Mathf.Min(360f, _tipStyle.CalcSize(content).x + 4);
                float h = _tipStyle.CalcHeight(content, w);
                float x = Mathf.Clamp(hovered.Rect.xMin, 0, Screen.width - w);
                float y = hovered.Rect.yMin - h - 4;
                if (y < 0) y = hovered.Rect.yMax + 4;
                GUI.Label(new Rect(x, y, w, h), content, _tipStyle);
            }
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
                && Mathf.Approximately(_styleAlpha, _backgroundAlpha.Value) && _styleMarkColor == _markColor.Value
                && _styleBadgeSize == _badgeSize.Value)
                return;
            _styleFontSize = _fontSize.Value;
            _styleAlpha = _backgroundAlpha.Value;
            _styleMarkColor = _markColor.Value;
            _styleBadgeSize = _badgeSize.Value;

            _textStyle = new GUIStyle(GUI.skin.label) { fontSize = _styleFontSize, richText = true, wordWrap = false };
            _textStyle.normal.textColor = new Color(0.92f, 0.92f, 0.92f);
            _textStyle.margin = new RectOffset(0, 0, 1, 1);

            _headerStyle = new GUIStyle(_textStyle) { fontSize = _styleFontSize + 2 };
            _headerStyle.normal.textColor = new Color(0.85f, 0.95f, 1f);

            _bg = Solid(_bg, new Color(0.05f, 0.06f, 0.07f, _styleAlpha));
            _boxStyle = new GUIStyle(GUI.skin.box);
            _boxStyle.normal.background = _bg;

            _markBg = Solid(_markBg, _styleMarkColor);
            _markStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = Mathf.Max(7, _badgeSize.Value - 3),
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(0, 0, 0, 0)
            };
            _markStyle.normal.background = _markBg;
            _markStyle.normal.textColor = Color.black;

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

        private class Mark
        {
            public Rect Rect;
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
