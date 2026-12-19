using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModMap"/>. The game draws the full map and the minimap from one list of MinimapIcon components
    /// on the scene's MinimapIconRenderer (an in-scene singleton: the island and Space have one). An icon joins that list in its
    /// own OnEnable, only if the renderer exists then, and nothing retries, so the toolkit makes the game object only once a
    /// renderer is there, and toggles it when the renderer changes. Who sees it is a mask of local player ids (Show and Hide;
    /// a remote controller has no local id, so they're never called for one). The same on 0.9.6.5 to 1.2.
    /// <para>
    /// Every icon object hangs under one DontDestroyOnLoad root: nothing in the game checks an icon's scene, a chunk scene
    /// unloading can't take it, and no game code rewrites it (a WorldMission sets the visibility of every MinimapIcon under
    /// it, so icons never go into a mod's object). A following icon reads its target through SetIconTransform, as the game's
    /// own missing-present icons do. All icons end on <see cref="ModWorld.Unloading"/>.
    /// </para>
    /// MinimapIconRenderer.Instance is never read here: with no renderer it searches the scene and logs a warning every call.
    /// GetRawInstance is quiet, but the game sets it only on the first Instance read, so a quiet FindObjectOfType (at most
    /// once a frame) covers a renderer nobody has asked for yet.
    /// </summary>
    internal static class MapFeature
    {
        internal static bool Ready;
        private static readonly List<ModMapIcon> Live = new List<ModMapIcon>();
        private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, float> SpriteMissUntil = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private static readonly int[] CategoryValues = new int[7];   // ModMapCategory -> the game's MinimapCategory flag
        private static GameObject root;
        private static UnityEngine.Object renderer, found;
        private static int foundFrame = -1;
        private static float nextTick;
        private static string playersSeen = "";
        private static FieldInfo presentShowerSprite, presentManagerSprite, waypointSprite;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            // Without players icons would show to nobody; without world events they'd never end.
            if (!NetFeature.Ready) throw new InvalidOperationException("needs the network feature (the local players)");
            if (!WorldEvents.Ready) throw new InvalidOperationException("needs the world events (icons end with their world)");
            Probe();
            Ready = true;
            ModdingToolkitPlugin.LogSource?.LogInfo("[map] on: map and minimap icons for mods");
        }

        /// <summary>Looks up everything used later, so a changed game fails here and not at a mod's first Add.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Probe()
        {
            var t = typeof(MinimapIcon);
            var pc = typeof(PlayerController);
            Need(t, "HideAll");
            Need(t, "Show", pc);
            Need(t, "Hide", pc);
            Need(t, "IsVisible", pc);
            Need(t, "SetIcon", typeof(Sprite), typeof(MinimapCategory));
            Need(t, "SetClampToMinimap", typeof(bool));
            Need(t, "SetAlwaysDirty", typeof(bool));
            Need(t, "SetIconTransform", typeof(Transform));
            Need(t, "SetGlobalVisible", typeof(bool));
            Need(t, "SetOverrideInfoData", typeof(MinimapIconMapInfo));
            if (AccessTools.Constructor(typeof(MinimapIconMapInfo), new[] { typeof(string), typeof(string), typeof(Sprite) }) == null)
                throw new MissingMethodException("MinimapIconMapInfo", ".ctor(string, string, Sprite)");
            Need(typeof(UnitySingleton<MinimapIconRenderer>), "GetRawInstance");
            // By name, so a renumbered enum can't put icons in the wrong category.
            var names = new[] { "Gameplay", "Player", "Jobs", "ActiveJob", "Shop", "Waypoint", "Mission" };
            for (int i = 0; i < names.Length; i++)
            {
                if (!Enum.IsDefined(typeof(MinimapCategory), names[i])) throw new MissingFieldException("MinimapCategory", names[i]);
                CategoryValues[i] = Convert.ToInt32(Enum.Parse(typeof(MinimapCategory), names[i]));
            }
            // Optional: only GameSprite needs these.
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            presentShowerSprite = GameMembers.Field(AccessTools.TypeByName("WizardPresentShower"), "presentMinimapIcon", F);
            presentManagerSprite = GameMembers.Field(AccessTools.TypeByName("PresentManager"), "presentIconSprite", F);
            waypointSprite = GameMembers.Field(typeof(PlayerControllerWaypoint), "localWaypointMinimapIcon", F);
        }

        private static void Need(Type t, string name, params Type[] args)
        {
            if (AccessTools.Method(t, name, args) == null) throw new MissingMethodException(t.Name, name);
        }

        /// <summary>The game's MinimapCategory flag for a ModMapCategory index.</summary>
        internal static int CategoryValue(int i) => CategoryValues[i];

        /// <summary>The mod handle whose game icon this is, or null for the game's own.</summary>
        internal static ModMapIcon HandleFor(Component icon)
        {
            foreach (var h in Live) if (ReferenceEquals(h.Icon, icon)) return h;
            return null;
        }

        /// <summary>The renderer found quietly (see Renderer), for a scene whose renderer nobody has asked the game for yet.</summary>
        internal static UnityEngine.Object FoundRenderer() => Ready ? Renderer() : null;

        // ---- adding and removing ----

        internal static ModMapIcon Add(PluginBase mod, string name, Vector3 position, Sprite sprite, ModMapIconOptions options)
        {
            var o = options ?? new ModMapIconOptions();
            var h = new ModMapIcon(mod, name, position, sprite, o);
            if (!Ready) { h.Error = "ModMap isn't available on this game version"; return h; }
            if (sprite == null) { h.Error = "no sprite given"; return h; }
            if ((int)h.Category < 0 || (int)h.Category >= CategoryValues.Length) { h.Error = "unknown category " + (int)h.Category; return h; }
            if (FollowGone(h)) { h.Error = "the object to follow is already destroyed"; return h; }
            if (o.ShowTo != null)
                try { foreach (var p in o.ShowTo) if (p != null && p.IsLocal) h.Shown.Add(p); }
                catch (Exception e) { h.Error = "reading ShowTo failed: " + e.Message; return h; }
            h.Added = true;
            Live.Add(h);
            try
            {
                var r = Renderer();
                if (r != null) { Build(h); if (renderer == null) renderer = r; }
            }
            catch (Exception e)
            {
                h.Error = "couldn't be added: " + e.Message;
                ModSafe.Report(mod, "map icon " + h.Name, e);
                End(h);
            }
            return h;
        }

        internal static void Remove(ModMapIcon h) => End(h);

        private static void End(ModMapIcon h)
        {
            h.Added = false;
            Live.Remove(h);
            try { if (h.Go != null) UnityEngine.Object.Destroy(h.Go); } catch { }
            h.Go = null; h.Icon = null;
        }

        /// <summary>Called by the world events right after the Unloading handlers and the scopes: every icon ends with its world.</summary>
        internal static void EndAllForUnload()
        {
            renderer = null;
            // Sprites each world has its own of are read again in the next world (Space may draw them differently); the
            // present icon only exists on the island and stays, as GameSprite documents.
            Sprites.Remove("waypoint"); Sprites.Remove("player");
            SpriteMissUntil.Clear();
            if (Live.Count == 0) return;
            foreach (var h in Live.ToArray())
                try { End(h); } catch (Exception e) { Warn("unload", "ending an icon: " + e.Message); }
        }

        /// <summary>A Follow target was given and has been destroyed since (a reference that compares equal to null).</summary>
        private static bool FollowGone(ModMapIcon h) => !ReferenceEquals(h.FollowTarget, null) && h.FollowTarget == null;

        // ---- reading and changing ----

        internal static Vector3 PositionOf(ModMapIcon h)
        {
            try
            {
                if (h.FollowTarget != null) return h.FollowTarget.position;
                if (h.Go != null) return h.Go.transform.position;
            }
            catch { }
            return h.Where;
        }

        internal static void Move(ModMapIcon h, Vector3 position)
        {
            h.Where = position;
            bool wasFollowing = !ReferenceEquals(h.FollowTarget, null);
            h.FollowTarget = null;
            if (!h.Added || h.Go == null) return;
            try
            {
                h.Go.transform.position = position;
                if (wasFollowing) StopFollowGame(h.Icon, h.Go.transform);
            }
            catch (Exception e) { Warn("move", "moving an icon: " + e.Message); }
        }

        internal static bool SetShown(ModMapIcon h, ModPlayer p, bool show)
        {
            if (h == null || !h.Added || p == null || !p.IsLocal) return false;
            if (show) { h.Hidden.Remove(p); if (!h.AllLocal) h.Shown.Add(p); }
            else { h.Shown.Remove(p); if (h.AllLocal) h.Hidden.Add(p); }
            if (h.Icon != null)
                try { Apply(h, Net.LocalPlayers); }
                catch (Exception e) { Warn("show", "showing or hiding an icon: " + e.Message); }
            return true;
        }

        internal static bool IsShownTo(ModMapIcon h, ModPlayer p) => h != null && h.Added && Wants(h, p);

        private static bool Wants(ModMapIcon h, ModPlayer p) =>
            p != null && p.IsLocal && (h.AllLocal ? !h.Hidden.Contains(p) : h.Shown.Contains(p));

        // ---- upkeep ----

        /// <summary>
        /// From the plugin's Update, twice a second while there are icons: ends icons whose followed object (or own object) is
        /// gone; once there's a map, makes the game objects of icons added before it was there, registers every icon again
        /// with a new renderer, re-applies who sees each icon when the local players change (a join shows every-player icons;
        /// a leave clears that player's bit, which the next player with that id would inherit), and keeps a following icon's
        /// own object at its target and hidden while the target is switched off.
        /// </summary>
        internal static void Tick()
        {
            if (!Ready || Live.Count == 0 || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + 0.5f;
            try
            {
                for (int i = Live.Count - 1; i >= 0; i--)
                {
                    if (i >= Live.Count) continue;
                    var h = Live[i];
                    if ((h.Built && h.Go == null) || FollowGone(h)) End(h);
                }
                if (Live.Count == 0) return;
                var r = Renderer();
                if (r == null) return;   // no map: renderer and players are read once there is one
                bool newRenderer = !ReferenceEquals(r, renderer);
                renderer = r;
                var players = Net.LocalPlayers;
                string seen = Signature(players);
                bool newPlayers = seen != playersSeen;
                playersSeen = seen;
                foreach (var h in Live.ToArray())
                {
                    if (!h.Built)
                    {
                        try { Build(h); }
                        catch (Exception e)
                        {
                            h.Error = "couldn't be added: " + e.Message;
                            ModSafe.Report(h.Mod, "map icon " + h.Name, e);
                            End(h);
                        }
                        continue;
                    }
                    try
                    {
                        if (newRenderer && h.Go != null) { h.Go.SetActive(false); h.Go.SetActive(true); }   // OnEnable registers it
                        if ((newRenderer || newPlayers) && h.Icon != null) Apply(h, players);
                        if (h.FollowTarget != null) KeepUp(h);
                    }
                    catch (Exception e) { Warn("tick", $"[{Callbacks.Name(h.Mod)}] {h.Name}: " + e.Message); }
                }
            }
            catch (Exception e) { Warn("tick", "the twice-a-second check: " + e.Message); }
        }

        private static string Signature(IReadOnlyList<ModPlayer> players)
        {
            var sb = new StringBuilder();
            foreach (var p in players) sb.Append(p.NetworkId).Append(':').Append(p.LocalPlayerId).Append(' ');
            return sb.ToString();
        }

        internal static bool HasMap()
        {
            if (!Ready) return false;
            try { return Renderer() != null; } catch { return false; }
        }

        /// <summary>The renderer the game has found, else one searched for quietly (at most once a frame); null outside a map.</summary>
        private static UnityEngine.Object Renderer()
        {
            var r = RawRendererGame();
            if (r != null) return r;
            if (found != null) return found;
            if (Time.frameCount != foundFrame) { foundFrame = Time.frameCount; found = FindRendererGame(); }
            return found != null ? found : null;
        }

        private static GameObject Root()
        {
            if (root == null)
            {
                root = new GameObject("ModdingToolkit map icons");
                UnityEngine.Object.DontDestroyOnLoad(root);
            }
            return root;
        }

        private static void Build(ModMapIcon h)
        {
            if (FollowGone(h)) { End(h); return; }   // destroyed while the icon waited for a map: it ends, as documented
            var go = new GameObject("ModMap " + Callbacks.Name(h.Mod) + " " + h.Name);
            h.Go = go; h.Built = true;
            go.transform.SetParent(Root().transform, false);
            go.transform.position = h.FollowTarget != null ? h.FollowTarget.position : h.Where;
            h.FollowShown = h.FollowTarget == null || h.FollowTarget.gameObject.activeInHierarchy;
            h.Icon = BuildGame(go, h, CategoryValues[(int)h.Category]);
            Apply(h, Net.LocalPlayers);
        }

        private static void Apply(ModMapIcon h, IReadOnlyList<ModPlayer> players)
        {
            var show = new List<object>();
            foreach (var p in players) if (p.IsValid && Wants(h, p)) show.Add(p.GameController);
            ApplyGame(h.Icon, show);
        }

        /// <summary>A following icon: its own object stays at the target (where the game draws it for the moment between the
        /// target's destruction and the next tick), and it hides while the target is switched off.</summary>
        private static void KeepUp(ModMapIcon h)
        {
            if (h.Go != null) h.Go.transform.position = h.FollowTarget.position;
            bool on = h.FollowTarget.gameObject.activeInHierarchy;
            if (on != h.FollowShown) { h.FollowShown = on; SetGlobalVisibleGame(h.Icon, on); }
        }

        // ---- game calls (only these touch game types) ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UnityEngine.Object RawRendererGame() => UnitySingleton<MinimapIconRenderer>.GetRawInstance();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UnityEngine.Object FindRendererGame() => UnityEngine.Object.FindObjectOfType<MinimapIconRenderer>();

        /// <summary>AddComponent runs the icon's Awake and OnEnable, which registers it with the renderer.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Component BuildGame(GameObject go, ModMapIcon h, int category)
        {
            var icon = go.AddComponent<MinimapIcon>();
            icon.HideAll();
            icon.SetIcon(h.Sprite, (MinimapCategory)category);
            icon.SetClampToMinimap(h.Clamp);
            if (h.FollowTarget != null)
            {
                icon.SetIconTransform(h.FollowTarget);
                icon.SetAlwaysDirty(true);
                if (!h.FollowShown) icon.SetGlobalVisible(false);
            }
            if (h.Title != null || h.Description != null)
                icon.SetOverrideInfoData(new MinimapIconMapInfo(h.Title ?? "", h.Description ?? "", h.Sprite));
            return icon;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyGame(Component c, List<object> show)
        {
            var icon = (MinimapIcon)c;
            if (icon == null) return;
            icon.HideAll();
            foreach (var o in show) if (o is PlayerController pc && pc != null && pc.IsLocal()) icon.Show(pc);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void StopFollowGame(Component c, Transform own)
        {
            if (!(c is MinimapIcon icon) || icon == null) return;
            icon.SetIconTransform(own);
            icon.SetAlwaysDirty(false);
            icon.SetGlobalVisible(true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetGlobalVisibleGame(Component c, bool on)
        {
            if (c is MinimapIcon icon && icon != null) icon.SetGlobalVisible(on);
        }

        // ---- game sprites ----

        internal static Sprite GameSprite(string name)
        {
            if (!Ready || string.IsNullOrEmpty(name)) return null;
            string key = name.Trim().ToLowerInvariant();
            if (Sprites.TryGetValue(key, out var s) && s != null) return s;
            if (SpriteMissUntil.TryGetValue(key, out var until) && Time.unscaledTime < until) return null;   // a mod adding many icons
            try
            {
                switch (key)
                {
                    case "present": s = PresentSpriteGame(); break;
                    case "waypoint": s = WaypointSpriteGame(); break;
                    case "player": s = PlayerSpriteGame(); break;
                    default:
                        ModdingToolkitPlugin.LogSource?.LogOnce("map:sprite:" + key, $"[map] GameSprite(\"{name}\"): no such game icon (known: present, waypoint, player)");
                        return null;
                }
            }
            catch (Exception e) { Warn("sprite:" + key, $"GameSprite(\"{name}\"): " + e.Message); s = null; }
            if (s != null) { Sprites[key] = s; SpriteMissUntil.Remove(key); }   // a static reference also keeps it through the next world's asset clean-up
            else SpriteMissUntil[key] = Time.unscaledTime + 1f;
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Sprite PresentSpriteGame()
        {
            if (presentShowerSprite != null)
            {
                var shower = UnityEngine.Object.FindObjectOfType(GameTypes.Of(presentShowerSprite.DeclaringType));
                if (shower != null && presentShowerSprite.GetValue(shower) is Sprite a && a != null) return a;
            }
            if (presentManagerSprite != null)
            {
                var manager = UnityEngine.Object.FindObjectOfType(GameTypes.Of(presentManagerSprite.DeclaringType));
                if (manager != null && presentManagerSprite.GetValue(manager) is Sprite b && b != null) return b;
            }
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Sprite WaypointSpriteGame()
        {
            if (waypointSprite == null) return null;
            foreach (var p in Net.LocalPlayers)
                if (p.GameController is PlayerController pc && pc != null)
                {
                    var w = pc.GetComponent<PlayerControllerWaypoint>();
                    if (w != null && waypointSprite.GetValue(w) is Sprite s && s != null) return s;
                }
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Sprite PlayerSpriteGame()
        {
            foreach (var p in Net.LocalPlayers)
                if (p.GameController is PlayerController pc && pc != null)
                {
                    var s = pc.GetDefaultMinimapIcon();
                    if (s != null) return s;
                }
            return null;
        }

        private static void Warn(string key, string message) =>
            ModdingToolkitPlugin.LogSource?.LogOnce("map:" + key, "[map] " + message + " (logged once)");
    }
}
