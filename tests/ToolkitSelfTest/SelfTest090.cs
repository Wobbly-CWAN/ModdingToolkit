// 0.9.0, the empty world (only with Only = empty: it takes about 10 minutes). One source for both editions; this PC is the
// host or plays alone, starts on the island, and should use a copy with a filled save: the save's contents are compared.
// A plain-game friend may be joined; nothing here needs one.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private bool EmptyWanted => (_only?.Value ?? "").Contains("empty");

        private readonly List<string> _e9Events = new List<string>();
        private float _e9Arrived;

        private IEnumerator EmptyWorld090()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority || ModWorld.Kind != WorldKind.Island) { Check("empty: a local player on the island, on the authority", false, ModWorld.Kind.ToString()); yield break; }
            yield return WaitFor(() => ModEmptyWorld.Available, 30f);
            Check("empty: the game has the empty world", ModEmptyWorld.Available);
            if (!ModEmptyWorld.Available) yield break;

            var left = ModEmptyWorld.Leave(this);
            Check("empty: Leave on the island is NotHere", !left.Started && left.Status == ModWorldTripStatus.NotHere && left.Reason == "You aren't in the empty world.", $"{left.Status}, {left.Reason}");
            Check("empty: Go and Leave without a mod throw", Lt8Throws(() => ModEmptyWorld.Go(null)) && Lt8Throws(() => ModEmptyWorld.Leave(null)));
            Check("empty: the island is playable", ModWorld.IsPlayable);

            var setting = _wc.Bind("St090", "Value", 0, "Self-test: the empty world can't change it.");
            setting.Value = 1;
            var store = ModWorldStore.For(this, Guid + ".st090", t => ModWorldStoreVerdict.Good);
            yield return Wait(3f);

            Action<WorldKind> loaded = k => _e9Events.Add($"L {k} {ModWorld.Kind}");
            Action<WorldKind> unloading = k => _e9Events.Add($"U {k} {ModWorld.Kind}");
            ModWorld.Loaded += loaded;
            ModWorld.Unloading += unloading;
            int money = p.Money ?? 0;
            try
            {
                var before = SaveContents090();
                for (int trip = 1; trip <= 3; trip++)
                {
                    yield return Trip090(false, trip);
                    if (ModWorld.Kind != WorldKind.Empty) yield break;
                    p = Net.LocalPlayers.FirstOrDefault();
                    if (trip == 1)
                    {
                        _e9Arrived = Time.realtimeSinceStartup;
                        yield return Wait(10f);
                    }
                    var arrival = trip == 1 ? SaveContents090() : null;
                    if (trip == 1)
                    {
                        if (before == null) Skip("empty: the save's contents", "not read on Game Pass");
                        else Info("empty: save, the island to arrival (the island's own save on the way): " + Differences090(before, arrival, out _));
                    }
                    var made = new List<GameObject>();
                    yield return Rules090(p, setting, store, trip == 1);
                    yield return Things090(p, made, trip == 1 ? 100 : 3);
                    if (trip == 1)
                    {
                        while (Time.realtimeSinceStartup - _e9Arrived < 360f)
                        {
                            Info($"empty: waiting for the game's autosave, {360f - (Time.realtimeSinceStartup - _e9Arrived):F0} s left");
                            yield return Wait(Mathf.Min(60f, 360f - (Time.realtimeSinceStartup - _e9Arrived)) + 0.1f);
                        }
                        if (arrival != null) SaveSame090("after 6 minutes there (one autosave)", arrival, SaveContents090());
                    }
                    yield return Trip090(true, trip);
                    if (ModWorld.Kind != WorldKind.Island) yield break;
                    if (arrival != null) SaveSame090("back on the island", arrival, SaveContents090());
                    yield return Wait(3f);
                    Check($"empty: trip {trip}, none of the {made.Count} things came along", made.All(g => !g), made.Count(g => g) + " left");
                    p = Net.LocalPlayers.FirstOrDefault();
                }

                Check("empty: back, the setting kept its value and can be changed", setting.Value == 1 && _wc.CanEdit, $"{setting.Value}, {_wc.CanEdit}");
                setting.Value = 2;
                Check("empty: back, a value is stored again", setting.Value == 2);
                Check("empty: back, the store loads and saves", store.IsLoaded && store.CanSave && store.State == ModWorldStoreState.Ok, $"{store.IsLoaded}, {store.State}");
                Check("empty: back, money reads again and is as before", p != null && p.Money == money, $"{p?.Money} vs {money}");
            }
            finally
            {
                ModWorld.Loaded -= loaded;
                ModWorld.Unloading -= unloading;
            }
        }

        private IEnumerator Trip090(bool leave, int trip)
        {
            var from = leave ? WorldKind.Empty : WorldKind.Island;
            var to = leave ? WorldKind.Island : WorldKind.Empty;
            string what = $"empty: trip {trip} {(leave ? "back" : "there")}";
            _e9Events.Clear();
            var started = leave ? ModEmptyWorld.Leave(this) : ModEmptyWorld.Go(this);
            var again = leave ? ModEmptyWorld.Leave(this) : ModEmptyWorld.Go(this);
            Check(what + ": started, with no reason", started.Started && started.Reason == null, $"{started.Status}, {started.Reason}");
            Check(what + ": a second call in the same frame answers Loading", again.Status == ModWorldTripStatus.Loading && again.Reason == "Wait until the world has loaded.", $"{again.Status}, {again.Reason}");
            if (!started.Started) yield break;
            yield return WaitFor(() => ModWorld.Kind == to, 120f);
            yield return WaitFor(() => Net.LocalPlayers.FirstOrDefault()?.Position.HasValue == true, 30f);
            yield return Wait(3f);
            var p = Net.LocalPlayers.FirstOrDefault();
            Check(what + ": arrived with a character", ModWorld.Kind == to && p != null && p.Position.HasValue, $"{ModWorld.Kind}, {p?.Position}");
            Check(what + ": Unloading (old kind), then Loaded (new kind)",
                _e9Events.SequenceEqual(new[] { $"U {from} {from}", $"L {to} {to}" }), string.Join("; ", _e9Events));
        }

        // In the empty world: what's refused and what's readable.
        private IEnumerator Rules090(ModPlayer p, WorldSetting<int> setting, ModWorldStore store, bool all)
        {
            Check("empty: playable, not free roam", ModWorld.IsPlayable && !ModWorld.IsFreeRoam);
            var go = ModEmptyWorld.Go(this);
            Check("empty: Go from here is NotHere", go.Status == ModWorldTripStatus.NotHere && go.Reason == "You can go there from the island only.", $"{go.Status}, {go.Reason}");
            if (!all) yield break;

            ModMoneyResult money = null;
            p.SetMoney(this, 12345, r => money = r);
            yield return WaitFor(() => money != null, 10f);
            Check("empty: money is refused and reads as none", money != null && money.Status == ModMoneyStatus.NotInWorld && p.Money == null, $"{money}, {p.Money}");

            var allow = AccessTools.Method(typeof(Achievements).Assembly.GetType("ModdingToolkit.AchievementsFeature"), "Allow", new[] { typeof(string) });
            Check("empty: an achievement is held back (the log says: no achievements in the empty world)",
                allow != null && !(bool)allow.Invoke(null, new object[] { "COMPLETE_JOB_JELLY" }));

            setting.Value = 7;
            Check("empty: a setting reads the island's value and refuses another", !_wc.CanEdit && setting.Value == 1, $"CanEdit {_wc.CanEdit}, {setting.Value}");
            Check("empty: the world store has no save slot",
                !store.IsLoaded && store.State == ModWorldStoreState.NoSaveSlot && !store.CanSave && !store.Save("x"), $"{store.IsLoaded}, {store.State}");
            Check("empty: no trip to Space", !ModWorld.CanTravel(p, WorldKind.Space));

            yield return Wait(2f);
            var pc = ModInterop.As<ModdablePlayerController>(p.GameController);
            Check("empty: the sandbox's spawn menu is off", pc && !pc.IsSandboxEnabled(), pc ? "" : "no ModdablePlayerController");
        }

        // World objects there: spawn, hold, put down, the other ways of making one, and places.
        private IEnumerator Things090(ModPlayer p, List<GameObject> made, int count)
        {
            var me = p.Position.Value;
            string scene = ModWorld.AreaAt(me);
            Check("empty: AreaAt is the scene up to 1490 m, at any height, and nothing further out",
                scene != null && ModWorld.AreaAt(new Vector3(1490f, 20f, -1490f)) == scene && ModWorld.AreaAt(new Vector3(0f, 490f, 0f)) == scene
                && ModWorld.AreaAt(new Vector3(1491f, 20f, 0f)) == null, scene ?? "null");

            var things = new List<ModWorldObject>();
            int answered = 0;
            var places = new List<Vector3>();
            for (int i = 0; i < count; i++)
            {
                var at = me + new Vector3(4f + i % 10 * 2f, 0f, 4f + i / 10 * 2f);
                at.y = ModWorldObjects.Ground(at + Vector3.up * 10f, 40f, out var h) ? h + 0.6f : me.y;
                places.Add(at);
            }
            // The last three go up high: 300, 400 and 490 m.
            if (count > 10) { places[count - 3] = WithY(places[count - 3], 300f); places[count - 2] = WithY(places[count - 2], 400f); places[count - 1] = WithY(places[count - 1], 490f); }
            var spawned = new ModWorldObject[count];
            for (int i = 0; i < count; i++)
            {
                int n = i;
                ModWorldObjects.Spawn(Wo6Chair, places[n], Quaternion.identity, (r, o) => { answered++; if (r == ModRespawnResult.Done) spawned[n] = o; });
                if (i % 10 == 9) yield return Wait(0.2f);
            }
            yield return WaitFor(() => answered == count, 30f);
            yield return Wait(1f);
            for (int i = 0; i < count; i++)
            {
                if (spawned[i] == null) continue;
                ModRespawnResult? put = null;
                spawned[i].PutDown(places[i], Quaternion.identity, x => put = x);
                if (put != ModRespawnResult.Done) continue;
                things.Add(spawned[i]);
                made.Add(spawned[i].GameObject);
            }
            yield return Wait(2f);
            Check($"empty: {count} chairs spawned and put down, and they stay", things.Count == count && things.All(o => o.IsValid), $"{things.Count} of {count}, {answered} answers");
            if (things.Count == 0) yield break;

            var first = things[0];
            Check("empty: one is picked up, moved and put down again", first.Hold() && first.MoveHeld(places[0] + Vector3.up, Quaternion.identity));
            yield return Wait(0.3f);
            ModRespawnResult? again = null;
            first.PutDown(places[0], Quaternion.identity, x => again = x);
            Check("empty: put down", again == ModRespawnResult.Done, $"{again}");
            if (count <= 10) yield break;

            yield return Wait(0.5f);
            var above = places[0] + Vector3.up * 5f;
            Check("empty: At finds it", ModWorldObjects.At(new Ray(above, Vector3.down), 8f) != null);
            ModWorldObjects.Highlight(p, first);
            yield return Wait(0.5f);
            ModWorldObjects.Highlight(p, (ModWorldObject)null);

            var lawn = me + new Vector3(-6f, 0f, 0f);
            bool hit = ModWorldObjects.Surface(new Ray(lawn + Vector3.up * 20f, Vector3.down), 60f, out var ground, out var up);
            Check("empty: Surface finds the lawn", hit && up.y > 0.9f, $"{hit} {ground} {up}");

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.position = ground + Vector3.up * 0.5f;
            var adopted = ModWorldObjects.Adopt(this, "st090.cube", cube, new Bounds(Vector3.zero, Vector3.one));
            Check("empty: Adopt takes the mod's own object", adopted != null && adopted.IsValid && adopted.Hold());
            ModRespawnResult? put2 = null;
            adopted?.PutDown(ground + Vector3.up * 0.5f, Quaternion.identity, x => put2 = x);
            Check("empty: and it's put down", put2 == ModRespawnResult.Done, $"{put2}");
            made.Add(cube);

            ModWorldObject post = null;
            ModRespawnResult? result = null;
            var postAt = ground + new Vector3(-4f, 0f, 0f);
            ModWorldObjects.SpawnStanding(StLampPost, postAt, Quaternion.identity, new ModStandingOptions { Works = true }, (r, o) => { result = r; post = o; });
            yield return WaitFor(() => result != null, 25f);
            ModRespawnResult? put3 = null;
            post?.PutDown(postAt, Quaternion.identity, x => put3 = x);
            Check("empty: a standing thing is spawned and put down", result == ModRespawnResult.Done && put3 == ModRespawnResult.Done, $"{result}, {put3}");
            if (post != null) made.Add(post.GameObject);
        }

        private static Vector3 WithY(Vector3 v, float y) => new Vector3(v.x, y, v.z);

        private static void SaveSame090(string when, Dictionary<string, string> arrival, Dictionary<string, string> now)
        {
            var all = Differences090(arrival, now, out int real);
            Check($"empty: the save's contents {when} are as at arrival (new dates in SlotInfo aside)", arrival.Count > 0 && real == 0, $"{arrival.Count} values; {all}");
        }

        // Keys are "file/path.to.value". real counts all differences but dates in SlotInfo.
        private static string Differences090(Dictionary<string, string> a, Dictionary<string, string> b, out int real)
        {
            var diff = new List<string>();
            int dates = 0;
            foreach (var key in a.Keys.Union(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                a.TryGetValue(key, out var x);
                b.TryGetValue(key, out var y);
                if (x == y) continue;
                if (key.StartsWith("SlotInfo.sav/", StringComparison.Ordinal) && x != null && y != null && x.StartsWith("date:") && y.StartsWith("date:")) dates++;
                else diff.Add($"{key}: {Short090(x)} -> {Short090(y)}");
            }
            real = diff.Count;
            return $"{diff.Count} differences, {dates} new dates in SlotInfo" + (diff.Count == 0 ? "" : ": " + string.Join(" | ", diff.Take(20)));
        }

        private static string Short090(string s) => s == null ? "(none)" : s.Length > 60 ? s.Substring(0, 60) + "..." : s;
    }
}
