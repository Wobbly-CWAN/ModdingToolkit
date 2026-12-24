// ToolkitSelfTest: checks for ModdingToolkit 0.4.4's map icon list and filters (toolkit-0.4.md, "Next for ModMap"). What the
// renderer draws from is read through MinimapIcon.GetMinimapIconData (the call the filter patches); what's on screen is
// checked by a pure test colour on the minimap and on the full map (the player's map canvas, opened as the map key does).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static readonly MethodInfo TapCondition = AccessTools.Method(typeof(UIPlayerBasedMapCanvas), "ClosestMinimapCondition", new[] { typeof(MinimapIcon) });
        private static ModMapFilter _atmFilter;
        private static readonly List<ModMapEntry> _addedAfterUnload = new List<ModMapEntry>();
        private static int _removedAfterUnload;
        private static bool _unloaded;

        /// <summary>Pixels near the colour in the viewport, outside its minimap corner when <paramref name="skipMinimap"/>.</summary>
        private IEnumerator ViewCounts(Camera cam, Color colour, bool skipMinimap, Action<int> got)
        {
            yield return Frames(3);
            Texture2D shot = null;
            yield return Capture(t => shot = t);
            var px = shot.GetPixels32();
            int w = shot.width, hgt = shot.height;
            var v = cam.rect;
            int x0 = Mathf.Clamp((int)(v.x * w), 0, w), x1 = Mathf.Clamp((int)((v.x + v.width) * w), 0, w);
            int y0 = Mathf.Clamp((int)(v.y * hgt), 0, hgt), y1 = Mathf.Clamp((int)((v.y + v.height) * hgt), 0, hgt);
            int mx = x0 + (int)(v.width * 0.25f * w), my = y0 + (int)(v.height * 0.45f * hgt);
            int r = (int)(colour.r * 255), g = (int)(colour.g * 255), b = (int)(colour.b * 255), n = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    if (skipMinimap && x < mx && y < my) continue;
                    var c = px[y * w + x];
                    if (Math.Abs(c.r - r) <= 90 && Math.Abs(c.g - g) <= 90 && Math.Abs(c.b - b) <= 90) n++;
                }
            UnityEngine.Object.Destroy(shot);
            got(n);
        }

        private static UIPlayerBasedMapCanvas MapCanvas(PlayerController pc) => pc ? pc.GetPlayerBasedUI()?.GetMapCanvas() : null;

        private IEnumerator OpenMap(PlayerController pc, bool open)
        {
            var canvas = MapCanvas(pc);
            if (!canvas) yield break;
            if (open) canvas.Show(); else canvas.Hide();
            yield return new WaitForSecondsRealtime(1.2f);
        }

        private static bool DataHidesFrom(MinimapIcon icon, PlayerController pc)
        {
            var d = icon.GetMinimapIconData();
            return !d.bGlobalVisible || ((int)d.playerVisibility & (int)PlayerVisibilityRenderer.GetPlayerMask(pc)) == 0;
        }

        private IEnumerator MapEntryChecks044()
        {
            if (!ModMap.Available) yield break;
            Check("map entries: available", ModMap.EntriesAvailable);
            if (!ModMap.EntriesAvailable) yield break;
            var pc = LocalPcs().FirstOrDefault();
            var p1 = Net.LocalPlayers.FirstOrDefault();
            var c0 = ModCameras.All.FirstOrDefault();
            if (pc == null || p1 == null || c0 == null) { Check("map entries: player 1 and its camera", false); yield break; }
            var cam = c0.Camera;

            // ---- the list ----
            var entries = ModMap.Entries;
            var registered = Registered().Where(i => i).ToList();
            Check("map entries: one entry per icon the renderer has", entries.Count == registered.Count && entries.Count > 50, $"{entries.Count} entries, {registered.Count} registered");
            var kinds = entries.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count());
            Info("map entries: kinds " + string.Join(", ", kinds.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value)));
            var others = entries.Where(e => e.Kind == ModMapIconKind.Other).Select(e => e.GameId ?? e.SpriteName ?? "?").ToList();
            if (others.Count > 0) Info("map entries: Other: " + string.Join(", ", others));
            var want = new[] { ModMapIconKind.Player, ModMapIconKind.Atm, ModMapIconKind.HouseForSale, ModMapIconKind.Shop, ModMapIconKind.Job, ModMapIconKind.Mission, ModMapIconKind.Museum };
            Check("map entries: the island's kinds are read (player, ATM, house for sale, shop, job, mission, museum)", want.All(k => kinds.ContainsKey(k)),
                "missing " + string.Join(", ", want.Where(k => !kinds.ContainsKey(k))));
            var atm = entries.FirstOrDefault(e => e.Kind == ModMapIconKind.Atm);
            Check("map entries: an ATM reads as the game names it, in the Shop category, with a title and a position",
                atm != null && atm.GameId == "Atm" && atm.Category == ModMapCategory.Shop && atm.InCategory(ModMapCategory.Shop) && !string.IsNullOrEmpty(atm.Title) && atm.Position != Vector3.zero,
                atm?.ToString() + $" id {atm?.GameId}, title {atm?.Title}, at {atm?.Position}");
            var keys = entries.Select(e => e.Key).ToList();
            Check("map entries: keys are unique, and the island's baked icons use their GUID", keys.Distinct().Count() == keys.Count && keys.Count(k => k.StartsWith("guid:")) > 50,
                $"{keys.Distinct().Count()} distinct of {keys.Count}, {keys.Count(k => k.StartsWith("guid:"))} GUIDs");
            var me = entries.FirstOrDefault(e => e.Kind == ModMapIconKind.Player && e.GameShows(p1));
            Check("map entries: player 1's marker is there and the game shows it to them", me != null, me?.ToString());

            // ---- a mod icon: it's in the list, with its handle ----
            var colour = new Color(1f, 0f, 1f);
            var fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            var at = pc.GetPlayerTransform().position + fwd * 25f;
            var added = new List<ModMapEntry>(); var removed = new List<ModMapEntry>();
            Action<ModMapEntry> onAdd = e => added.Add(e), onRemove = e => removed.Add(e);
            ModMap.EntryAdded += onAdd; ModMap.EntryRemoved += onRemove;
            int miniBase = 0, fullBase = 0;
            yield return MapCounts(cam, new[] { colour }, n => miniBase = n[0]);
            yield return OpenMap(pc, true);
            yield return ViewCounts(cam, colour, true, n => fullBase = n);
            yield return OpenMap(pc, false);
            var sprite = TestSprite(colour);
            var h = ModMap.Add(this, "filter test", at, sprite);
            yield return new WaitForSecondsRealtime(1.2f);
            var mine = added.FirstOrDefault(e => e.ModIcon == h);
            Check("map entries: EntryAdded comes for a new mod icon, as Kind Mod with its handle", mine != null && mine.Kind == ModMapIconKind.Mod && mine.GameId == null && mine.Key.StartsWith("mod:"),
                mine?.ToString() + " " + mine?.Key);
            var icon = GameIcon(sprite);
            if (mine == null || !icon) { ModMap.EntryAdded -= onAdd; ModMap.EntryRemoved -= onRemove; h.Dispose(); yield break; }

            // ---- a filter on it: gone from the minimap and the full map, and the game can't bring it back ----
            int miniShown = 0, fullShown = 0, miniHidden = 0, fullHidden = 0, miniForced = 0;
            yield return MapCounts(cam, new[] { colour }, n => miniShown = n[0]);
            yield return OpenMap(pc, true);
            yield return ViewCounts(cam, colour, true, n => fullShown = n);
            yield return Shot("map-entries-full-map-shown");
            yield return OpenMap(pc, false);
            bool hideMine = true;
            var f = ModMap.AddFilter(this, "hide the test icon", (e, p) => hideMine && e.ModIcon == h);
            Check("map entries: AddFilter gives an active filter; the icon is filtered for player 1, and the game alone would still show it",
                f.Active && f.Error == null && mine.IsFiltered(p1) && mine.GameShows(p1), f.ToString());
            yield return new WaitForSecondsRealtime(0.5f);
            Check("map entries: the renderer's copy hides it", DataHidesFrom(icon, pc));
            yield return MapCounts(cam, new[] { colour }, n => miniHidden = n[0]);
            yield return OpenMap(pc, true);
            yield return ViewCounts(cam, colour, true, n => fullHidden = n);
            yield return Shot("map-entries-full-map-filtered");
            icon.Show(pc); icon.SetGlobalVisible(true);
            yield return new WaitForSecondsRealtime(0.5f);
            yield return MapCounts(cam, new[] { colour }, n => miniForced = n[0]);
            yield return OpenMap(pc, false);
            Info($"map entries: test colour pixels: baselines minimap {miniBase}, full map {fullBase}; minimap shown {miniShown}, filtered {miniHidden}, after the game's Show {miniForced}; full map shown {fullShown}, filtered {fullHidden}");
            Check("map entries: a mod icon draws on the full map too (0.4.3's Add)", fullShown - fullBase >= 30, $"baseline {fullBase}, shown {fullShown}");
            Check("map entries: filtered, it's gone from the minimap and the full map", miniShown - miniBase >= 30 && miniHidden <= miniBase + 10 && fullShown - fullBase >= 30 && fullHidden <= fullBase + 10, $"minimap {miniShown} → {miniHidden}, full map {fullShown} → {fullHidden}");
            Check("map entries: the game's own Show can't undo a filter", miniForced <= miniBase + 10 && DataHidesFrom(icon, pc), miniForced.ToString());

            // ---- Refresh and Dispose bring it back ----
            hideMine = false; f.Refresh();
            yield return new WaitForSecondsRealtime(0.5f);
            int miniBack = 0;
            yield return MapCounts(cam, new[] { colour }, n => miniBack = n[0]);
            Check("map entries: after the rule changes, Refresh shows it again", !mine.IsFiltered(p1) && !DataHidesFrom(icon, pc) && miniBack - miniBase >= 30, miniBack.ToString());
            hideMine = true; f.Refresh();
            Check("map entries: Refresh hides it again", mine.IsFiltered(p1) && DataHidesFrom(icon, pc));
            f.Dispose();
            Check("map entries: Dispose ends the filter and the icon comes back", !f.Active && !mine.IsFiltered(p1) && !DataHidesFrom(icon, pc));

            // ---- a category of game icons, and the full map's tap ----
            var canvas = MapCanvas(pc);
            var atmIcon = atm != null ? (MinimapIcon)AccessTools.Field(typeof(ModMapEntry), "Icon").GetValue(atm) : null;
            bool TapOk() => canvas && atmIcon && TapCondition != null && (bool)TapCondition.Invoke(canvas, new object[] { atmIcon });
            bool tapBefore = TapOk();
            _atmFilter = ModMap.AddFilter(this, "hide ATMs", (e, p) => e.Kind == ModMapIconKind.Atm);
            var shop = entries.FirstOrDefault(e => e.Kind == ModMapIconKind.Shop);
            Check("map entries: a filter by kind hides every ATM from the renderer's copy, and nothing else",
                atmIcon && DataHidesFrom(atmIcon, pc) && entries.Where(e => e.Kind == ModMapIconKind.Atm).All(e => e.IsFiltered(p1)) && shop != null && !entries.Any(e => e.Kind != ModMapIconKind.Atm && e.IsFiltered(p1)),
                $"{entries.Count(e => e.IsFiltered(p1))} filtered");
            Check("map entries: a filtered icon can't be tapped on the full map", tapBefore && !TapOk(), $"before {tapBefore}, after {TapOk()}");

            // ---- the rules are asked again when an icon's category changes (the game's SetIcon, as jobs do) ----
            var byCategory = ModMap.AddFilter(this, "missions only", (e, p) => e.ModIcon == h && e.Category == ModMapCategory.Mission);
            bool before = mine.IsFiltered(p1);
            icon.SetIcon(icon.GetIconSprite(), MinimapCategory.Mission);
            yield return new WaitForSecondsRealtime(0.5f);
            bool after = mine.IsFiltered(p1) && DataHidesFrom(icon, pc) && mine.Category == ModMapCategory.Mission;
            icon.SetIcon(icon.GetIconSprite(), MinimapCategory.Gameplay);
            yield return new WaitForSecondsRealtime(0.5f);
            Check("map entries: a category change asks the rules again, both ways", !before && after && !mine.IsFiltered(p1) && !DataHidesFrom(icon, pc),
                $"before {before}, as a mission {after}, back {mine.IsFiltered(p1)}");
            byCategory.Dispose();

            // ---- a rule that throws: its filter ends and what it hid comes back ----
            bool explode = false;
            var bad = ModMap.AddFilter(this, "throws", (e, p) =>
            {
                if (explode && e.Kind == ModMapIconKind.Atm) throw new InvalidOperationException("selftest");
                return e.ModIcon == h;
            });
            bool hidBefore = mine.IsFiltered(p1);
            explode = true; bad.Refresh();
            Check("map entries: a rule that throws ends its filter with an Error, and what it hid comes back",
                hidBefore && !bad.Active && bad.Error != null && bad.Error.Contains("threw") && !mine.IsFiltered(p1) && !DataHidesFrom(icon, pc), $"hid {hidBefore}; {bad}");

            // ---- a rule that disposes its own filter leaves nothing hidden ----
            ModMapFilter self = null;
            self = ModMap.AddFilter(this, "ends itself", (e, p) => { if (e.ModIcon == h) { self?.Dispose(); return true; } return false; });
            self.Refresh();
            Check("map entries: a rule that disposes its own filter leaves nothing hidden", !self.Active && !mine.IsFiltered(p1) && !DataHidesFrom(icon, pc));

            // ---- reading Entries from an event handler or a rule is safe ----
            int seen = 0;
            var reader = ModMap.AddFilter(this, "reads the list", (e, p) => { seen = ModMap.Entries.Count; return false; });
            Check("map entries: a rule may read Entries", reader.Active && seen > 0, $"{seen}; {reader}");
            reader.Dispose();

            // ---- EntryRemoved ----
            h.Dispose();
            yield return new WaitForSecondsRealtime(1.2f);
            Check("map entries: EntryRemoved comes when a mod icon goes; the entry turns inactive", removed.Contains(mine) && !mine.Active, mine.ToString());
            ModMap.EntryAdded -= onAdd; ModMap.EntryRemoved -= onRemove;
            // _atmFilter stays on: the split-screen and reload checks use it. So does this: the old world's icons must not
            // come back as new entries while the next world loads.
            ModWorld.Unloading += k => { _unloaded = true; _addedAfterUnload.Clear(); _removedAfterUnload = 0; };
            ModMap.EntryAdded += e => { if (_unloaded) _addedAfterUnload.Add(e); };
            ModMap.EntryRemoved += e => { if (_unloaded) _removedAfterUnload++; };
        }

        private IEnumerator MapEntrySplitChecks044()
        {
            if (!ModMap.EntriesAvailable) yield break;
            var p1 = Net.LocalPlayers.FirstOrDefault();
            var pc1 = LocalPcs().FirstOrDefault();
            var c0 = ModCameras.All.FirstOrDefault();
            if (p1 == null || pc1 == null || c0 == null) { Check("map entries split: player 1 and its camera", false); yield break; }
            var colour = new Color(1f, 0f, 1f);
            var fwd = Vector3.ProjectOnPlane(c0.Camera.transform.forward, Vector3.up).normalized;
            var sprite = TestSprite(colour);
            var h = ModMap.Add(this, "split filter test", pc1.GetPlayerTransform().position + fwd * 25f, sprite);
            var placedAt = pc1.GetPlayerTransform().position;
            var joined = new Outcome();
            yield return JoinLocalPlayer(joined);
            if (!joined.Ok || LastJoined == null) { Check("map entries split: a second local player joins", false); h.Dispose(); yield break; }
            var pc2 = LastJoined;
            yield return BesidePlayer1(pc1, pc2, "map entries split");
            var p2 = Net.LocalPlayers.FirstOrDefault(p => !p.Equals(p1));
            var cams = ModCameras.All.ToList();
            var cam1 = cams.FirstOrDefault(c => c.Player != null && c.Player.Equals(p1))?.Camera;
            var cam2 = cams.FirstOrDefault(c => c.Player != null && p2 != null && c.Player.Equals(p2))?.Camera;
            yield return new WaitForSecondsRealtime(1.2f);
            var entry = ModMap.Entries.FirstOrDefault(e => e.ModIcon == h);
            var icon = GameIcon(sprite);
            if (p2 == null || cam1 == null || cam2 == null || entry == null || !icon)
                Check("map entries split: both players, their cameras and the icon's entry", false, $"p2 {p2 != null}, cams {cam1 != null}/{cam2 != null}, entry {entry != null}");
            else
            {
                Check("map entries split: a filter that joined before player 2 also runs for them (ATMs hidden from both)",
                    _atmFilter != null && _atmFilter.Active && ModMap.Entries.Where(e => e.Kind == ModMapIconKind.Atm).All(e => e.IsFiltered(p1) && e.IsFiltered(p2)));
                int b1 = 0, b2 = 0;
                yield return MapCounts(cam1, new[] { colour }, n => b1 = n[0]);
                yield return MapCounts(cam2, new[] { colour }, n => b2 = n[0]);
                var f = ModMap.AddFilter(this, "hide from player 2", (e, p) => e.ModIcon == h && p.Equals(p2));
                yield return new WaitForSecondsRealtime(0.5f);
                int s1 = 0, s2 = 0;
                yield return MapCounts(cam1, new[] { colour }, n => s1 = n[0]);
                yield return MapCounts(cam2, new[] { colour }, n => s2 = n[0]);
                yield return Shot("map-entries-split-p2-filtered");
                Info($"map entries split: test colour pixels, both shown {b1}/{b2}, player 2 filtered {s1}/{s2}");
                Check("map entries split: a filter for player 2 hides it from their data only",
                    entry.IsFiltered(p2) && !entry.IsFiltered(p1) && DataHidesFrom(icon, pc2) && !DataHidesFrom(icon, pc1),
                    $"data {entry.IsFiltered(p2)}/{!entry.IsFiltered(p1)}/{DataHidesFrom(icon, pc2)}/{!DataHidesFrom(icon, pc1)}");
                float moved1 = (pc1.GetPlayerTransform().position - placedAt).magnitude;
                string px = $"pixels {b1}/{b2} → {s1}/{s2}, player 1 moved {moved1:0.0} m since the icon was placed";
                if (b1 < 30 || b2 < 30)
                    Skip("map entries split: a filter for player 2 hides it from their view only", "world: the icon wasn't on both minimaps before the filter, so there's nothing to measure; " + px);
                else
                    Check("map entries split: a filter for player 2 hides it from their view only", s1 >= 30 && s2 <= 5, px);
                f.Dispose();
            }
            var dropped = new Outcome();
            yield return DropLocalPlayer(dropped);
            Check("map entries split: the second player drops out", dropped.Ok);
            h.Dispose();
        }

        private IEnumerator MapEntryReloadChecks044()
        {
            if (!ModMap.EntriesAvailable || _atmFilter == null) yield break;
            if (!_worldReloaded) { Skip("map entries after a world load: entries and filters across the unload and the next load", "the world didn't load again: time on a reload stopped before it"); _atmFilter.Dispose(); _atmFilter = null; yield break; }
            yield return new WaitForSecondsRealtime(1.2f);
            var goneList = _addedAfterUnload.Where(e => !e.Active).ToList();
            int gone = goneList.Count;
            int live = ModMap.Entries.Count;
            Info($"map entries: since the world unloaded, {_addedAfterUnload.Count} added ({gone} of them gone again), {_removedAfterUnload} removed; {live} now; gone: {string.Join(", ", goneList.Take(12).Select(e => e.ToString()))}");
            Check("map entries: across a world load, the old world's icons don't come back as entries (EntryAdded only for the new world)",
                _unloaded && _addedAfterUnload.Count > 50 && gone <= Math.Max(5, live / 10), $"{_addedAfterUnload.Count} added, {gone} gone, {_removedAfterUnload} removed, {live} now");
            var pc = LocalPcs().FirstOrDefault();
            var p1 = Net.LocalPlayers.FirstOrDefault();
            var atms = ModMap.Entries.Where(e => e.Kind == ModMapIconKind.Atm).ToList();
            var field = AccessTools.Field(typeof(ModMapEntry), "Icon");
            Check("map entries: a filter lasts across a world load and hides the new world's icons",
                _atmFilter.Active && atms.Count > 0 && p1 != null && pc && atms.All(e => e.IsFiltered(p1) && DataHidesFrom((MinimapIcon)field.GetValue(e), pc)),
                $"{atms.Count} ATMs, filter {_atmFilter}");
            _atmFilter.Dispose();
            Check("map entries: after Dispose the ATMs come back", atms.All(e => !e.IsFiltered(p1)));
            _atmFilter = null;
        }
    }
}
