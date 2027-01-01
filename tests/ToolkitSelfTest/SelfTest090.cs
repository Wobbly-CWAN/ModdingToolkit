// 0.9.0, the empty world (only with Only = empty: it takes about 10 minutes). One source for both editions; this PC is the
// host or plays alone, starts on the island, and should use a copy with a filled save: the save's contents are compared.
// A plain-game friend may be joined; nothing here needs one.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private bool EmptyWanted => (_only?.Value ?? "").Contains("empty");
        private bool EmptyShort => (_only?.Value ?? "").Contains("emptyshort");

        private readonly List<string> _e9Events = new List<string>();
        private float _e9Arrived;
        private int _e9Trip;   // for the Unloading handler, which writes a setting on trip 1
        private ModFlyCamera _e9Camera;   // left open on trip 2: leaving the world has to end it
        private readonly List<ModFlyEnd> _e9CameraEnds = new List<ModFlyEnd>();
        private const string E9Setting = "Mods/cwan.toolkitselftest.cfg:[St090]Value";
        private const string E9Mem = "Mods/cwan.toolkitselftest.cfg:[St090]Mem";
        private const string E9DateKey = "SlotInfo.sav/.dateTime", E9PictureKey = "SlotInfo.sav/.smallImageData";
        // The one setting that may be changed in the empty world, and what happened around its change back.
        private WorldSetting<int> _e9Mem;
        // A second one, which its handler puts back itself while leaving (a game mode resetting): no Changed of the toolkit's.
        private WorldSetting<int> _e9Own;
        private int _e9OwnRaised;
        private readonly List<string> _e9Order = new List<string>();
        private Vector3 _e9Place;   // what the offered start place answers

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
            _e9Mem = _wc.Bind("St090", "Mem", 0, "Self-test: can be changed in the empty world, for the visit.").AllowChangesInEmptyWorld();
            _e9Mem.Value = 1;
            _e9Own = _wc.Bind("St090", "Own", 0, "Self-test: changed there and put back by its own handler.").AllowChangesInEmptyWorld();
            _e9Own.Value = 1;
            var store = ModWorldStore.For(this, Guid + ".st090", t => ModWorldStoreVerdict.Good);
            yield return Wait(3f);

            // The save as the game writes it, before the trip: without this, progress since the last save would look like damage.
            bool? saved = null;
            ModSaves.SaveNow(this, ok => saved = ok);
            yield return WaitFor(() => saved != null, 30f);
            Check("empty: the game saved on the island before the trip", saved == true, $"{saved}");
            // The game refuses a save for 1 s after one: wait, so its own save on the way out runs, as it does for a player.
            yield return Wait(2f);

            _e9Trip = 0;
            Action<WorldKind> loaded = k => _e9Events.Add($"L {k} {ModWorld.Kind}");
            // A write from Unloading(Island) still belongs to the island; one from Unloading(Empty) is refused.
            Action<WorldKind> unloading = k =>
            {
                _e9Events.Add($"U {k} {ModWorld.Kind}");
                if (_e9Trip != 1) return;
                setting.Value = k == WorldKind.Island ? 3 : 9;
                if (k != WorldKind.Empty) return;
                _e9Mem.Value = 6;
                _e9OwnRaised = 0;
                _e9Own.Value = 7;
                _e9Own.Value = 1;
            };
            ModWorld.Loaded += loaded;
            ModWorld.Unloading += unloading;
            int money = p.Money ?? 0;
            ModStartPlaces quiet = null, offered = null;
            try
            {
                var before = SaveContents090();
                if (before != null)
                {
                    int done = before.TryGetValue("MissionData.sav/.missions_Completed#", out var n) && int.TryParse(n, out var m) ? m : 0;
                    Check("empty: the save is a filled one", done > 0, done + " missions done");
                }
                SlotPicture090("island-before-trip");
                var home = p.Position ?? Vector3.zero;
                int chairs = Wo9Chairs(home);
                Vector3? start = null;   // beside the game's own arrival place, found on trip 1
                bool atOffered = false;   // trip 3's place says something only after trip 2's was the offered one
                for (int trip = 1; trip <= 3; trip++)
                {
                    _e9Trip = trip;
                    if (trip == 2 && start.HasValue)
                    {
                        _e9Place = start.Value;
                        quiet = ModEmptyWorld.OfferStart(this, who => null);
                        offered = ModEmptyWorld.OfferStart(this, who => new ModPlayerPlace { Position = _e9Place, Yaw = 90f });
                        Check("empty: two start places are offered", quiet.Active && offered.Active && offered.Error == null, $"{offered.Active}, {offered.Error}");
                    }
                    if (trip > 1) p = Net.LocalPlayers.FirstOrDefault();
                    if (trip == 2) yield return Stand090(p);
                    float floorTop = 0f;
                    if (trip == 3)
                    {
                        // Left from a mod's floor high up: LeftFrom has its height, the player comes back on the ground under it.
                        floorTop = _e9Left.y + 30f;
                        Floor090(new Vector3(_e9Left.x, floorTop, _e9Left.z));
                        var lift = new Pm6Move();
                        p.Teleport(this, new Vector3(_e9Left.x, floorTop + 0.1f, _e9Left.z), null, true, lift.Done);
                        yield return Pm6Answer(lift, 20f);
                        yield return Wait(2f);
                    }
                    float clock = ModTime.TimeOfDay;
                    yield return Trip090(false, trip);
                    if (ModWorld.Kind != WorldKind.Empty) yield break;
                    p = Net.LocalPlayers.FirstOrDefault();
                    if (trip == 2) LeftFrom090(p);
                    if (trip == 3)
                    {
                        var high = p == null ? null : ModEmptyWorld.LeftFrom(p);
                        Check("empty: LeftFrom has the height of a mod's floor, not of the ground under it",
                            high.HasValue && high.Value.Position.y > _e9Left.y + 10f && Mathf.Abs(high.Value.Position.y - floorTop) < 1f,
                            $"{high?.Position}, floor at {floorTop:F2}, ground {_e9Left.y:F2}");
                    }
                    if (trip == 1 && p?.Position is Vector3 arrived) start = Pm6Ground(arrived + new Vector3(40f, 0f, 0f));
                    if (trip == 2)
                    {
                        atOffered = start.HasValue && p?.Position is Vector3 here && Flat090(here, start.Value) < 5f;
                        Check("empty: arrival is at the offered start place, past an offer with nothing to say", atOffered, $"{p?.Position}, offered {start}");
                    }
                    if (trip == 3 && !atOffered) Skip("empty: with the offers taken back, arrival is at the game's place", "the offered place wasn't used");
                    else if (trip == 3)
                        Check("empty: with the offers taken back, arrival is at the game's place",
                            start.HasValue && p?.Position is Vector3 own && Flat090(own, start.Value) > 10f, $"{p?.Position}, offered before {start}");
                    if (trip == 1)
                    {
                        _e9Arrived = Time.realtimeSinceStartup;
                        yield return Wait(10f);
                    }
                    // Trip 1: the baseline is taken after a save there. The first save there writes what the island held at its
                    // last moment (its clock and weather), which the file from before the trip doesn't have yet.
                    Dictionary<string, string> arrival = null;
                    DateTime? written = null;
                    int keptThere = 0;
                    if (trip == 1)
                    {
                        yield return Shot("empty-arrival");
                        yield return Picture090();
                        arrival = SaveContents090();
                        written = SlotInfoWritten090();
                        keptThere = Kept090;
                        if (before == null) Skip("empty: the save's contents", "not read on Game Pass");
                        else if (!FirstSaveThere090(before, arrival)) yield break;
                    }
                    var made = new List<GameObject>();
                    yield return Rules090(p, setting, store, trip == 1);
                    yield return Things090(p, made, trip == 1 ? 100 : 3);
                    if (trip == 1) yield return Shot("empty-things");
                    if (trip == 2 && offered != null)
                    {
                        yield return Moves090(p, start.Value, offered);
                        quiet.Dispose();
                        offered.Dispose();
                        offered.Dispose();
                        Check("empty: a start place taken back twice is off", !offered.Active && !quiet.Active);
                    }
                    if (trip == 1)
                    {
                        while (Time.realtimeSinceStartup - _e9Arrived < 360f)
                        {
                            Info($"empty: waiting for the game's autosave, {360f - (Time.realtimeSinceStartup - _e9Arrived):F0} s left");
                            yield return Wait(Mathf.Min(60f, 360f - (Time.realtimeSinceStartup - _e9Arrived)) + 0.1f);
                        }
                        if (arrival != null)
                        {
                            var later = SlotInfoWritten090();
                            Check("empty: the game saved while we were there", later != null && written != null && later > written,
                                $"SlotInfo.sav written {written:HH:mm:ss} at arrival, {later:HH:mm:ss} now");
                            if (!SaveSame090("after 6 minutes there (one autosave)", arrival, SaveContents090())) yield break;
                        }
                        SlotPicture090("empty-after-autosave");
                        Check("empty: the autosave there kept the slot's picture", Kept090 > keptThere, $"{keptThere} -> {Kept090} kept");
                    }
                    if (trip == 2) yield return CameraThere090(p);
                    if (trip == 3) yield return FailingPicture090();
                    if (trip == 1)
                    {
                        var undo = WatchLeaving090();
                        try { yield return Trip090(true, trip); }
                        finally { undo(); }
                    }
                    else yield return Trip090(true, trip);
                    if (ModWorld.Kind != WorldKind.Island) yield break;
                    if (trip == 1)
                    {
                        Clock090(clock, "back after trip 1");
                        Left090();
                    }
                    if (arrival != null && !SaveSame090("back on the island", arrival, SaveContents090())) yield break;
                    yield return Wait(3f);
                    if (trip == 2) CameraAfter090();
                    p = Net.LocalPlayers.FirstOrDefault();
                    if (trip == 2) BackAt090(p, "empty: back where the player left from, standing and turned the same way");
                    if (trip == 3) BackAt090(p, "empty: left from a floor 30 m up, back on the ground under it", false);
                    int now = Wo9Chairs(home);
                    Check($"empty: trip {trip}, no chair of the {made.Count} things came along", now <= chairs,
                        $"{chairs} chairs near the start before, {now} now, player {(p?.Position is Vector3 at ? Vector3.Distance(at, home) : -1f):F0} m from there");
                    if (trip == 1)
                    {
                        yield return Shot("island-back");
                        var kept = SlotPicture090("island-back");
                        bool? next = null;
                        ModSaves.SaveNow(this, ok => next = ok);
                        yield return WaitFor(() => next != null, 30f);
                        Info($"empty: the next save on the island: {next}");
                        var fresh = SlotPicture090("island-next-save");
                        if (kept == null) Skip("empty: the next save on the island takes a new picture", "the picture isn't read");
                        else Check("empty: the next save on the island takes a new picture", next == true && fresh != null && fresh != kept, $"{next}");
                    }
                }

                bool? home3 = null;
                var written3 = SlotInfoWritten090();
                ModSaves.SaveNow(this, ok => home3 = ok);
                yield return WaitFor(() => home3 != null, 30f);
                var later3 = SlotInfoWritten090();   // null on Game Pass: only the answer there
                Check("empty: a save on the island after the failing patch", home3 == true && (written3 == null || later3 > written3), $"{home3}, SlotInfo.sav written {written3:HH:mm:ss}, then {later3:HH:mm:ss}");

                _e9Trip = 0;
                Check("empty: back, the setting kept the value from leaving the island and can be changed", setting.Value == 3 && _wc.CanEdit, $"{setting.Value}, {_wc.CanEdit}");
                setting.Value = 2;
                _e9Mem.Value = 2;
                yield return Wait(2f);
                Check("empty: back, a value is stored again", setting.Value == 2);
                var after = SaveContents090();
                Check("empty: back, the setting changed there before is stored again",
                    _e9Mem.Value == 2 && (after == null || after.TryGetValue(E9Mem, out var stored) && stored == "2"), $"{_e9Mem.Value}");
                if (after == null) Skip("empty: back, the value in the file", "not read on Game Pass");
                else Check("empty: back, the file has the new value", after.TryGetValue(E9Setting, out var v) && v == "2", v ?? "(none)");
                Check("empty: back, the store loads and saves", store.IsLoaded && store.CanSave && store.State == ModWorldStoreState.Ok, $"{store.IsLoaded}, {store.State}");
                Check("empty: back, money reads again and is as before", p != null && p.Money == money, $"{p?.Money} vs {money}");

                // A place whose height no longer fits: the game's own place.
                yield return Stand090(p);
                yield return Trip090(false, 4);
                if (ModWorld.Kind != WorldKind.Empty) yield break;
                var lifted = AccessTools.Field(typeof(Achievements).Assembly.GetType("ModdingToolkit.ReturnFeature"), "TestLift");
                lifted.SetValue(null, 5f);
                try { yield return Trip090(true, 4); }
                finally { lifted.SetValue(null, 0f); }
                p = Net.LocalPlayers.FirstOrDefault();
                Check("empty: with no ground at the remembered height, the player is at the game's place",
                    p?.Position is Vector3 homeNow && Flat090(homeNow, _e9Left) > 50f, $"{p?.Position}, left from {_e9Left}");

                // Left from inside a house, as the game marks one: nothing is remembered.
                yield return Wait(3f);
                yield return Stand090(p);
                House090(_e9Left);
                yield return Wait(1f);
                yield return Trip090(false, 5);
                if (ModWorld.Kind != WorldKind.Empty) yield break;
                p = Net.LocalPlayers.FirstOrDefault();
                var none = p == null ? null : ModEmptyWorld.LeftFrom(p);
                Check("empty: LeftFrom has nothing for a player who left from inside a house", p != null && none == null, $"{none?.Position}");
                yield return Trip090(true, 5);
                p = Net.LocalPlayers.FirstOrDefault();
                Check("empty: left from inside a house, the player is at the game's place",
                    p?.Position is Vector3 homeThen && Flat090(homeThen, _e9Left) > 50f, $"{p?.Position}, left from {_e9Left}");
            }
            finally
            {
                ModWorld.Loaded -= loaded;
                ModWorld.Unloading -= unloading;
                quiet?.Dispose();
                offered?.Dispose();
                _e9Camera?.Stop();
            }
        }

        // The steered camera in the empty world: far out, down to the lawn, and left open for the way back.
        private IEnumerator CameraThere090(ModPlayer p)
        {
            _e9CameraEnds.Clear();
            var camera = _e9Camera = ModFlyCamera.Start(this, p, new ModFlyOptions
            { OwnInput = true, PassThrough = true, HoldBody = true, Range = 2500f, Ended = why => _e9CameraEnds.Add(why) });
            Check("empty: a steered camera starts", camera.Active, camera.Error);
            if (!camera.Active) yield break;
            for (int i = 0; i < 3; i++) yield return null;
            var far = new Vector3(1400f, 300f, 1400f);
            camera.GoTo(far, 225f, 30f);
            yield return null;
            Check("empty: GoTo takes the camera to the far corner", camera.Active && Vector3.Distance(camera.Position, far) < 0.5f, $"{camera.Position}, body {p.Position}");
            yield return Wait(1f);
            yield return Shot("camera-far-up");
            camera.Speed = 50f;
            for (float t = 0f; t < 5f; t += Time.deltaTime) { camera.Drive(Vector3.down, Vector2.zero, true); yield return null; }
            yield return Wait(0.5f);
            bool found = ModWorldObjects.Ground(camera.Position, 30f, out float ground);
            Check("empty: flying down stops above the lawn", camera.Active && found && camera.Position.y - ground >= 0.4f && camera.Position.y - ground <= 3f,
                $"camera {camera.Position}, ground {(found ? ground.ToString("F2") : "none below")}");
            yield return Shot("camera-far-down");
            Info($"empty: the camera is open while leaving, ends so far: {_e9CameraEnds.Count}");
        }

        private void CameraAfter090()
        {
            if (_e9Camera == null) return;
            Check("empty: leaving ended the camera once, with WorldUnloaded",
                !_e9Camera.Active && _e9CameraEnds.SequenceEqual(new[] { ModFlyEnd.WorldUnloaded }), string.Join(", ", _e9CameraEnds));
            var pc = LocalPc();
            var input = pc ? pc.GetPlayerControllerInputManager() : null;
            var own = pc ? pc.GetGameplayCamera() : null;
            Check("empty: on the island the character has its input and the game's camera back",
                input && input.IsGameplayInputEnabled() && own && own.GetCameraFocus() && own.GetCameraFocus().enabled);
        }

        // ---- back to the place left ----

        private Vector3 _e9Left;    // the feet, as the player stood on the island before a trip
        private float _e9LeftYaw;

        // Open, level ground over 100 m from where the player is, at about the same height.
        private static Vector3? OpenSpot090(Vector3 home)
        {
            for (int metres = 120; metres <= 280; metres += 20)
                for (int i = 0; i < 8; i++)
                {
                    var at = home + Quaternion.Euler(0f, i * 45f, 0f) * new Vector3(0f, 0f, metres);
                    if (!ModWorldObjects.Ground(new Vector3(at.x, home.y + 15f, at.z), 40f, out float ground)) continue;
                    at.y = ground;
                    bool level = true;
                    for (int k = 0; k < 4 && level; k++)
                    {
                        var by = at + Quaternion.Euler(0f, k * 90f, 0f) * new Vector3(0f, 1f, 1.5f);
                        level = ModWorldObjects.Ground(by, 3f, out float near) && Mathf.Abs(near - ground) < 0.3f;
                    }
                    if (level && ModWorld.WaterDepth(at) <= 0f
                        && Physics.OverlapCapsule(at + Vector3.up * 0.9f, at + Vector3.up * 1.6f, 0.5f, ~0, QueryTriggerInteraction.Ignore).Length == 0) return at;
                }
            return null;
        }

        // Puts the player on an open spot and notes how they stand there.
        private IEnumerator Stand090(ModPlayer p)
        {
            var spot = p.Position is Vector3 home ? OpenSpot090(home) : null;
            if (!spot.HasValue) { Check("empty: open ground over 100 m away", false, $"{p.Position}"); yield break; }
            var move = new Pm6Move();
            p.Teleport(this, spot.Value + Vector3.up * 0.1f, Quaternion.Euler(0f, 135f, 0f), true, move.Done);
            yield return Pm6Answer(move, 30f);
            yield return Wait(3f);
            var ch = Pm6Character(p);
            if (!ch) { Check("empty: a character on the open spot", false, move.Show); yield break; }
            _e9Left = ch.GetCenterFeetPosition();
            _e9LeftYaw = ch.GetPlayerRotation().eulerAngles.y;
            Check("empty: the player stands on the open spot", move.Is(ModMoveStatus.Done) && Flat090(_e9Left, spot.Value) < 2f, $"{move.Show}, {_e9Left}, wanted {spot}");
        }

        // A floor the toolkit's ground check skips, as it skips placed pieces. It goes with the island's scene.
        private static void Floor090(Vector3 top)
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = top + Vector3.down * 0.5f;
            floor.transform.localScale = new Vector3(6f, 1f, 6f);
            floor.AddComponent<Rigidbody>().isKinematic = true;
        }

        // The game's volume for a house's light, round a player who stands at these feet. It goes with the island's scene.
        private static void House090(Vector3 feet)
        {
            var house = new GameObject("SelfTestHouse");
            house.transform.position = feet + Vector3.up * 2f;
            var box = house.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(6f, 5f, 6f);
            house.AddComponent<AmbientTrigger>();
        }

        private void LeftFrom090(ModPlayer p)
        {
            var left = p == null ? null : ModEmptyWorld.LeftFrom(p);
            Check("empty: LeftFrom answers where the player stood before the trip",
                left.HasValue && Vector3.Distance(left.Value.Position, _e9Left) < 0.5f, $"{left?.Position}, stood {_e9Left}");
        }

        private void BackAt090(ModPlayer p, string what, bool yaw = true)
        {
            var ch = p == null ? null : Pm6Character(p);
            Vector3? feet = ch ? ch.GetCenterFeetPosition() : (Vector3?)null;
            float turned = ch ? Mathf.Abs(Mathf.DeltaAngle(ch.GetPlayerRotation().eulerAngles.y, _e9LeftYaw)) : 180f;
            Check(what, feet is Vector3 at && Flat090(at, _e9Left) < 3f && Mathf.Abs(at.y - _e9Left.y) < 1.5f && p.IsKnockedOut == false && (!yaw || turned < 20f),
                $"{feet}, left from {_e9Left}, turned {turned:F0}, knocked out {p?.IsKnockedOut}");
        }

        private static float Flat090(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static bool Fresh090(ModPlayer p, int old) => Pm6CharacterId(p) != 0 && Pm6CharacterId(p) != old && p.IsDead == false;

        // Moving players there: teleport, landing, seats, respawn, death and falling below a height.
        private IEnumerator Moves090(ModPlayer p, Vector3 start, ModStartPlaces offered)
        {
            var far = Pm6Ground(start + new Vector3(200f, 0f, 0f));
            if (!far.HasValue) { Check("empty: ground 200 m from the start place", false); yield break; }
            var move = new Pm6Move();
            p.Teleport(this, far.Value, null, true, move.Done);
            yield return Pm6Answer(move, 20f);
            Check("empty: teleport 200 m with landOnFeet", move.Is(ModMoveStatus.Done) && Pm6Near(p, far.Value), $"{move.Show}, {p.Position}");

            var prefab = St5Cars.Select(P5Prefab).FirstOrDefault(x => x != null);
            var cars = new List<GameObject>();
            if (prefab == null) Skip("empty: seats and swaps", "no car prefab");
            else
            {
                GameObject a = null, b = null;
                yield return Lt8Spawn(prefab, far.Value + new Vector3(0f, 2f, 7f), cars, x => a = x);
                yield return Lt8Spawn(prefab, far.Value + new Vector3(7f, 2f, 7f), cars, x => b = x);
                if (!a || !b) Check("empty: two cars spawn", false);
                else
                {
                    var sit = Lt8Enter(p, a, ModVehicleSeat.Driver);
                    yield return Pm6Answer(sit, 10f);
                    Check("empty: EnterVehicle seats the player", sit.Is(ModMoveStatus.Done) && p.IsSeated == true, sit.Show);
                    if (sit.Is(ModMoveStatus.Done))
                    {
                        var swap = new Lt8Swap();
                        ModVehicles.MovePlayers(this, sit.Result.Vehicle, b, swap.Done);
                        yield return WaitFor(() => swap.Result != null, 15f);
                        Check("empty: MovePlayers swaps the vehicle", swap.Result?.Status == ModMoveStatus.Done && p.IsSeated == true, swap.Show);
                        foreach (var v in new[] { sit.Result.Vehicle, swap.Result?.Vehicle })
                            if (v && !cars.Contains(v)) cars.Add(v);
                    }
                    var off = Pm6Teleport(p, far.Value);
                    yield return Pm6Answer(off, 20f);
                    Check("empty: teleport out of the seat", off.Is(ModMoveStatus.Done) && p.IsSeated == false, off.Show);
                }
            }
            foreach (var car in cars) Lt8Remove(car);
            yield return Wait(1f);

            int old = Pm6CharacterId(p);
            var back = new Pm6Move();
            p.Respawn(this, back.Done);
            yield return Pm6Answer(back, 20f);
            yield return Wait(2f);
            Check("empty: Respawn comes back at the start place",
                back.Is(ModMoveStatus.Done) && Fresh090(p, old) && p.Position is Vector3 a1 && Flat090(a1, start) < 5f, $"{back.Show}, {p.Position}");

            yield return Pm6Answer(Pm6Teleport(p, far.Value), 20f);
            yield return Wait(2f);
            old = Pm6CharacterId(p);
            float died = Time.realtimeSinceStartup;
            var victim = Pm6Character(p);
            if (victim) victim.Kill(1f);
            else Check("empty: the player has a character to die with", false);
            yield return WaitFor(() => Fresh090(p, old), 90f);
            yield return Wait(2f);
            Check("empty: after a death the player comes back at the start place",
                Fresh090(p, old) && p.Position is Vector3 a2 && Flat090(a2, start) < 5f, $"{p.Position}, {Time.realtimeSinceStartup - died:F0} s");

            // A floor 200 m up, as a map builds one, with the start place on it.
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = start + Vector3.up * 200f;
            floor.transform.localScale = new Vector3(20f, 1f, 20f);
            var top = floor.transform.position + Vector3.up * 0.5f;
            _e9Place = top + Vector3.up * 0.5f;
            var up = Pm6Teleport(p, _e9Place);
            yield return Pm6Answer(up, 20f);
            offered.Below = top.y - 20f;
            old = Pm6CharacterId(p);
            yield return Wait(6f);
            Check("empty: standing above Below, nobody is brought back", up.Is(ModMoveStatus.Done) && Pm6CharacterId(p) == old, $"{up.Show}, {p.Position}");
            yield return Pm6Answer(Pm6Teleport(p, _e9Place + new Vector3(30f, 0f, 0f)), 20f);
            yield return WaitFor(() => Fresh090(p, old), 30f);
            yield return Wait(3f);
            Check("empty: who falls below Below comes back at the start place with a new character",
                Fresh090(p, old) && p.Position is Vector3 a3 && Vector3.Distance(a3, _e9Place) < 4f && p.IsKnockedOut == false,
                $"{p.Position}, wanted {_e9Place}, knocked out {p.IsKnockedOut}");
            offered.Below = null;
            _e9Place = start;
            yield return Pm6Answer(Pm6Teleport(p, start), 20f);
            UnityEngine.Object.Destroy(floor);
            yield return Wait(1f);
        }

        // Leaving on trip 1: two Unloading handlers after the one that sets values, the first of them throws.
        private Action WatchLeaving090()
        {
            _e9Order.Clear();
            Action<WorldKind> first = k =>
            {
                _e9Order.Add("first");
                throw new InvalidOperationException("self-test: this Unloading handler throws on purpose");
            };
            Action<WorldKind> second = k => _e9Order.Add("second");
            Action<WorldKind> loaded = k => _e9Order.Add("loaded " + k);
            Action<int> changed = v =>
            {
                _e9Order.Add("changed " + v);
                if (v == 1) _e9Mem.Value = 8;   // answering the value going back: ignored
            };
            ModWorld.Unloading += first;
            ModWorld.Unloading += second;
            ModWorld.Loaded += loaded;
            _e9Mem.Changed += changed;
            Action<int> own = v => _e9OwnRaised++;
            _e9Own.Changed += own;
            return () =>
            {
                ModWorld.Unloading -= first;
                ModWorld.Unloading -= second;
                ModWorld.Loaded -= loaded;
                _e9Mem.Changed -= changed;
                _e9Own.Changed -= own;
            };
        }

        private void Left090()
        {
            Check("empty: every Unloading handler ran, one of them throwing, before the island's value came back, and that before Loaded",
                _e9Order.SequenceEqual(new[] { "changed 6", "first", "second", "changed 1", "loaded Island" }), string.Join("; ", _e9Order));
            Check("empty: back, a value its mod put back itself raises Changed twice and no more", _e9Own.Value == 1 && _e9OwnRaised == 2, $"{_e9Own.Value}, {_e9OwnRaised}");
            var now = SaveContents090();
            Check("empty: back, the value changed there is the island's again, in the file too",
                _e9Mem.Value == 1 && (now == null || now.TryGetValue(E9Mem, out var v) && v == "1"), $"{_e9Mem.Value}");
        }

        // There: the setting that asks for it takes a value, everything else stays as it was.
        private IEnumerator Memory090(WorldSetting<int> plain)
        {
            Check("empty: only the setting that asks for it can be changed", _e9Mem.CanEdit && !plain.CanEdit && !_wc.CanEdit, $"{_e9Mem.CanEdit}, {plain.CanEdit}, {_wc.CanEdit}");
            int raised = 0;
            Action<int> changed = v => raised++;
            _e9Mem.Changed += changed;
            _e9Mem.Value = 5;
            _e9Mem.Value = 5;
            _e9Mem.Changed -= changed;
            Check("empty: it reads the new value, Changed once", _e9Mem.Value == 5 && raised == 1, $"{_e9Mem.Value}, {raised}");
            yield return Wait(2f);
            var file = SaveContents090();
            if (file == null) Skip("empty: the file keeps the island's value", "not read on Game Pass");
            else Check("empty: the file keeps the island's value", file.TryGetValue(E9Mem, out var v) && v == "1", v ?? "(none)");

            var cheats = typeof(Achievements).Assembly.GetType("ModdingToolkit.CheatsSwitch");
            var own = (WorldConfigFile)AccessTools.Field(cheats, "file").GetValue(null);
            bool refused = false;
            try { own.Bind("Cheats", "On", false, "").AllowChangesInEmptyWorld(); }
            catch (InvalidOperationException) { refused = true; }
            Check("empty: the toolkit's own setting can't ask for it", refused);
            var set = (bool)AccessTools.Method(cheats, "SetOn").Invoke(null, new object[] { true, "the self-test" });
            // Also false when the switch never started, so that is asked too.
            bool started = AccessTools.Field(cheats, "cheatsOn").GetValue(null) != null && own.IsLoaded;
            Check("empty: cheats stay locked", started && !set, $"set {set}, the switch started {started}");
        }

        private static Type SlotPictureType090 => typeof(Achievements).Assembly.GetType("ModdingToolkit.SlotPicture");

        private static int Kept090 => (int)AccessTools.Property(SlotPictureType090, "Kept").GetValue(null);

        // A save asked for there leaves the slot's picture as it was. Fails when the picture can't be read.
        private IEnumerator Picture090()
        {
            var before = SlotPicture090("empty-before-save");
            int kept = Kept090;
            bool? saved = null;
            ModSaves.SaveNow(this, ok => saved = ok);
            yield return WaitFor(() => saved != null, 30f);
            var after = SlotPicture090("empty-after-save");
            Check("empty: a SaveNow there keeps the slot's picture", saved == true && before != null && after == before && Kept090 > kept,
                $"saved {saved}, picture {(before == null ? "not read" : after == before ? "the same" : "changed")}, kept {kept} -> {Kept090}");
        }

        // Only = emptyshort (run 4, old game versions): there once with ten chairs and a save, and back.
        private IEnumerator EmptyShort090()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority || ModWorld.Kind != WorldKind.Island) { Check("empty: a local player on the island, on the authority", false, ModWorld.Kind.ToString()); yield break; }
            yield return WaitFor(() => ModEmptyWorld.Available, 30f);
            Check("empty: the game has the empty world", ModEmptyWorld.Available);
            if (!ModEmptyWorld.Available) yield break;

            yield return Wait(3f);
            yield return Stand090(p);
            bool? saved = null;
            ModSaves.SaveNow(this, ok => saved = ok);
            yield return WaitFor(() => saved != null, 30f);
            Check("empty: the game saved on the island before the trip", saved == true, $"{saved}");
            var before = SaveContents090();

            Action<WorldKind> loaded = k => _e9Events.Add($"L {k} {ModWorld.Kind}");
            Action<WorldKind> unloading = k => _e9Events.Add($"U {k} {ModWorld.Kind}");
            ModWorld.Loaded += loaded;
            ModWorld.Unloading += unloading;
            // A start place offered before the trip, so the arrival itself asks it. The lawn is at 20.0 everywhere.
            var start = new Vector3(40f, 20.3f, 0f);
            _e9Place = start;
            var offered = ModEmptyWorld.OfferStart(this, who => new ModPlayerPlace { Position = _e9Place, Yaw = 90f });
            try
            {
                Check("empty: a start place is offered", offered.Active, offered.Error ?? "");
                var home = p.Position ?? Vector3.zero;
                int chairs = Wo9Chairs(home);
                float clock = ModTime.TimeOfDay;
                yield return Trip090(false, 1);
                if (ModWorld.Kind != WorldKind.Empty) yield break;
                p = Net.LocalPlayers.FirstOrDefault();
                Check("empty: arrival is at the offered start place", p?.Position is Vector3 here && Flat090(here, start) < 5f, $"{p?.Position}, offered {start}");
                LeftFrom090(p);
                yield return Picture090();
                var arrival = SaveContents090();
                if (before == null) Skip("empty: the save's contents", "not read on Game Pass");
                else if (!FirstSaveThere090(before, arrival)) yield break;
                yield return Things090(p, new List<GameObject>(), 10);
                bool? there = null;
                ModSaves.SaveNow(this, ok => there = ok);
                yield return WaitFor(() => there != null, 30f);
                Check("empty: the game saved there again", there == true, $"{there}");
                if (arrival != null && !SaveSame090("after a SaveNow there", arrival, SaveContents090())) yield break;
                yield return Shot("empty-things");
                yield return Moves090(p, start, offered);
                offered.Dispose();
                yield return Trip090(true, 1);
                if (ModWorld.Kind != WorldKind.Island) yield break;
                Clock090(clock, "back");
                if (arrival != null && !SaveSame090("back on the island", arrival, SaveContents090())) yield break;
                yield return Wait(3f);
                BackAt090(Net.LocalPlayers.FirstOrDefault(), "empty: back where the player left from, standing and turned the same way");
                int now = Wo9Chairs(home);
                Check("empty: back, no chair came along", now <= chairs, $"{chairs} chairs near the start before, {now} now");
            }
            finally
            {
                offered.Dispose();
                ModWorld.Loaded -= loaded;
                ModWorld.Unloading -= unloading;
            }
        }

        // In the empty world, with both patches throwing: the game's save goes through as without the toolkit.
        private IEnumerator FailingPicture090()
        {
            var fault = AccessTools.Field(SlotPictureType090, "TestThrow");
            var before = SlotPicture090("empty-before-fault");
            bool? saved = null;
            fault.SetValue(null, true);
            try
            {
                ModSaves.SaveNow(this, ok => saved = ok);
                yield return WaitFor(() => saved != null, 30f);
            }
            finally { fault.SetValue(null, false); }
            var after = SlotPicture090("empty-with-fault");
            if (before == null) Check("empty: with the picture patch failing the game still saves", saved == true, $"{saved}, the picture isn't read");
            else Check("empty: with the picture patch failing the game still saves, with its own new picture", saved == true && after != null && after != before, $"{saved}");
        }

        private IEnumerator Trip090(bool leave, int trip)
        {
            var from = leave ? WorldKind.Empty : WorldKind.Island;
            var to = leave ? WorldKind.Island : WorldKind.Empty;
            string what = $"empty: trip {trip} {(leave ? "back" : "there")}";
            _e9Events.Clear();
            // A map square streaming in answers Loading: wait it out, and call in the same frame.
            yield return WaitFor(() => HawkSceneManager.HasFinishedAllSceneAsyncLoading(), 30f);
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
            Check("empty: a plain setting reads the island's value and refuses another", !_wc.CanEdit && !setting.CanEdit && setting.Value == 3, $"CanEdit {_wc.CanEdit}, {setting.Value}");
            var there = SaveContents090();
            if (there == null) Skip("empty: the value in the file", "not read on Game Pass");
            else Check("empty: the file has the value written while leaving the island", there.TryGetValue(E9Setting, out var kept) && kept == "3", kept ?? "(none)");
            Check("empty: the world store has no save slot",
                !store.IsLoaded && store.State == ModWorldStoreState.NoSaveSlot && !store.CanSave && !store.Save("x"), $"{store.IsLoaded}, {store.State}");
            Check("empty: no trip to Space", !ModWorld.CanTravel(p, WorldKind.Space));
            yield return Memory090(setting);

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

        private static int Wo9Chairs(Vector3 at) =>
            UnityEngine.Object.FindObjectsOfType<DynamicObject>()
                .Count(d => (d.GetAssetIdRaw() ?? "").Replace("-", "").ToLowerInvariant() == Wo6Chair && Vector3.Distance(d.gameObject.transform.position, at) <= 60f);

        // False: something changed that shouldn't have, and the test stops there, with a copy of the slot as it was then.
        // A difference in the slot's picture alone fails its row and goes on.
        private bool SaveSame090(string when, Dictionary<string, string> arrival, Dictionary<string, string> now)
        {
            var all = Differences090(arrival, now, out int real);
            bool same = arrival.Count > 0 && real == 0;
            Check($"empty: the save's contents {when} are as at arrival (date in SlotInfo aside)", same, $"{arrival.Count} values; {all}");
            if (same) return true;
            arrival.TryGetValue(E9PictureKey, out var x);
            now.TryGetValue(E9PictureKey, out var y);
            bool pictureOnly = arrival.Count > 0 && real == 1 && x != y;
            KeepSlot090(pictureOnly ? "picture-differs" : "differs");
            return pictureOnly;
        }

        // What moved between the island's save before the trip and the first save there. False stops the test.
        private bool FirstSaveThere090(Dictionary<string, string> before, Dictionary<string, string> baseline)
        {
            Info("empty: save, the island to the first save there: " + Differences090(before, baseline, out _));
            var moved = Moved090(before, baseline);
            bool ok = baseline.Count > 0 && moved.Length == 0;
            Check("empty: from the island's save to the first save there, only the island's clock, weather and picture moved", ok, moved);
            KeepSlot090("at-arrival");
            if (!ok) KeepSlot090("differs");
            return ok;
        }

        // The keys that differ and may not: all but the one setting written on the way, SlotInfo's date and picture (the game's
        // save on the way out takes a last island picture), and the island's own weather and a small step of its clock.
        private static string Moved090(Dictionary<string, string> before, Dictionary<string, string> baseline)
        {
            var diff = new List<string>();
            foreach (var key in before.Keys.Union(baseline.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                before.TryGetValue(key, out var x);
                baseline.TryGetValue(key, out var y);
                if (x == y || key == E9Setting) continue;
                if (x != null && y != null && (key == E9DateKey || key == E9PictureKey)) continue;
                if (x != null && y != null && IslandMoves090(before, baseline, key, x, y)) continue;
                diff.Add($"{key}: {Short090(x)} -> {Short090(y)}");
            }
            return diff.Count == 0 ? "" : diff.Count + " differences: " + string.Join(" | ", diff.Take(20));
        }

        private static bool IslandMoves090(Dictionary<string, string> before, Dictionary<string, string> baseline, string key, string x, string y)
        {
            const string prefix = "WorldData.sav/.dataScenes[";
            if (!key.StartsWith(prefix, StringComparison.Ordinal)) return false;
            int end = key.IndexOf(']');
            if (end < 0) return false;
            var entry = key.Substring(0, end + 1);
            if (!before.TryGetValue(entry + ".loadScene", out var a) || a != "WobblyIsland"
                || !baseline.TryGetValue(entry + ".loadScene", out var b) || b != "WobblyIsland") return false;
            var field = key.Substring(end + 1);
            if (field == ".weatherIndex") return true;
            return field == ".timeOfDay"
                && float.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var from)
                && float.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var to)
                && ClockStep090(from, to) <= 5f;
        }

        // Forward steps of the clock, in degrees: 5 are 33 s of game time.
        private static float ClockStep090(float from, float to) => ((to - from) % 360f + 360f) % 360f;

        private void Clock090(float from, string when)
        {
            float now = ModTime.TimeOfDay;
            Check($"empty: {when}, the island's clock goes on from where it stopped", ClockStep090(from, now) <= 5f, $"{from:F2} -> {now:F2}");
        }

        // Keys are "file/path.to.value". real counts all differences but SlotInfo's date, which every save renews. The picture
        // counts: the toolkit keeps it while in the empty world.
        private static string Differences090(Dictionary<string, string> a, Dictionary<string, string> b, out int real)
        {
            var diff = new List<string>();
            int renewed = 0;
            foreach (var key in a.Keys.Union(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                a.TryGetValue(key, out var x);
                b.TryGetValue(key, out var y);
                if (x == y) continue;
                if (key == E9DateKey && x != null && y != null) renewed++;
                else diff.Add($"{key}: {Short090(x)} -> {Short090(y)}");
            }
            real = diff.Count;
            return $"{diff.Count} differences, {renewed} renewed in SlotInfo (date)" + (diff.Count == 0 ? "" : ": " + string.Join(" | ", diff.Take(20)));
        }

        private static string Short090(string s) => s == null ? "(none)" : s.Length > 60 ? s.Substring(0, 60) + "..." : s;
    }
}
