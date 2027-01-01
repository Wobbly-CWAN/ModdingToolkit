// 0.9.0, the empty world with a guest (only with Only = empty, on both machines). The host goes there before the guest
// joins, so the join is the late join; then the guest is put far out, rejoins there, and the two go back, there and back.
// A guest with the test checks its own side and its save in the "em-" steps. A guest without mods is tests/NetPartner with
// [Trip]: the host signals the rejoin by putting it on the rejoin spot, and the rest is checked on the host.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CwanTestShared;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace TwoPcTest
{
    public partial class TwoPc
    {
        private const string EmChair = "5503a82a781bf4a418e9412b2ed7b202";   // Prop_Chair_02, as NetPartner's Trip.cs
        private const float EmFarX = 1000f;
        private const float EmRejoinX = -600f, EmRejoinZ = 600f;             // as NetPartner's Trip.cs

        private WorldSetting<int> _emMem;
        private string _emDir;
        private Dictionary<string, string> _emBefore;
        private const float EmStartX = 30f, EmStartZ = -30f;
        private ModStartPlaces _emPlaces;
        private Vector3? _emFloor;   // while it's set, the offered start place is there

        private Vector3? _emHome;   // where the host stood before the first trip: the game's own start place
        private Vector3 _emHostLeft, _emGuestLeft;
        private float _emHostYaw, _emGuestYaw;

        private static PlayerCharacter EmBody(ModPlayer p) => (p?.GameController as PlayerController)?.GetPlayerCharacter();

        // ---- back to the place left ----

        // Open, level ground over 100 m from home, at about the same height.
        private static Vector3? EmOpenSpot(Vector3 home, Vector3? not)
        {
            for (int metres = 120; metres <= 280; metres += 20)
                for (int i = 0; i < 8; i++)
                {
                    var at = home + Quaternion.Euler(0f, i * 45f, 0f) * new Vector3(0f, 0f, metres);
                    if (not.HasValue && Vector3.Distance(at, not.Value) < 15f) continue;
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

        // Host and guest on two open spots, turned different ways.
        private IEnumerator EmStand()
        {
            var one = _emHome.HasValue ? EmOpenSpot(_emHome.Value, null) : null;
            var two = one.HasValue ? EmOpenSpot(_emHome.Value, one) : null;
            if (Me == null || Remote == null || !two.HasValue) { Check("empty: two open spots over 100 m from home", false, $"home {_emHome}, {one}, {two}"); yield break; }
            var mine = new PlMove();
            var theirs = new PlMove();
            Me.Teleport(this, one.Value + Vector3.up * 0.1f, Quaternion.Euler(0f, 135f, 0f), true, mine.Done);
            yield return PlAnswer(mine);
            Remote.Teleport(this, two.Value + Vector3.up * 0.1f, Quaternion.Euler(0f, 225f, 0f), true, theirs.Done);
            yield return PlAnswer(theirs);
            yield return Wait(5f);
            var a = EmBody(Me);
            var b = EmBody(Remote);
            if (!a || !b) { Check("empty: both have a character on the open spots", false, $"{mine.Show}, {theirs.Show}"); yield break; }
            _emHostLeft = a.GetCenterFeetPosition();
            _emHostYaw = a.GetPlayerRotation().eulerAngles.y;
            _emGuestLeft = b.GetCenterFeetPosition();
            _emGuestYaw = b.GetPlayerRotation().eulerAngles.y;
            Check("empty: host and guest stand on two open spots", mine.Ok && theirs.Ok && PlNear(_emHostLeft, one.Value, 2f) && PlNear(_emGuestLeft, two.Value, 2f),
                $"{mine.Show} {_emHostLeft}, {theirs.Show} {_emGuestLeft}");
        }

        private void EmLeftFrom(ModPlayer p, Vector3 stood, string who)
        {
            var left = p == null ? null : ModEmptyWorld.LeftFrom(p);
            Check($"empty: LeftFrom answers where the {who} stood before the trip", left.HasValue && Vector3.Distance(left.Value.Position, stood) < 0.5f,
                $"{left?.Position}, stood {stood}");
        }

        private void EmBackAt(ModPlayer p, Vector3 stood, float yaw, string who)
        {
            var ch = EmBody(p);
            Vector3? feet = ch ? ch.GetCenterFeetPosition() : (Vector3?)null;
            float turned = ch ? Mathf.Abs(Mathf.DeltaAngle(ch.GetPlayerRotation().eulerAngles.y, yaw)) : 180f;
            Check($"empty: the {who} is back where they left from, standing and turned the same way",
                feet.HasValue && PlNear(feet, stood, 3f) && p.IsKnockedOut == false && turned < 20f, $"{feet}, left from {stood}, turned {turned:F0}, knocked out {p?.IsKnockedOut}");
        }

        private bool EmptyWanted => _only.Value.IndexOf("empty", StringComparison.OrdinalIgnoreCase) >= 0;

        // Both machines, before the session.
        private void EmSetUp()
        {
            if (!EmptyWanted) return;
            _emMem = _wc.Bind("TwoPc", "Mem", 0, "Can be changed in the empty world, for the visit.").AllowChangesInEmptyWorld();
            if (IsNetHost) return;
            try
            {
                _emDir = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\') + "/GameSaves/SaveSlot_" + SaveSlot.Value;
                _emBefore = EmRead();
                Info($"empty: {_emBefore.Count} values in this PC's slot before joining");
            }
            catch (Exception e) { Check("empty: this PC's slot is read before joining", false, e.ToString()); }
        }

        private Dictionary<string, string> EmRead() => SaveContents.Read(_emDir, (name, why) => Check($"empty: {name} can be read", false, why));

        // ================================================================== host

        private IEnumerator EmBeforeJoin()
        {
            yield return Until(() => ModEmptyWorld.Available, 30f);
            // For the guest only: the host keeps the game's own place, which is the null answer.
            _emPlaces = ModEmptyWorld.OfferStart(this, who => who.IsLocal ? (ModPlayerPlace?)null : EmPlace());
            Check("empty: a start place for the guest is offered", _emPlaces.Active, _emPlaces.Error ?? "");
            _emMem.Value = 1;
            _emHome = EmBody(Me) ? EmBody(Me).GetCenterFeetPosition() : (Vector3?)null;
            yield return EmTrip(false, "before the guest joins");
            _emMem.Value = 5;
            Check("empty: the host changes the setting there", ModWorld.Kind == WorldKind.Empty && _emMem.Value == 5, $"{ModWorld.Kind}, {_emMem.Value}");
        }

        private IEnumerator HostEmpty()
        {
            yield return EmArrived("late join");
            if (HasPartner)
            {
                yield return Step("em-kind", "Empty", 60f);
                yield return Step("em-mem", "5", 30f);
            }
            yield return EmFarAway();
            yield return EmRejoin();
            yield return EmArrived("rejoined there");
            if (HasPartner)
            {
                yield return Step("em-mem", "5", 30f);
                _emMem.Value = 6;
                yield return Step("em-mem", "6", 30f);
                yield return Step("em-save", "", 90f);
            }

            Check("empty: LeftFrom has nothing for a guest who joined there", Remote != null && ModEmptyWorld.LeftFrom(Remote) == null, $"{(Remote == null ? null : ModEmptyWorld.LeftFrom(Remote))?.Position}");
            yield return EmTrip(true, "first trip back");
            // The game's own place for a guest is the last house in the guest's own save; without one, the host's start place.
            var house = (Remote?.GameController as PlayerController)?.GetPlayerControllerUnlocker()?.GetLastHouseBrought();
            Vector3? own = house ? house.transform.position : _emHome;
            Check("empty: first trip back: the guest, who joined there, is at home",
                own.HasValue && Remote?.Position is Vector3 there && new Vector2(there.x - own.Value.x, there.z - own.Value.z).magnitude < 40f,
                $"{Remote?.Position}, {(house ? "the guest's last house" : "no house of the guest's, home")} {own}");
            int? money = null;
            yield return EmHome("first trip back", m => money = m);

            yield return EmStand();
            yield return EmTrip(false, "with the guest in");
            yield return EmArrived("arrival with the guest in");
            EmLeftFrom(Me, _emHostLeft, "host");
            EmLeftFrom(Remote, _emGuestLeft, "guest");
            if (HasPartner)
            {
                yield return Step("em-mem", "1", 30f);
                _emMem.Value = 7;
                yield return Step("em-mem", "7", 30f);
            }
            yield return EmMoves();
            yield return EmTrip(true, "second trip back");
            EmBackAt(Me, _emHostLeft, _emHostYaw, "host");
            EmBackAt(Remote, _emGuestLeft, _emGuestYaw, "guest");
            int? after = null;
            yield return EmHome("second trip back", m => after = m);
            Check("empty: the guest's money is as before the second visit", money.HasValue && after == money, $"{money} -> {after}");
            yield return EmSquares();   // last: it leaves a dead copy on the guest's PC
        }

        private IEnumerator EmTrip(bool leave, string what)
        {
            var to = leave ? WorldKind.Island : WorldKind.Empty;
            yield return Until(() => HawkSceneManager.HasFinishedAllSceneAsyncLoading(), 30f);
            var trip = leave ? ModEmptyWorld.Leave(this) : ModEmptyWorld.Go(this);
            Check($"empty: {what}: the trip starts", trip.Started, $"{trip.Status}, {trip.Reason}");
            if (!trip.Started) yield break;
            bool guest = Remote != null;
            var o = new Outcome();
            yield return Until(() => ModWorld.Kind == to && Me?.Position.HasValue == true && (!guest || Remote?.Position.HasValue == true), 180f, o);
            Check($"empty: {what}: everybody arrives", o.Ok, $"{ModWorld.Kind}, {o.Seconds:F0} s, guest {Remote?.Position}");
            yield return Wait(5f);
        }

        // There, as the host sees the guest.
        private IEnumerator EmArrived(string what)
        {
            yield return Until(() => Remote?.Position.HasValue == true, 60f);
            yield return Wait(5f);
            var p = Remote;
            var at = p?.Position;
            float ground = float.NaN;
            bool on = at.HasValue && ModWorld.AreaAt(at.Value) != null
                && ModWorldObjects.Ground(at.Value + Vector3.up * 5f, 40f, out ground) && at.Value.y > ground - 0.3f && at.Value.y < ground + 3f;
            Check($"empty: {what}: the guest is there, inside the area and on the ground", ModWorld.Kind == WorldKind.Empty && on, $"{ModWorld.Kind}, {at}, ground {ground:F1}");
            Check($"empty: {what}: the guest has no money there", p != null && p.Money == null, $"{p?.Money}");
            Check($"empty: {what}: the guest starts at the offered place", at.HasValue && PlOff(at.Value, new Vector3(EmStartX, 0f, EmStartZ)) < 5f, $"{at}");
            var pc = p == null ? null : ModInterop.As<ModdablePlayerController>(p.GameController);
            Check($"empty: {what}: the sandbox's spawn menu is off for the guest", pc && !pc.IsSandboxEnabled(), pc ? "" : "no ModdablePlayerController");
        }

        private ModPlayerPlace? EmPlace()
        {
            if (_emFloor.HasValue) return new ModPlayerPlace { Position = _emFloor.Value };
            // On arrival this is asked before the lawn can be found: it's at 20.0 everywhere.
            var at = new Vector3(EmStartX, 50f, EmStartZ);
            at.y = ModWorldObjects.Ground(at, 100f, out float height) ? height + 0.3f : 20.3f;
            return new ModPlayerPlace { Position = at };
        }

        private static int EmCharacter(ModPlayer p)
        {
            var ch = (p?.GameController as PlayerController)?.GetPlayerCharacter();
            return ch ? ch.GetInstanceID() : 0;
        }

        private static bool EmFresh(ModPlayer p, int old) => EmCharacter(p) != 0 && EmCharacter(p) != old && p.IsDead == false;

        // Moving the guest there, with and without mods on its side: teleport, landing, seats, respawn, death, falling.
        private IEnumerator EmMoves()
        {
            var p = Remote;
            var start = EmPlace()?.Position;
            var far = start.HasValue ? PlGround(start.Value + new Vector3(200f, 0f, 0f)) : null;
            if (p == null || !far.HasValue) { Check("empty moves: a guest, and ground 200 m from its start place", false, $"{start}"); yield break; }

            var move = new PlMove();
            p.Teleport(this, far.Value, null, true, move.Done);
            yield return PlAnswer(move);
            Check("empty moves: the guest is teleported 200 m and stands", move.Ok && PlNear(p.Position, far.Value, 3f), $"{move.Show}, {p.Position}");
            if (HasPartner) yield return Step("em-at", PlText(far.Value.x, far.Value.y, far.Value.z), 30f);

            var prefab = PlCar();
            GameObject a = null, b = null;
            if (prefab != null)
            {
                yield return PlSpawn(prefab, far.Value + new Vector3(0f, 2f, 7f), 0f, x => a = x);
                yield return PlSpawn(prefab, far.Value + new Vector3(7f, 2f, 7f), 0f, x => b = x);
            }
            var cars = new List<GameObject> { a, b };
            if (!a || !b) Check("empty moves: two cars spawn", false);
            else
            {
                yield return Wait(3f);
                ModMoveResult sit = null;
                p.EnterVehicle(this, a, ModVehicleSeat.Driver, x => sit = x);
                yield return Until(() => sit != null, 30f);
                Check("empty moves: the guest gets the driver's seat", sit?.Status == ModMoveStatus.Done && p.IsSeated == true, $"{sit}");
                if (sit?.Status == ModMoveStatus.Done)
                {
                    ModVehicleMoveResult swap = null;
                    ModVehicles.MovePlayers(this, sit.Vehicle, b, x => swap = x);
                    yield return Until(() => swap != null, 30f);
                    Check("empty moves: a swap takes the guest along", swap?.Status == ModMoveStatus.Done && swap.Moved.Count == 1 && p.IsSeated == true, $"{swap}");
                    cars.Add(sit.Vehicle);
                    cars.Add(swap?.Vehicle);
                }
                var off = PlTeleport(p, far.Value);
                yield return PlAnswer(off);
                Check("empty moves: a seated guest is teleported out", off.Ok && p.IsSeated == false, off.Show);
            }
            foreach (var car in cars.Where(x => x).Distinct().ToList())
            {
                var veh = car.GetComponentInChildren<PlayerVehicle>(true);
                try { if (veh) veh.DestroyGameObject(); else UnityEngine.Object.Destroy(car); }
                catch (Exception) { UnityEngine.Object.Destroy(car); }
            }
            yield return Wait(1f);

            int old = EmCharacter(p);
            ModMoveResult respawn = null;
            p.Respawn(this, x => respawn = x);
            yield return Until(() => respawn != null, 30f);
            yield return Wait(2f);
            Check("empty moves: Respawn brings the guest back at its start place",
                respawn?.Status == ModMoveStatus.Done && EmFresh(p, old) && PlNear(p.Position, start.Value, 5f), $"{respawn}, {p.Position}");

            var out1 = PlTeleport(p, far.Value);
            yield return PlAnswer(out1);
            yield return Wait(2f);
            old = EmCharacter(p);
            var ch = (p.GameController as PlayerController)?.GetPlayerCharacter();
            if (!ch) { Check("empty moves: the guest has a character", false); yield break; }
            ch.Kill(1f);
            var revived = new Outcome();
            yield return Until(() => EmFresh(p, old), 90f, revived);
            yield return Wait(2f);
            Check("empty moves: after a death the guest comes back at its start place", EmFresh(p, old) && PlNear(p.Position, start.Value, 5f),
                $"{p.Position}, {revived.Seconds:F0} s");
            if (HasPartner) yield return Step("em-at", PlText(start.Value.x, start.Value.y, start.Value.z), 30f);

            // A floor 400 m up on the host, as a map builds one, with the start place on it.
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = start.Value + Vector3.up * 400f;
            floor.transform.localScale = new Vector3(20f, 1f, 20f);
            var top = floor.transform.position + Vector3.up * 0.5f;
            _emFloor = top + Vector3.up * 0.5f;
            var up = PlTeleport(p, _emFloor.Value);
            yield return PlAnswer(up);
            _emPlaces.Below = top.y - 20f;
            old = EmCharacter(p);
            yield return Wait(8f);
            Check("empty moves: on a floor above Below the guest stays", up.Ok && EmCharacter(p) == old, $"{up.Show}, {p.Position}");
            var over = PlTeleport(p, _emFloor.Value + new Vector3(30f, 0f, 0f));
            yield return PlAnswer(over);
            yield return Until(() => EmFresh(p, old), 30f);
            yield return Wait(3f);
            Check("empty moves: a guest who falls below Below comes back at the start with a new character",
                EmFresh(p, old) && PlNear(p.Position, _emFloor.Value, 4f) && p.IsKnockedOut == false,
                $"{p.Position}, wanted {_emFloor}, knocked out {p.IsKnockedOut}");
            if (HasPartner) yield return Step("em-at", PlText(_emFloor.Value.x, _emFloor.Value.y, _emFloor.Value.z), 30f);
            _emPlaces.Below = null;
            _emFloor = null;
            var down = PlTeleport(p, start.Value);
            yield return PlAnswer(down);
            UnityEngine.Object.Destroy(floor);
        }

        // Back on the island.
        private IEnumerator EmHome(string what, Action<int?> money)
        {
            yield return Until(() => Remote?.Money.HasValue == true, 60f);
            var p = Remote;
            Check($"empty: {what}: on the island, the guest's money reads again", ModWorld.Kind == WorldKind.Island && p?.Money != null, $"{ModWorld.Kind}, {p?.Money}");
            money(p?.Money);
            Check($"empty: {what}: the setting has the island's value on the host", _emMem.Value == 1, $"{_emMem.Value}");
            if (!HasPartner) yield break;
            yield return Step("em-kind", "Island", 60f);
            yield return Step("em-mem", "1", 30f);
            yield return Wait(15f);   // the guest's own save after the trip, if it makes one
            yield return Step("em-files", "", 60f);
        }

        // World objects beside a guest who is far from the host.
        private IEnumerator EmFarAway()
        {
            var p = Remote;
            var far = new Vector3(EmFarX, 0f, 0f);
            if (!ModWorldObjects.Ground(far + Vector3.up * 50f, 100f, out float height)) { Check("empty: ground 1,000 m out", false); yield break; }
            far.y = height + 1f;
            var moved = new Outcome();
            yield return MoveRemotePlayer(p, far, Quaternion.identity, moved);
            yield return Wait(3f);
            var at = Remote?.Position;
            var mine = Me?.Position;
            Check("empty: the guest stands 1,000 m out, far from the host", moved.Ok && at.HasValue && mine.HasValue && Vector3.Distance(at.Value, mine.Value) > 800f,
                $"{at}, host {mine}; {moved.Detail}");
            if (!at.HasValue) yield break;

            var spot = at.Value + new Vector3(3f, 0f, 0f);
            spot.y = ModWorldObjects.Ground(spot + Vector3.up * 10f, 40f, out float h) ? h + 0.6f : spot.y;
            ModWorldObject chair = null;
            ModRespawnResult? spawned = null;
            ModWorldObjects.Spawn(EmChair, spot, Quaternion.identity, (r, o) => { spawned = r; chair = o; });
            yield return Until(() => spawned.HasValue, 30f);
            Check("empty: far: a chair is spawned beside the guest", spawned == ModRespawnResult.Done && chair != null, $"{spawned}");
            if (chair == null) yield break;
            yield return Wait(1f);
            var aside = spot + new Vector3(0f, 0f, 2f);
            bool arrived = chair.IsHeld && !chair.Hold();   // Spawn hands it over held, so Hold refuses
            bool moved1 = chair.MoveHeld(aside, Quaternion.identity);
            yield return Wait(0.5f);
            ModRespawnResult? put = null;
            chair.PutDown(aside, Quaternion.identity, x => put = x);
            yield return Wait(2f);
            var there = chair.GameObject ? chair.GameObject.transform.position : Vector3.zero;
            Check("empty: far: it arrives held, is moved and put down", arrived && moved1 && put == ModRespawnResult.Done && Vector3.Distance(there, aside) < 1.5f,
                $"arrived held {arrived}, moved {moved1}, {put}, {there}, wanted {aside}");
            bool picked = chair.Hold();
            bool again = picked && chair.MoveHeld(aside + new Vector3(0f, 1f, 3f), Quaternion.identity);
            yield return Wait(0.5f);
            var away = chair.GameObject ? chair.GameObject.transform.position : Vector3.zero;
            chair.CancelHold();
            yield return Wait(2f);
            var back = chair.GameObject ? chair.GameObject.transform.position : Vector3.zero;
            Check("empty: far: picked up, moved away and brought back", again && Vector3.Distance(away, there) > 1.5f && Vector3.Distance(back, there) < 0.5f,
                $"picked {picked}, {there} -> {away} -> {back}");
            if (HasPartner)
                yield return Step("em-thing", PlText(back.x, back.y, back.z), 30f);
            yield return Wait(10f);   // a guest without mods looks around and saves
            var still = Remote?.Position;
            Check("empty: far: the guest is still where it stood", still.HasValue && Vector3.Distance(still.Value, at.Value) < 10f, $"{at} -> {still}");
        }

        private IEnumerator EmRejoin()
        {
            if (HasPartner)
            {
                var o = new Outcome();
                yield return ClientRejoin(o);
                Check("empty: the guest leaves and joins again there", o.Ok, o.Detail);
                yield break;
            }
            var pc = Remote?.GameController as PlayerController;
            var ch = pc ? pc.GetPlayerCharacter() : null;
            var spot = new Vector3(EmRejoinX, 0f, EmRejoinZ);
            if (!ch || !ModWorldObjects.Ground(spot + Vector3.up * 50f, 100f, out float height)) { Check("empty: the guest can be put on the rejoin spot", false); yield break; }
            spot.y = height + 1f;
            ch.SetPlayerPositionAndRotation(spot, Quaternion.identity, true);
            var gone = new Outcome();
            yield return Until(() => Remote == null, 90f, gone);
            Check("empty: the guest without mods leaves on the signal", gone.Ok, $"{gone.Seconds:F0} s");
            if (!gone.Ok) yield break;
            var back = new Outcome();
            yield return Until(() => Remote?.Position.HasValue == true, 420f, back);
            Check("empty: the guest without mods joins again there", back.Ok, $"{back.Seconds:F0} s");
        }

        // ================================================================== guest with the test

        private IEnumerator EmClient(string name, string arg)
        {
            var o = new Outcome();
            switch (name)
            {
                case "em-kind":
                    yield return Until(() => ModWorld.Kind.ToString() == arg, 45f, o);
                    Check($"empty guest: the world is {arg}", o.Ok, ModWorld.Kind.ToString());
                    break;
                case "em-mem":
                    int want = int.Parse(arg);
                    yield return Until(() => _emMem != null && _emMem.Value == want, 10f, o);
                    Check($"empty guest: the setting reads {want}", o.Ok, $"{_emMem?.Value}");
                    break;
                case "em-at":
                    var spot = PlVector(arg.Split('|'));
                    yield return Until(() => PlNear(Me?.Position, spot, 5f), 10f, o);
                    Check("empty guest: its own character is where the host put it", o.Ok, $"{Me?.Position}, wanted {spot}");
                    break;
                case "em-thing":
                    var a = arg.Split('|');
                    var at = new Vector3(PlFloat(a[0]), PlFloat(a[1]), PlFloat(a[2]));
                    yield return Until(() => UnityEngine.Object.FindObjectsOfType<DynamicObject>().Any(d =>
                        (d.GetAssetIdRaw() ?? "").Replace("-", "").ToLowerInvariant() == EmChair && Vector3.Distance(d.transform.position, at) < 3f), 10f, o);
                    Check("empty guest: the chair is where the host has it", o.Ok, $"{at}");
                    break;
                case "sq-list":
                    var c = arg.Split('|');
                    var middle = new Vector3(PlFloat(c[0]), 0f, PlFloat(c[1]));
                    Info($"empty guest: chairs near {middle}: {EmChairsSeen(middle)}");
                    StepData(EmChairs(middle));
                    break;
                case "em-save":
                    var written = SaveContents.SlotInfoWritten(_emDir);
                    bool? saved = null;
                    ModSaves.SaveNow(this, ok => saved = ok);
                    yield return Until(() => saved.HasValue, 45f);
                    var later = SaveContents.SlotInfoWritten(_emDir);
                    Check("empty guest: the game saves this PC's slot there", saved == true && later != null && (written == null || later > written),
                        $"{saved}, SlotInfo.sav {written:HH:mm:ss} -> {later:HH:mm:ss}");
                    EmFiles("there", true);
                    break;
                case "em-files":
                    EmFiles("back on the island", false);
                    break;
                default:
                    Check($"client: knows the case '{name}'", false);
                    break;
            }
        }

        // The picture counts only for a save made there; a save on the island takes its own.
        private void EmFiles(string when, bool picture)
        {
            var changed = _emBefore == null ? null : SaveContents.Changed(_emBefore, EmRead());
            if (changed != null && changed.Remove(SaveContents.PictureKey))
            {
                Info($"empty guest: the slot's picture differs {when}");
                if (picture) changed.Add(SaveContents.PictureKey);
            }
            Check($"empty guest: this PC's own save {when} is as before joining (date{(picture ? "" : " and picture")} aside)",
                changed != null && _emBefore.Count > 0 && changed.Count == 0,
                changed == null ? "not read before joining" : $"{_emBefore.Count} values; {changed.Count} differ: {string.Join(" | ", changed.Take(20))}");
            if (picture) Check("empty guest: the slot had a picture to keep", _emBefore != null && _emBefore.ContainsKey(SaveContents.PictureKey));
        }
    }
}
