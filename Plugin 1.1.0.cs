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
    /// Press a hotkey to clear small resources (rocks, twigs, weeds, tall grass) around the player.
    ///   Home - clear everything in the radius
    ///   End  - write the nearby resources to BepInEx\LogOutput.log
    ///   Insert - open/close the in-game settings window (radius and what to clear)
    /// The game's classes are accessed by name through reflection, so building does not
    /// require Assembly-CSharp.dll.
    /// </summary>
    [BepInPlugin("local.rootsofpacha.clearfields", "Clear Fields", "1.1.0")]
    public class ClearFieldsPlugin : BaseUnityPlugin
    {
        private ConfigEntry<KeyCode> _clearKey;
        private ConfigEntry<KeyCode> _dumpKey;
        private ConfigEntry<float> _radius;
        private ConfigEntry<KeyCode> _menuKey;
        private ConfigEntry<bool> _clearRocks;
        private ConfigEntry<bool> _clearTwigs;
        private ConfigEntry<bool> _clearWeeds;
        private ConfigEntry<bool> _clearOther;
        private ConfigEntry<bool> _includeLarge;
        private ConfigEntry<bool> _includeTallGrass;
        private ConfigEntry<bool> _dropItems;

        private Type _entityType;   // SodaDen.Pacha.HittableResourceEntity
        private Type _playerType;   // SodaDen.Pacha.PlayerEntity

        private bool _menuOpen;
        private Rect _window = new Rect(40, 40, 300, 10);

        private void Awake()
        {
            // Keep the plugin object alive if the game destroys objects on scene changes.
            gameObject.hideFlags = HideFlags.HideAndDontSave;

            _clearKey = Config.Bind("Keys", "ClearKey", KeyCode.Home,
                "Key that clears resources around the player.");
            _dumpKey = Config.Bind("Keys", "DumpKey", KeyCode.End,
                "Key that writes nearby resources to the BepInEx log (does not change anything in the game).");
            _radius = Config.Bind("General", "Radius", 8f,
                "Clearing radius, in world units (roughly tiles).");
            _menuKey = Config.Bind("Keys", "MenuKey", KeyCode.Insert,
                "Key that opens/closes the in-game settings window.");
            _clearRocks = Config.Bind("What to clear", "Rocks", true,
                "Clear small rocks (Generic rock).");
            _clearTwigs = Config.Bind("What to clear", "Twigs", true,
                "Clear twigs (Generic Twig).");
            _clearWeeds = Config.Bind("What to clear", "Weeds", true,
                "Clear ordinary weeds (Generic weed).");
            _clearOther = Config.Bind("What to clear", "OtherResources", false,
                "Clear any other resource types the game may have (unknown to this mod).");
            _includeLarge = Config.Bind("What to clear", "IncludeLarge", false,
                "Also clear large resources (big rocks etc.).");
            _includeTallGrass = Config.Bind("What to clear", "IncludeTallGrass", false,
                "Also clear tall grass. Note: animals may eat tall grass, so think twice before clearing animal pens.");
            _dropItems = Config.Bind("General", "DropItems", true,
                "true = resources break as usual and drop their items; false = they just disappear.");

            _entityType = FindType("SodaDen.Pacha.HittableResourceEntity");
            _playerType = FindType("SodaDen.Pacha.PlayerEntity");

            if (_entityType == null || _playerType == null)
                Logger.LogError("Could not find the game's classes (HittableResourceEntity / PlayerEntity). " +
                                "The game may have been updated; the mod will not work.");
            else
                Logger.LogInfo($"Clear Fields loaded. {_clearKey.Value} = clear, {_menuKey.Value} = settings window, {_dumpKey.Value} = log nearby resources.");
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
            Logger.LogInfo($"Player position: {center} (source: {source}), radius: {_radius.Value}");

            var all = FindObjectsOfType(_entityType);
            int cleared = 0, seen = 0;

            foreach (var o in all)
            {
                var e = o as Component;
                if (e == null) continue;
                float dist = Vector2.Distance(center, e.transform.position);
                if (dist > _radius.Value) continue;
                seen++;

                var res = Get(e, "Resource");
                string name = res != null ? (Get(res, "Name") as string ?? res.ToString()) : "?";
                bool large = Get(e, "IsLarge") is bool l && l;
                bool grass = Get(e, "IsTallGrass") is bool g && g;
                bool marked = Get(e, "MarkedForDestroy") is bool m && m;

                if (dumpOnly)
                {
                    Logger.LogInfo($"[dump] name='{name}' large={large} tallGrass={grass} marked={marked} dist={dist:F1}");
                    continue;
                }

                if (marked) continue;
                if (!ShouldClear(name, large, grass)) continue;

                if (Kill(e)) cleared++;
            }

            if (dumpOnly) Logger.LogInfo($"[dump] resources in radius: {seen}");
            else Logger.LogInfo($"Cleared: {cleared} (in radius: {seen})");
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

                // Fallback: remove the entity without drops.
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

        private bool ShouldClear(string name, bool large, bool tallGrass)
        {
            if (large && !_includeLarge.Value) return false;
            var n = (name ?? "").ToLowerInvariant();
            if (n.Contains("rock")) return _clearRocks.Value;
            if (n.Contains("twig")) return _clearTwigs.Value;
            if (n.Contains("weed") || tallGrass)
                return tallGrass ? _includeTallGrass.Value : _clearWeeds.Value;
            return _clearOther.Value;
        }

        // ---------- in-game settings window ----------

        private void OnGUI()
        {
            if (!_menuOpen) return;
            _window = GUILayout.Window(0x434C46, _window, DrawWindow, "Clear Fields");
        }

        private void DrawWindow(int id)
        {
            GUILayout.Label($"Radius: {_radius.Value:F0}");
            float r = Mathf.Round(GUILayout.HorizontalSlider(_radius.Value, 1f, 40f));
            if (!Mathf.Approximately(r, _radius.Value)) _radius.Value = r;

            GUILayout.Space(6);
            GUILayout.Label("Clear:");
            Toggle(_clearRocks, "Rocks");
            Toggle(_clearTwigs, "Twigs");
            Toggle(_clearWeeds, "Weeds");
            Toggle(_includeTallGrass, "Tall grass");
            Toggle(_includeLarge, "Large resources");
            Toggle(_clearOther, "Other resources");

            GUILayout.Space(6);
            Toggle(_dropItems, "Resources drop items");

            GUILayout.Space(6);
            if (GUILayout.Button("Clear now")) Run(false);
            if (GUILayout.Button("Close")) _menuOpen = false;
            GUILayout.Label($"Keys: {_clearKey.Value} = clear, {_menuKey.Value} = this window");

            GUI.DragWindow();
        }

        private static void Toggle(ConfigEntry<bool> entry, string label)
        {
            bool v = GUILayout.Toggle(entry.Value, label);
            if (v != entry.Value) entry.Value = v;
        }
    }
}
