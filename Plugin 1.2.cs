using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace ClearFields
{
    /// <summary>
    /// Roots of Pacha - Clear Fields
    /// Press a hotkey to clear small resources (rocks, twigs, weeds, tall grass, stumps) around the player,
    /// on the surface and in caves.
    ///   Home   - clear everything allowed in the radius
    ///   End    - write the nearby resources to BepInEx\LogOutput.log
    ///   Insert - open/close the in-game settings window (radius, what to clear, language)
    /// The game's classes are accessed by name through reflection, so building does not
    /// require Assembly-CSharp.dll.
    /// </summary>
    [BepInPlugin("local.rootsofpacha.clearfields", "Clear Fields", "1.2.1")]
    public class ClearFieldsPlugin : BaseUnityPlugin
    {
        // ---------- config ----------
        private ConfigEntry<KeyCode> _clearKey;
        private ConfigEntry<KeyCode> _dumpKey;
        private ConfigEntry<KeyCode> _menuKey;
        private ConfigEntry<float> _radius;
        private ConfigEntry<string> _language;
        private ConfigEntry<bool> _clearRocks;
        private ConfigEntry<bool> _clearTwigs;
        private ConfigEntry<bool> _clearWeeds;
        private ConfigEntry<bool> _includeTallGrass;
        private ConfigEntry<bool> _includeLarge;
        private ConfigEntry<bool> _clearStumps;
        private ConfigEntry<bool> _clearCaveWeeds;
        private ConfigEntry<bool> _clearCaveStones;
        private ConfigEntry<bool> _clearCaveOres;
        private ConfigEntry<bool> _dropItems;

        // ---------- game types (found by name) ----------
        private Type _entityType;        // SodaDen.Pacha.HittableResourceEntity (surface)
        private Type _playerType;        // SodaDen.Pacha.PlayerEntity
        private Type _caveHittableType;  // SodaDen.Pacha.CaveHittableShim (cave rocks etc.)
        private Type _caveOreType;       // SodaDen.Pacha.CaveOreShim (cave ore veins)

        // ---------- window ----------
        private bool _menuOpen;
        private Rect _window = new Rect(40, 40, 310, 10);

        // ---------- translations ----------
        // To add a language: add its code to Languages and a value to every array below (same order).
        private static readonly string[] Languages = { "en", "uk" };

        private static readonly Dictionary<string, string[]> Tr = new Dictionary<string, string[]>
        {
            { "title",      new[] { "Clear Fields", "Очищення полів" } },
            { "radius",     new[] { "Radius", "Радіус" } },
            { "clear",      new[] { "Clear:", "Прибирати:" } },
            { "rocks",      new[] { "Rocks", "Каміння" } },
            { "twigs",      new[] { "Twigs", "Гілки" } },
            { "weeds",      new[] { "Weeds", "Бур’яни" } },
            { "tallgrass",  new[] { "Tall grass", "Висока трава" } },
            { "largerocks", new[] { "Large rocks (boulders)", "Великі камені" } },
            { "stumps",     new[] { "Stumps", "Пеньки" } },
            { "caveweeds",  new[] { "Cave weeds", "Печерні бур’яни" } },
            { "cavestones", new[] { "Cave stones", "Печерне каміння" } },
            { "caveores",   new[] { "Cave ore veins", "Печерна руда" } },
            { "drop",       new[] { "Resources drop items", "Ресурси дають предмети" } },
            { "clearnow",   new[] { "Clear now", "Очистити" } },
            { "close",      new[] { "Close", "Закрити" } },
            { "language",   new[] { "Language", "Мова" } },
            { "keys",       new[] { "Keys: {0} = clear, {1} = this window", "Клавіші: {0} = очистити, {1} = це вікно" } },
        };

        private string L(string key)
        {
            int i = Array.IndexOf(Languages, _language.Value);
            if (i < 0) i = 0;
            string[] arr;
            return Tr.TryGetValue(key, out arr) ? arr[i] : key;
        }

        // ---------- setup ----------
        private void Awake()
        {
            // Keep the plugin object alive if the game destroys objects on scene changes.
            gameObject.hideFlags = HideFlags.HideAndDontSave;

            _clearKey = Config.Bind("Keys", "ClearKey", KeyCode.Home,
                "Key that clears resources around the player.");
            _dumpKey = Config.Bind("Keys", "DumpKey", KeyCode.End,
                "Key that writes nearby resources to the BepInEx log (does not change anything in the game).");
            _menuKey = Config.Bind("Keys", "MenuKey", KeyCode.Insert,
                "Key that opens/closes the in-game settings window.");

            _radius = Config.Bind("General", "Radius", 8f,
                "Clearing radius, in world units (roughly tiles).");
            _language = Config.Bind("General", "Language", "en",
                "Settings window language: en (English) or uk (Ukrainian).");
            _dropItems = Config.Bind("General", "DropItems", true,
                "true = resources break as usual and drop their items; false = they just disappear.");

            _clearRocks = Config.Bind("What to clear", "Rocks", true,
                "Clear small rocks (Generic rock).");
            _clearTwigs = Config.Bind("What to clear", "Twigs", true,
                "Clear twigs (Generic Twig).");
            _clearWeeds = Config.Bind("What to clear", "Weeds", true,
                "Clear ordinary weeds (Generic weed).");
            _includeTallGrass = Config.Bind("What to clear", "IncludeTallGrass", false,
                "Also clear tall grass. Note: animals may eat tall grass, so think twice before clearing animal pens.");
            _includeLarge = Config.Bind("What to clear", "IncludeLarge", false,
                "Also clear large rocks (boulders).");
            _clearStumps = Config.Bind("What to clear", "Stumps", false,
                "Also clear stumps (large resources that have no name in the game's data).");
            _clearCaveWeeds = Config.Bind("What to clear", "CaveWeeds", true,
                "Clear weeds and similar plants inside caves.");
            _clearCaveStones = Config.Bind("What to clear", "CaveStones", true,
                "Clear plain stones inside caves (stone and flint).");
            _clearCaveOres = Config.Bind("What to clear", "CaveOres", false,
                "Also break ore veins inside caves (everything except stone and flint), ignoring the tool requirements. Off by default.");

            _entityType = FindType("SodaDen.Pacha.HittableResourceEntity");
            _playerType = FindType("SodaDen.Pacha.PlayerEntity");
            _caveHittableType = FindType("SodaDen.Pacha.CaveHittableShim");
            _caveOreType = FindType("SodaDen.Pacha.CaveOreShim");

            if (_entityType == null || _playerType == null)
                Logger.LogError("Could not find the game's classes (HittableResourceEntity / PlayerEntity). " +
                                "The game may have been updated; the mod will not work.");
            else
                Logger.LogInfo($"Clear Fields loaded. {_clearKey.Value} = clear, {_menuKey.Value} = settings window, {_dumpKey.Value} = log nearby resources.");

            if (_caveHittableType == null || _caveOreType == null)
                Logger.LogWarning("Cave classes not found - cave support is off.");
        }

        private static Type FindType(string fullName)
        {
            var t = Type.GetType(fullName + ", Assembly-CSharp");
            if (t != null) return t;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                t = asm.GetType(fullName);
                if (t != null) return t;
            }
            return null;
        }

        private void Update()
        {
            if (Input.GetKeyDown(_menuKey.Value))
                _menuOpen = !_menuOpen;

            if (Input.GetKeyDown(_clearKey.Value))
            {
                Logger.LogInfo($"{_clearKey.Value} pressed: clearing.");
                Run(false);
            }
            else if (Input.GetKeyDown(_dumpKey.Value))
            {
                Logger.LogInfo($"{_dumpKey.Value} pressed: logging nearby resources.");
                Run(true);
            }
        }

        // ---------- player ----------
        private Component FindLocalPlayer()
        {
            Component first = null;
            foreach (var o in FindObjectsOfType(_playerType))
            {
                var c = o as Component;
                if (c == null) continue;
                if (first == null) first = c;
                var isLocal = Get(c, "IsLocal");
                if (isLocal is bool b && b) return c;
            }
            if (first != null)
                Logger.LogWarning("No PlayerEntity is marked as local - using the first one found.");
            return first;
        }

        // PlayerEntity sits on a helper object at (0,0). The visible character is PlayerGameObject.
        private Vector2 GetPlayerPosition(Component player, out string source)
        {
            var go = Get(player, "PlayerGameObject") as GameObject;
            if (go != null && go.transform.position.sqrMagnitude > 0.0001f)
            {
                source = "PlayerGameObject";
                return go.transform.position;
            }

            var sc = Get(player, "PlayerStateController") as Component;
            if (sc != null)
            {
                var rb = Get(sc, "Rigidbody") as Rigidbody2D;
                if (rb != null && rb.position.sqrMagnitude > 0.0001f)
                {
                    source = "Rigidbody2D";
                    return rb.position;
                }
                if (sc.transform.position.sqrMagnitude > 0.0001f)
                {
                    source = "PlayerStateController";
                    return sc.transform.position;
                }
            }

            var body = Get(player, "Body") as Component;
            if (body != null && body.transform.position.sqrMagnitude > 0.0001f)
            {
                source = "Body";
                return body.transform.position;
            }

            if (Camera.main != null)
            {
                source = "Camera.main (fallback)";
                return Camera.main.transform.position;
            }

            source = "PlayerEntity (may be inaccurate)";
            return player.transform.position;
        }

        // ---------- clearing ----------
        private void Run(bool dumpOnly)
        {
            if (_entityType == null || _playerType == null)
            {
                Logger.LogError("Game classes not found - nothing to do.");
                return;
            }

            var player = FindLocalPlayer();
            if (player == null)
            {
                Logger.LogWarning("Player not found (are you in a save, not in the menu?).");
                return;
            }

            string source;
            Vector2 center = GetPlayerPosition(player, out source);
            float radius = _radius.Value;
            Logger.LogInfo($"Player position: {center} (source: {source}), radius: {radius}");

            int cleared = 0, seen = 0;

            // 1) Surface resources (rocks, twigs, weeds, tall grass, stumps).
            foreach (var o in FindObjectsOfType(_entityType))
            {
                var e = o as Component;
                if (e == null) continue;
                float dist = Vector2.Distance(center, e.transform.position);
                if (dist > radius) continue;
                seen++;

                var res = Get(e, "Resource");
                string name = res != null ? (Get(res, "Name") as string ?? "") : "?";
                bool large = Get(e, "IsLarge") is bool l1 && l1;
                bool grass = Get(e, "IsTallGrass") is bool g1 && g1;
                bool marked = Get(e, "MarkedForDestroy") is bool m1 && m1;

                if (dumpOnly)
                {
                    string hint = string.IsNullOrWhiteSpace(name) ? " (no name, likely a stump)" : "";
                    Logger.LogInfo($"[dump] name='{name}'{hint} large={large} tallGrass={grass} marked={marked} dist={dist:F1}");
                    continue;
                }

                if (marked) continue;
                if (!ShouldClearSurface(name, large, grass)) continue;
                if (Kill(e)) cleared++;
            }

            // 2) Cave weeds and similar resources (CaveHittableShim).
            if (_caveHittableType != null)
            {
                foreach (var o in FindObjectsOfType(_caveHittableType))
                {
                    var c = o as Component;
                    if (c == null) continue;
                    float dist = Vector2.Distance(center, c.transform.position);
                    if (dist > radius) continue;
                    seen++;

                    var def = Get(c, "Definition");
                    string name = def != null ? (Get(def, "Name") as string ?? "") : "";
                    bool large = false;
                    if (Get(def, "Size") is Vector2Int size) large = size.x > 1 || size.y > 1;
                    bool broken = Get(c, "Broken") is bool b2 && b2;

                    if (dumpOnly)
                    {
                        Logger.LogInfo($"[dump] [cave resource] name='{name}' large={large} broken={broken} dist={dist:F1}");
                        continue;
                    }

                    if (broken || !_clearCaveWeeds.Value) continue;
                    if (large && !_includeLarge.Value) continue;
                    if (Kill(c)) cleared++;
                }
            }

            // 3) Cave stones and ore veins (CaveOreShim: plain stone, flint, ore).
            if (_caveOreType != null)
            {
                foreach (var o in FindObjectsOfType(_caveOreType))
                {
                    var c = o as Component;
                    if (c == null) continue;
                    float dist = Vector2.Distance(center, c.transform.position);
                    if (dist > radius) continue;
                    seen++;

                    var mineral = Get(c, "Mineral") as UnityEngine.Object;
                    string mineralName = mineral != null ? mineral.name : "";
                    var hardness = Get(c, "Hardness");
                    bool broken = Get(c, "Broken") is bool b3 && b3;

                    if (dumpOnly)
                    {
                        Logger.LogInfo($"[dump] [cave ore] mineral='{mineralName}' hardness={hardness} broken={broken} dist={dist:F1}");
                        continue;
                    }

                    if (broken) continue;
                    bool stone = IsPlainStone(mineralName);
                    if (stone ? !_clearCaveStones.Value : !_clearCaveOres.Value) continue;
                    if (Kill(c)) cleared++;
                }
            }

            if (dumpOnly) Logger.LogInfo($"[dump] resources in radius: {seen}");
            else Logger.LogInfo($"Cleared: {cleared} (in radius: {seen})");
        }

        // In caves, plain stones are ore entities with the mineral "Stone", "Flint" or no mineral at all.
        private static bool IsPlainStone(string mineralName)
        {
            var n = (mineralName ?? "").Trim().ToLowerInvariant();
            return n.Length == 0 || n == "stone" || n == "flint";
        }

        private bool ShouldClearSurface(string name, bool large, bool tallGrass)
        {
            var n = (name ?? "").Trim().ToLowerInvariant();

            // Stumps have an empty name in the game's data.
            if (n.Length == 0) return large && _clearStumps.Value;

            if (large && !_includeLarge.Value) return false;
            if (n.Contains("rock")) return _clearRocks.Value;
            if (n.Contains("twig")) return _clearTwigs.Value;
            if (n.Contains("weed") || tallGrass)
                return tallGrass ? _includeTallGrass.Value : _clearWeeds.Value;
            return false; // unknown resource types are left alone
        }

        private bool Kill(Component e)
        {
            try
            {
                if (_dropItems.Value)
                {
                    // The game's own path: reduce health to zero - the resource breaks and drops items.
                    var health = Get(e, "Health");
                    if (health != null)
                    {
                        var mi = health.GetType().GetMethod("DecreaseHealth",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                            null, new[] { typeof(float) }, null);
                        if (mi != null) { mi.Invoke(health, new object[] { 100000f }); return true; }
                        Logger.LogWarning("DecreaseHealth(float) not found - trying the fallback.");
                    }
                    else Logger.LogWarning("Resource has no Health component - trying the fallback.");
                }

                // Fallback: remove the entity without drops (surface resources only).
                var entity = Get(e, "Entity");
                if (entity != null)
                {
                    var mi = entity.GetType().GetMethod("RemoveAndDestroy",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (mi != null) { mi.Invoke(entity, null); return true; }
                }
                Logger.LogWarning("Could not remove the resource by any method.");
            }
            catch (Exception ex)
            {
                Logger.LogError("Error while clearing: " + ex);
            }
            return false;
        }

        // ---------- helpers ----------
        private static object Get(object o, string member)
        {
            if (o == null) return null;
            const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var t = o.GetType();
            var p = t.GetProperty(member, F);
            if (p != null) { try { return p.GetValue(o, null); } catch { return null; } }
            var f = t.GetField(member, F);
            if (f != null) { try { return f.GetValue(o); } catch { return null; } }
            return null;
        }

        // ---------- in-game settings window (styled to match the game's parchment/wood look) ----------
        private static readonly Color32 Parchment = new Color32(0xE0, 0xCF, 0xAA, 255);
        private static readonly Color32 ParchmentLight = new Color32(0xED, 0xD7, 0xAC, 255);
        private static readonly Color32 Tan = new Color32(0xD4, 0xB8, 0x87, 255);
        private static readonly Color32 TanDark = new Color32(0xC4, 0xA6, 0x6F, 255);
        private static readonly Color32 Wood = new Color32(0xA7, 0x7D, 0x5B, 255);
        private static readonly Color32 WoodDark = new Color32(0x61, 0x45, 0x36, 255);
        private static readonly Color32 Gold = new Color32(0xE0, 0xA0, 0x30, 255);

        private bool _stylesReady;
        private GUIStyle _win, _btn, _btnSelected, _toggle, _label, _slider, _thumb;

        private static Texture2D Frame(Color32 fill, Color32 border, int size = 6, int thick = 2)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            t.filterMode = FilterMode.Point;
            t.wrapMode = TextureWrapMode.Clamp;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    bool edge = x < thick || y < thick || x >= size - thick || y >= size - thick;
                    px[y * size + x] = edge ? border : fill;
                }
            t.SetPixels32(px);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        private static void SetBg(GUIStyle s, Texture2D normal, Texture2D hover, Texture2D active, Color32 text)
        {
            s.normal.background = normal; s.onNormal.background = normal;
            s.hover.background = hover; s.onHover.background = hover;
            s.active.background = active; s.onActive.background = active;
            s.normal.textColor = s.onNormal.textColor = text;
            s.hover.textColor = s.onHover.textColor = text;
            s.active.textColor = s.onActive.textColor = text;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            var winTex = Frame(Parchment, Wood, 8, 3);
            _win = new GUIStyle(GUI.skin.window);
            SetBg(_win, winTex, winTex, winTex, WoodDark);
            _win.border = new RectOffset(3, 3, 3, 3);
            _win.padding = new RectOffset(12, 12, 26, 12);
            _win.alignment = TextAnchor.UpperCenter;
            _win.fontStyle = FontStyle.Bold;
            _win.fontSize = 14;

            _btn = new GUIStyle(GUI.skin.button);
            SetBg(_btn, Frame(Tan, WoodDark), Frame(ParchmentLight, WoodDark), Frame(TanDark, WoodDark), WoodDark);
            _btn.border = new RectOffset(2, 2, 2, 2);
            _btn.padding = new RectOffset(8, 8, 5, 5);
            _btn.alignment = TextAnchor.MiddleCenter;
            _btn.fontSize = 13;

            _btnSelected = new GUIStyle(_btn);
            SetBg(_btnSelected, Frame(Gold, WoodDark), Frame(Gold, WoodDark), Frame(Gold, WoodDark), WoodDark);

            // Check boxes are drawn as plain text buttons: "[x] Label" / "[   ] Label".
            _toggle = new GUIStyle(GUI.skin.button);
            SetBg(_toggle, null, null, null, WoodDark);
            _toggle.hover.textColor = _toggle.onHover.textColor = new Color32(0xB8, 0x74, 0x1A, 255);
            _toggle.alignment = TextAnchor.MiddleLeft;
            _toggle.padding = new RectOffset(2, 2, 3, 3);
            _toggle.margin = new RectOffset(0, 0, 1, 1);
            _toggle.fontSize = 13;

            _label = new GUIStyle(GUI.skin.label);
            _label.normal.textColor = WoodDark;
            _label.wordWrap = true;
            _label.fontSize = 13;

            _slider = new GUIStyle(GUI.skin.horizontalSlider);
            _slider.normal.background = Frame(Tan, WoodDark);
            _slider.border = new RectOffset(2, 2, 2, 2);
            _slider.fixedHeight = 10;
            _slider.margin = new RectOffset(4, 4, 6, 8);
            _slider.padding = new RectOffset(0, 0, 0, 0);

            _thumb = new GUIStyle(GUI.skin.horizontalSliderThumb);
            var knob = Frame(Gold, WoodDark);
            _thumb.normal.background = knob;
            _thumb.hover.background = knob;
            _thumb.active.background = knob;
            _thumb.border = new RectOffset(2, 2, 2, 2);
            _thumb.fixedWidth = 14;
            _thumb.fixedHeight = 18;
        }

        private void OnGUI()
        {
            if (!_menuOpen) return;
            EnsureStyles();
            _window = GUILayout.Window(0x434C46, _window, DrawWindow, L("title"), _win, GUILayout.Width(310));
        }

        private void DrawWindow(int id)
        {
            GUILayout.Label($"{L("radius")}: {_radius.Value:F0}", _label);
            float r = Mathf.Round(GUILayout.HorizontalSlider(_radius.Value, 1f, 40f, _slider, _thumb));
            if (!Mathf.Approximately(r, _radius.Value)) _radius.Value = r;

            GUILayout.Space(6);
            GUILayout.Label(L("clear"), _label);
            Toggle(_clearRocks, L("rocks"));
            Toggle(_clearTwigs, L("twigs"));
            Toggle(_clearWeeds, L("weeds"));
            Toggle(_includeTallGrass, L("tallgrass"));
            Toggle(_includeLarge, L("largerocks"));
            Toggle(_clearStumps, L("stumps"));
            Toggle(_clearCaveWeeds, L("caveweeds"));
            Toggle(_clearCaveStones, L("cavestones"));
            Toggle(_clearCaveOres, L("caveores"));

            GUILayout.Space(6);
            Toggle(_dropItems, L("drop"));

            GUILayout.Space(8);
            if (GUILayout.Button(L("clearnow"), _btn)) Run(false);

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label(L("language"), _label, GUILayout.Width(90));
            foreach (var lang in Languages)
            {
                bool selected = _language.Value == lang;
                if (GUILayout.Button(lang.ToUpperInvariant(), selected ? _btnSelected : _btn, GUILayout.Width(44)))
                    _language.Value = lang;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            if (GUILayout.Button(L("close"), _btn)) _menuOpen = false;

            GUILayout.Space(4);
            GUILayout.Label(string.Format(L("keys"), _clearKey.Value, _menuKey.Value), _label);

            GUI.DragWindow();
        }

        private void Toggle(ConfigEntry<bool> entry, string label)
        {
            string text = (entry.Value ? "[x]  " : "[   ]  ") + label;
            if (GUILayout.Button(text, _toggle)) entry.Value = !entry.Value;
        }
    }
}
