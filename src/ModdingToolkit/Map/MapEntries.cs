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
    /// What's behind <see cref="ModMap.Entries"/> and <see cref="ModMap.AddFilter"/> (knowledge/toolkit-0.4.md, "Next for
    /// ModMap"). The renderer copies every registered icon's MinimapIconData through MinimapIcon.GetMinimapIconData every
    /// 3rd frame, and both the minimap and the full map draw from those copies; a postfix there clears the hidden players'
    /// bits in the copy, so the game's own Show, SetVisibility and category writes (which change the icon's fields) can't
    /// undo a filter. The full map's tap reads the fields, so a second postfix covers ClosestMinimapCondition. Both methods
    /// are the same on 0.9.6.5 to 1.2.
    /// </summary>
    internal static class MapEntries
    {
        internal static bool Ready;
        private sealed class RefEq : IEqualityComparer<Component>
        {
            public bool Equals(Component a, Component b) => ReferenceEquals(a, b);
            public int GetHashCode(Component c) => RuntimeHelpers.GetHashCode(c);
        }

        private static readonly Dictionary<Component, ModMapEntry> ByIcon = new Dictionary<Component, ModMapEntry>(new RefEq());
        private static readonly List<ModMapEntry> Order = new List<ModMapEntry>();
        private static readonly HashSet<string> Keys = new HashSet<string>();
        private static readonly List<ModMapFilter> Filters = new List<ModMapFilter>();
        private static readonly int[] CategoryOrder = new int[7];       // ModMapCategory → the game's flag (from MapFeature)
        private static FieldInfo iconsField, infoDataField;
        private static object lastRenderer;
        private static float nextTick;
        private static string playersSeen = "";
        private static int mainThread;
        private static IReadOnlyList<ModMapEntry> snapshot = new ModMapEntry[0];
        // busy: inside a sync or a rule; a mod reading Entries there gets the snapshot, so nothing changes the lists under a
        // loop and no event fires inside the renderer's update. syncedFrame: at most one sync a frame.
        private static int busy, syncedFrame = -1;
        // The renderer that was current when the world unloaded. The old scene keeps drawing while the next one loads; its
        // icons aren't tracked again, so no event or rule sees a world that has ended.
        private static object deadRenderer;

        internal static event Action<ModMapEntry> Added, Removed;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!MapFeature.Ready) throw new InvalidOperationException("needs the map icons feature");
            mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            for (int i = 0; i < CategoryOrder.Length; i++) CategoryOrder[i] = MapFeature.CategoryValue(i);
            Patch();
            Ready = true;
            ModdingToolkitPlugin.LogSource?.LogInfo("[map] on: listing and filtering the map's icons");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Patch()
        {
            iconsField = GameMembers.Field(typeof(MinimapIconRenderer), "icons") ?? throw new MissingFieldException("MinimapIconRenderer", "icons");
            if (!typeof(GameIconList).IsAssignableFrom(iconsField.FieldType)) throw new MissingFieldException("MinimapIconRenderer", "icons (List<MinimapIcon>)");
            infoDataField = GameMembers.Field(typeof(MinimapIcon), "infoData");   // optional: only GameId reads it
            var data = AccessTools.Method(typeof(MinimapIcon), "GetMinimapIconData", Type.EmptyTypes) ?? throw new MissingMethodException("MinimapIcon", "GetMinimapIconData");
            if (data.ReturnType != typeof(MinimapIconData)) throw new MissingMethodException("MinimapIcon", "GetMinimapIconData (MinimapIconData)");
            var tap = AccessTools.Method(typeof(UIPlayerBasedMapCanvas), "ClosestMinimapCondition", new[] { typeof(MinimapIcon) }) ?? throw new MissingMethodException("UIPlayerBasedMapCanvas", "ClosestMinimapCondition");
            if (AccessTools.Method(typeof(UIPlayerBasedCanvas), "GetPlayerController", Type.EmptyTypes) == null) throw new MissingMethodException("UIPlayerBasedCanvas", "GetPlayerController");
            Need(typeof(MinimapIcon), "IsVisible", typeof(PlayerController));
            Need(typeof(MinimapIcon), "IsGlobalVisible");
            Need(typeof(MinimapIcon), "IsOverrideCategoryVisibility");
            Need(typeof(MinimapIcon), "GetIconPosition");
            Need(typeof(MinimapIconRenderer), "IsShowingCategory", typeof(PlayerController), typeof(MinimapCategory));
            Need(typeof(PlayerVisibilityRenderer), "GetPlayerMask", typeof(int));
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".map");
            try
            {
                harmony.Patch(data, postfix: new HarmonyMethod(AccessTools.Method(typeof(MapEntries), nameof(DataPostfix))));
                harmony.Patch(tap, postfix: new HarmonyMethod(AccessTools.Method(typeof(MapEntries), nameof(TapPostfix))));
            }
            catch { try { harmony.UnpatchSelf(); } catch { } throw; }
        }

        private static void Need(Type t, string name, params Type[] args)
        {
            if (AccessTools.Method(t, name, args) == null) throw new MissingMethodException(t.Name, name);
        }

        private static bool OnMain => System.Threading.Thread.CurrentThread.ManagedThreadId == mainThread;

        // ---- the public side ----

        internal static IReadOnlyList<ModMapEntry> Entries()
        {
            if (!Ready) return new ModMapEntry[0];
            if (OnMain) SyncIfStale();
            return snapshot;
        }

        internal static void Subscribe(bool add, Action<ModMapEntry> handler, bool removed)
        {
            if (handler == null) return;
            if (removed) { if (add) Removed += handler; else Removed -= handler; }
            else { if (add) Added += handler; else Added -= handler; }
        }

        internal static ModMapFilter AddFilter(PluginBase mod, string name, Func<ModMapEntry, ModPlayer, bool> hide)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var f = new ModMapFilter(mod, name, hide);
            if (!Ready) { f.Error = "map filters aren't available on this game version"; return f; }
            if (hide == null) { f.Error = "no rule given"; return f; }
            f.Added = true;
            Filters.Add(f);
            SyncIfStale();
            Apply(f);
            return f;
        }

        internal static void Refresh(ModMapFilter f)
        {
            if (!f.Added) return;
            SyncIfStale();
            Apply(f);
        }

        /// <summary>Asks one filter's rule about every entry.</summary>
        private static void Apply(ModMapFilter f)
        {
            var players = Net.LocalPlayers;
            busy++;
            try { foreach (var e in Order.ToArray()) { if (!f.Added) break; EvaluateOne(e, f, players); Combine(e, players); } }
            finally { busy--; }
        }

        internal static void RemoveFilter(ModMapFilter f)
        {
            if (!f.Added) return;
            f.Added = false;
            Filters.Remove(f);
            var players = Net.LocalPlayers;
            foreach (var e in Order) if (e.ByFilter.Remove(f)) Combine(e, players);
        }

        // ---- tracking ----

        /// <summary>From the plugin's Update: twice a second while anyone listens or filters, the list is brought up to date.</summary>
        internal static void Tick()
        {
            if (!Ready || Time.unscaledTime < nextTick) return;
            if (Filters.Count == 0 && Added == null && Removed == null && Order.Count == 0) return;
            nextTick = Time.unscaledTime + 0.5f;
            SyncIfStale();
        }

        private static void SyncIfStale()
        {
            if (busy > 0 || Time.frameCount == syncedFrame) return;
            syncedFrame = Time.frameCount;
            var added = new List<ModMapEntry>(); var removed = new List<ModMapEntry>();
            busy++;
            try { Sync(added, removed); }
            catch (Exception e) { Warn("sync", "listing the map's icons: " + e.Message); }
            finally { busy--; }
            foreach (var e in removed) Raise(Removed, e, "ModMap.EntryRemoved");
            foreach (var e in added) Raise(Added, e, "ModMap.EntryAdded");
        }

        /// <summary>The old world's renderer while the next world loads.</summary>
        private static bool Dead(object r)
        {
            if (deadRenderer == null || r == null || !ReferenceEquals(r, deadRenderer)) return false;
            if (WorldEvents.Ready && !WorldEvents.Loading) { deadRenderer = null; return false; }   // the same renderer serves the new world
            return true;
        }

        /// <summary>Diffs the renderer's list against what's known, re-reads changed icons, re-asks the rules on a player change.</summary>
        private static void Sync(List<ModMapEntry> added, List<ModMapEntry> removed)
        {
            var list = IconsGame(out var r);
            if (Dead(r)) { list = null; r = null; }
            if (!ReferenceEquals(r, lastRenderer)) { if (lastRenderer != null) DropAll(removed); lastRenderer = r; }
            var players = Net.LocalPlayers;
            string seen = Signature(players);
            bool newPlayers = seen != playersSeen;
            playersSeen = seen;
            var present = new HashSet<Component>(new RefEq());
            if (list != null)
                foreach (var c in list)
                {
                    if (c == null) continue;
                    present.Add(c);
                    if (!ByIcon.TryGetValue(c, out var e)) Track(c, players);
                    else if (Changed(e)) { Read(e); EvaluateAll(e, players); }
                    else if (newPlayers) EvaluateAll(e, players);
                }
            for (int i = Order.Count - 1; i >= 0; i--)
            {
                var e = Order[i];
                if (e.Icon != null && present.Contains(e.Icon)) continue;
                Drop(e, removed);
            }
            var snap = new List<ModMapEntry>(Order.Count);
            foreach (var e in Order) snap.Add(e);
            snapshot = snap;
            foreach (var e in snap)
                if (!e.Announced) { e.Announced = true; added.Add(e); }
        }

        private static ModMapEntry Track(Component c, IReadOnlyList<ModPlayer> players)
        {
            var e = new ModMapEntry(c);
            e.ModIconValue = MapFeature.HandleFor(c);
            Read(e);
            e.KeyValue = MakeKey(e);
            ByIcon[c] = e;
            Order.Add(e);
            EvaluateAll(e, players);
            return e;
        }

        private static void Drop(ModMapEntry e, List<ModMapEntry> removed)
        {
            e.Live = false;
            ByIcon.Remove(e.Icon);
            Order.Remove(e);
            if (e.KeyValue != null) Keys.Remove(e.KeyValue);
            if (e.Announced) removed.Add(e);
        }

        private static void DropAll(List<ModMapEntry> removed)
        {
            foreach (var e in Order.ToArray()) Drop(e, removed);
            Keys.Clear();
        }

        /// <summary>From the world events at unload, after MapFeature's: every entry ends with its world.</summary>
        internal static void EndAllForUnload()
        {
            if (!Ready) return;
            try { deadRenderer = lastRenderer ?? RendererGame(); } catch { deadRenderer = lastRenderer; }
            lastRenderer = null;
            var removed = new List<ModMapEntry>();
            DropAll(removed);
            snapshot = new ModMapEntry[0];
            syncedFrame = -1;
            foreach (var e in removed) Raise(Removed, e, "ModMap.EntryRemoved");
        }

        private static string Signature(IReadOnlyList<ModPlayer> players)
        {
            var sb = new StringBuilder();
            foreach (var p in players) sb.Append(p.NetworkId).Append(':').Append(p.LocalPlayerId).Append(' ');
            return sb.ToString();
        }

        // ---- the rules ----

        private static void EvaluateAll(ModMapEntry e, IReadOnlyList<ModPlayer> players)
        {
            if (Filters.Count == 0 && e.ByFilter.Count == 0) return;
            busy++;
            try { foreach (var f in Filters.ToArray()) if (f.Added) EvaluateOne(e, f, players); }
            finally { busy--; }
            Combine(e, players);
        }

        private static void EvaluateOne(ModMapEntry e, ModMapFilter f, IReadOnlyList<ModPlayer> players)
        {
            int mask = 0;
            foreach (var p in players)
            {
                if (p == null || !p.IsLocal || p.LocalPlayerId < 0 || p.LocalPlayerId > 3) continue;
                bool hide;
                try { hide = f.Rule(e, p); }
                catch (Exception ex)
                {
                    f.Error = "its rule threw: " + ex.Message;
                    ModSafe.Report(f.Mod, "map filter " + f.Name, ex);
                    RemoveFilter(f);
                    return;
                }
                if (hide) mask |= 1 << p.LocalPlayerId;
            }
            if (!f.Added) { e.ByFilter.Remove(f); return; }   // the rule disposed its own filter
            if (mask != 0) e.ByFilter[f] = mask; else e.ByFilter.Remove(f);
        }

        /// <summary>Hiding wins: the bits every filter sets, and what the game's copy loses.</summary>
        private static void Combine(ModMapEntry e, IReadOnlyList<ModPlayer> players)
        {
            int hidden = 0;
            foreach (var m in e.ByFilter.Values) hidden |= m;
            e.HiddenLocal = hidden;
            int all = 0;
            foreach (var p in players) if (p != null && p.IsLocal && p.LocalPlayerId >= 0 && p.LocalPlayerId <= 3) all |= 1 << p.LocalPlayerId;
            e.AllHidden = hidden != 0 && (hidden & all) == all;
            e.GameHideMask = hidden == 0 ? 0 : GameMask(hidden);
        }

        // ---- reading an icon ----

        private static void Read(ModMapEntry e)
        {
            ReadGame(e);
            e.KindValue = Classify(e);
        }

        private static ModMapIconKind Classify(ModMapEntry e)
        {
            if (e.ModIconValue != null) return ModMapIconKind.Mod;
            int c = e.GameCategory;
            bool Has(int i) => (c & CategoryOrder[i]) != 0;   // ModMapCategory index
            string id = e.GameIdValue ?? "";
            var go = e.Go;
            if (go == null) return ModMapIconKind.Other;
            if (Has((int)ModMapCategory.Waypoint)) return ModMapIconKind.Waypoint;
            if (Has((int)ModMapCategory.ActiveJob) && !Has((int)ModMapCategory.Jobs)) return ModMapIconKind.ActiveJob;
            if (Up(go, "TreasureSpot")) return ModMapIconKind.Treasure;
            if (On(go, "Pet")) return ModMapIconKind.Pet;
            // The wizard's missing presents: root objects the game names "Missing Present", in the Mission category.
            if (go.name == "Missing Present" || Up(go, "PresentManager")) return ModMapIconKind.Present;
            if (Has((int)ModMapCategory.Player))
            {
                if (On(go, "PlayerController")) return ModMapIconKind.Player;
                if (Up(go, "BuyableHouse")) return ModMapIconKind.House;
                return ModMapIconKind.Vehicle;
            }
            if (id.StartsWith("Atm", StringComparison.OrdinalIgnoreCase)) return ModMapIconKind.Atm;
            if (id.StartsWith("HouseForSale", StringComparison.OrdinalIgnoreCase) || (e.SpriteRef != null && e.SpriteRef.name.IndexOf("For Sale", StringComparison.OrdinalIgnoreCase) >= 0)) return ModMapIconKind.HouseForSale;
            if (On(go, "Wardrobe") || id.StartsWith("Wardrobe", StringComparison.OrdinalIgnoreCase)) return ModMapIconKind.Wardrobe;
            if (id.StartsWith("Museum", StringComparison.OrdinalIgnoreCase) || id.StartsWith("SpaceMuseum", StringComparison.OrdinalIgnoreCase)) return ModMapIconKind.Museum;
            if (id.StartsWith("TravelTo", StringComparison.OrdinalIgnoreCase) || On(go, "WobblySceneTransition")) return ModMapIconKind.Travel;
            if (On(go, "PlayerTrain")) return ModMapIconKind.Vehicle;
            if (Has((int)ModMapCategory.Mission) || UpPrefix(go, "WorldMission")) return ModMapIconKind.Mission;
            if (Has((int)ModMapCategory.Jobs) || id.IndexOf("_Job", StringComparison.OrdinalIgnoreCase) >= 0) return ModMapIconKind.Job;
            if (Has((int)ModMapCategory.Shop)) return ModMapIconKind.Shop;
            return ModMapIconKind.Other;
        }

        /// <summary>A component of that type name, or a subclass of it, on the object or up to five parents.</summary>
        private static bool Up(GameObject go, string type)
        {
            var t = go.transform;
            for (int i = 0; t != null && i < 6; i++, t = t.parent) if (On(t.gameObject, type)) return true;
            return false;
        }

        /// <summary>
        /// A component of that type name or a subclass on the object itself. GetComponent(string) matches the exact type only,
        /// and the island's player is a FreemodePlayerController.
        /// </summary>
        private static bool On(GameObject go, string type)
        {
            foreach (var c in go.GetComponents<Component>())
                for (var ty = c != null ? c.GetType() : null; ty != null && ty != typeof(MonoBehaviour); ty = ty.BaseType)
                    if (ty.Name == type) return true;
            return false;
        }

        private static bool UpPrefix(GameObject go, string prefix)
        {
            var t = go.transform;
            for (int i = 0; t != null && i < 6; i++, t = t.parent)
                foreach (var c in t.GetComponents<MonoBehaviour>())
                    if (c != null && c.GetType().Name.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>The icon's GUID when the game gave it one (baked island icons), else its path, made unique by position.</summary>
        private static string MakeKey(ModMapEntry e)
        {
            string k;
            if (e.ModIconValue != null) k = "mod:" + Callbacks.Name(e.ModIconValue.Mod) + "/" + e.ModIconValue.Name;
            else
            {
                string guid = GuidGame(e.Go);
                if (!string.IsNullOrEmpty(guid)) k = "guid:" + guid;
                else
                {
                    var sb = new StringBuilder();
                    for (var t = e.Go.transform; t != null; t = t.parent) sb.Insert(0, "/" + t.name + SameNameIndex(t));
                    k = "path:" + e.Go.scene.name + sb;
                }
            }
            if (Keys.Contains(k))
            {
                var p = e.Go.transform.position;
                k += $"@{Mathf.RoundToInt(p.x)},{Mathf.RoundToInt(p.z)}";
                for (int n = 2; Keys.Contains(k); n++) k = k.Split('#')[0] + "#" + n;
            }
            Keys.Add(k);
            return k;
        }

        /// <summary>"[n]" when the parent has more than one child of that name: the scene file's order, the same every session.</summary>
        private static string SameNameIndex(Transform t)
        {
            var parent = t.parent;
            if (parent == null) return "";
            int index = -1, count = 0;
            for (int i = 0; i < parent.childCount; i++)
            {
                var c = parent.GetChild(i);
                if (c.name != t.name) continue;
                if (c == t) index = count;
                count++;
            }
            return count > 1 ? "[" + index + "]" : "";
        }

        private static bool Changed(ModMapEntry e) => ChangedGame(e);

        internal static ModMapCategory PrimaryCategory(int flags)
        {
            for (int i = 0; i < CategoryOrder.Length; i++) if ((flags & CategoryOrder[i]) != 0) return (ModMapCategory)i;
            return ModMapCategory.Gameplay;
        }

        internal static bool InCategory(int flags, ModMapCategory c) => (int)c >= 0 && (int)c < CategoryOrder.Length && (flags & CategoryOrder[(int)c]) != 0;

        // ---- game calls (only these touch game types) ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object RendererGame()
        {
            var r = UnitySingleton<MinimapIconRenderer>.GetRawInstance();
            return r != null ? r : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameIconList IconsGame(out object renderer)
        {
            var r = UnitySingleton<MinimapIconRenderer>.GetRawInstance();
            if (r == null) r = MapFeature.FoundRenderer() as MinimapIconRenderer;
            renderer = r != null ? r : null;
            return r != null ? iconsField.GetValue(r) as GameIconList : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadGame(ModMapEntry e)
        {
            var icon = (MinimapIcon)e.Icon;
            e.GameCategory = (int)icon.GetMinimapCategory();
            e.SpriteRef = icon.GetIconSprite();
            e.Texture = e.SpriteRef != null ? e.SpriteRef.texture : null;
            e.SpriteUv = SpriteUvOf(e.SpriteRef);
            if (e.ModIconValue != null) { e.GameIdValue = null; return; }
            string id = null;
            if (infoDataField != null && infoDataField.GetValue(icon) is UnityEngine.Object asset && asset != null)
            {
                id = asset.name;
                const string end = "_MinimapIconMapInfoData";
                if (id.EndsWith(end, StringComparison.Ordinal)) id = id.Substring(0, id.Length - end.Length).TrimEnd('_');
            }
            if (string.IsNullOrEmpty(id) && e.SpriteRef != null)
            {
                id = e.SpriteRef.name;
                const string start = "Minimap Icons_";
                if (id.StartsWith(start, StringComparison.Ordinal)) id = id.Substring(start.Length);
            }
            e.GameIdValue = string.IsNullOrEmpty(id) ? null : id;
        }

        private static Vector4 SpriteUvOf(Sprite s)
        {
            if (s == null) return Vector4.zero;
            var r = s.textureRect;
            return new Vector4(r.x, r.y, r.width, r.height);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ChangedGame(ModMapEntry e)
        {
            var icon = (MinimapIcon)e.Icon;
            if (icon == null) return false;
            return (int)icon.GetMinimapCategory() != e.GameCategory || !ReferenceEquals(icon.GetIconSprite(), e.SpriteRef);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string GuidGame(GameObject go)
        {
            var g = go.GetComponent<GUIDComponent>();
            return g != null ? g.GetGUIDString() : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int GameMask(int localBits)
        {
            int m = 0;
            for (int i = 0; i < 4; i++) if ((localBits & (1 << i)) != 0) m |= (int)PlayerVisibilityRenderer.GetPlayerMask(i);
            return m;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string TitleOf(ModMapEntry e)
        {
            try { var info = ((MinimapIcon)e.Icon).GetInfoData(); return info != null ? info.GetTitle() : null; }
            catch (Exception ex) { Warn("title", "reading an icon's title: " + ex.Message); return null; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Vector3 PositionOf(ModMapEntry e)
        {
            try { return ((MinimapIcon)e.Icon).GetIconPosition(); }
            catch (Exception ex) { Warn("position", "reading an icon's position: " + ex.Message); return e.Go != null ? e.Go.transform.position : Vector3.zero; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool GameShows(ModMapEntry e, ModPlayer p)
        {
            try
            {
                if (!(p.GameController is PlayerController pc) || pc == null) return false;
                var icon = (MinimapIcon)e.Icon;
                if (!icon.IsGlobalVisible() || !icon.IsVisible(pc)) return false;
                if (icon.IsOverrideCategoryVisibility()) return true;
                var r = UnitySingleton<MinimapIconRenderer>.GetRawInstance();
                return r != null && r.IsShowingCategory(pc, icon.GetMinimapCategory());
            }
            catch (Exception ex) { Warn("shows", "reading what the game shows: " + ex.Message); return false; }
        }

        // ---- the patches (main thread) ----

        /// <summary>Every icon's copy for the renderer, every 3rd frame: the hidden players lose their bits.</summary>
        private static void DataPostfix(MinimapIcon __instance, ref MinimapIconData __result)
        {
            if (Filters.Count == 0) return;
            try
            {
                if (!ByIcon.TryGetValue(__instance, out var e))
                {
                    if (__instance == null || busy > 0 || deadRenderer != null && Dead(RendererGame())) return;
                    // Only registered icons get here, so it's on this world's map. Announced at the next tick: no mod
                    // events inside the renderer's loop. The rules run here, so a new icon never shows unfiltered.
                    busy++;
                    try { e = Track(__instance, Net.LocalPlayers); } finally { busy--; }
                }
                else if (!ReferenceEquals(__result.texture, e.Texture) || (int)__result.category != e.GameCategory)
                {
                    Read(e); EvaluateAll(e, Net.LocalPlayers);
                }
                if (e.GameHideMask == 0) return;
                __result.playerVisibility &= ~(PlayerVisibility)e.GameHideMask;
                if (e.AllHidden) __result.bGlobalVisible = false;
            }
            catch (Exception ex) { Warn("postfix", "filtering an icon: " + ex.Message); }
        }

        /// <summary>The full map's tap: an icon hidden from that map's player can't be picked.</summary>
        private static void TapPostfix(UIPlayerBasedMapCanvas __instance, MinimapIcon minimapIcon, ref bool __result)
        {
            if (!__result || Filters.Count == 0 || minimapIcon == null || __instance == null) return;
            try
            {
                var player = __instance.GetPlayerController();
                if (player == null || !ByIcon.TryGetValue(minimapIcon, out var e) || e.HiddenLocal == 0) return;
                int id = player.GetLocalPlayerid();
                if (id >= 0 && id <= 3 && (e.HiddenLocal & (1 << id)) != 0) __result = false;
            }
            catch (Exception ex) { Warn("tap", "filtering a map tap: " + ex.Message); }
        }

        private static void Raise(Action<ModMapEntry> ev, ModMapEntry e, string what)
        {
            if (ev == null) return;
            foreach (var d in ev.GetInvocationList())
            {
                try { ((Action<ModMapEntry>)d)(e); }
                catch (Exception ex) { ModdingToolkitPlugin.LogSource?.LogError($"[{WorldEvents.Owner(d)}] {what} handler failed: {ex}"); }
            }
        }

        private static void Warn(string key, string message) =>
            ModdingToolkitPlugin.LogSource?.LogOnce("map:" + key, "[map] " + message + " (logged once)");
    }
}
