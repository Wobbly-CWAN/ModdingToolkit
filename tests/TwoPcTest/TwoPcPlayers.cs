// 0.6.0, section "players": platform IDs and the host moving the client's players. This PC hosts over direct IP. Log lines
// state facts about an ID's shape only, never the ID.
using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Reflection;
using HawkNetworking;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace TwoPcTest
{
    public partial class TwoPc
    {
        private static readonly string[] PlCars = { "eccad1f5-dcf1-445f-8432-2a177628e547", "dfc882ff-731d-45e9-9095-bfcb8b343ea3" };

        // The client's watch: whether its player came near the armed spot.
        private bool _plCame, _plWatching;

        private sealed class PlMove
        {
            internal ModMoveResult Result;
            internal Action<ModMoveResult> Done => r => Result = r;
            internal string Show => Result == null ? "no answer" : Result.ToString();
            internal bool Ok => Result != null && Result.Status == ModMoveStatus.Done;
        }

        private PlMove PlTeleport(ModPlayer p, Vector3 at, Quaternion? rotation = null)
        {
            var m = new PlMove();
            p.Teleport(this, at, rotation, m.Done);
            return m;
        }

        private static IEnumerator PlAnswer(PlMove m) => Until(() => m.Result != null, 30f);

        private static string PlText(params float[] v) => string.Join("|", v.Select(f => f.ToString("R", CultureInfo.InvariantCulture)).ToArray());
        private static string PlVehicleId(GameObject vehicle)
        {
            var v = vehicle ? vehicle.GetComponentInChildren<PlayerVehicle>(true) : null;
            return v && v.networkObject != null ? v.networkObject.GetNetworkID().ToString() : "";
        }

        // Said on the host for a client without the kit, whose own log is read against it, then checked on a client with the kit.
        private IEnumerator PlInVehicle(GameObject vehicle)
        {
            var id = PlVehicleId(vehicle);
            Info($"rows: client should be in vehicle {id} {PlUtc}");
            yield return Step("pl-seated", id);
            yield return Wait(1f);
        }

        // The vehicle this PC's own copy of the player's interactor is in.
        private static string PlEnteredId(ModPlayer p)
        {
            var action = ((PlayerController)p.GameController).GetPlayerControllerInteractor()?.GetEnteredAction() as Component;
            return action ? PlVehicleId(action.GetComponentInParent<PlayerVehicle>()?.gameObject) : "";
        }

        private static float PlFloat(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        private static Vector3 PlVector(string[] parts) => new Vector3(PlFloat(parts[0]), PlFloat(parts[1]), PlFloat(parts[2]));

        private static bool PlNear(Vector3? p, Vector3 at, float metres)
        {
            if (!p.HasValue) return false;
            var d = p.Value - at;
            return new Vector2(d.x, d.z).magnitude <= metres && Mathf.Abs(d.y) <= 5f;
        }

        // The ground under a column, seen from 200 m up; players don't count.
        private static Vector3? PlGround(Vector3 column)
        {
            float best = float.MaxValue;
            Vector3? point = null;
            foreach (var h in Physics.RaycastAll(column + Vector3.up * 200f, Vector3.down, 400f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.distance >= best || !h.collider || h.collider.GetComponentInParent<PlayerCharacter>()) continue;
                best = h.distance;
                point = h.point + Vector3.up * 0.3f;
            }
            return point;
        }

        // The address as this test reads it from the player's connection, IPv4-mapped as IPv4, no scope.
        private static string PlAddress(object connection)
        {
            var peer = connection?.GetType().GetField("Peer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(connection);
            var end = peer?.GetType().GetProperty("EndPoint")?.GetValue(peer, null) as IPEndPoint;
            if (end == null) return null;
            var a = end.Address;
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            var s = a.ToString();
            int scope = s.IndexOf('%');
            return scope < 0 ? s : s.Substring(0, scope);
        }

        private static bool PlSteamSignedIn() =>
            HarmonyLib.AccessTools.TypeByName("Steamworks.SteamClient")?.GetProperty("IsValid")?.GetValue(null, null) is bool b && b;

        // ================================================================== host

        private IEnumerator HostPlayers()
        {
            var client = RemoteFirst;
            var me = Me;
            if (client == null || me == null) { Check("players: both players are there", false); yield break; }
            yield return Step("pl-wake");
            var mine = LocalPc(0).GetPlayerCharacter();
            if (mine) mine.GetRagdollController().Wakeup(true);
            yield return Wait(2f);

            // ---- P1 to P4: identity ----
            var connection = KitProbe.ConnectionOf(client);
            string address = PlAddress(connection);
            var id = client.PlatformId;
            var parsed = IPAddress.TryParse(id ?? "", out _);
            Check("players P1: the client's player is DirectIp, an IP address that matches the connection",
                client.Platform == ModPlatform.DirectIp && parsed && address != null && id == address, $"{client.Platform}, an address {parsed}, matches {id != null && id == address}");
            var byConnection = Net.PlatformIdOf(connection);
            Check("players P1: PlatformIdOf of the connection is the same", address != null && byConnection.Id == id && byConnection.Key == "DirectIp:" + address,
                byConnection + ", matches " + (byConnection.Id == id));
            bool readIt = Net.TryPlatformIdOf(connection, out var tried);
            Check("players P1: TryPlatformIdOf of the connection is true with the same ID", address != null && readIt && tried.Id == id,
                "read " + readIt + ", matches " + (tried.Id == id));
            if (!PlSteamSignedIn()) Skip("players P2: the host's own ID", "Steam not signed in");
            else Check("players P2: the host's own player is Steam", me.Platform == ModPlatform.Steam && me.PlatformId != null && me.PlatformId.Length == 17,
                me.Platform + ", 17 digits " + (me.PlatformId?.Length == 17));
            yield return Step("pl-ids");
            yield return Until(() => client.ReportedPlatform == "Steam", 5f);
            Check("players P4: the host sees Steam for the client's player", client.ReportedPlatform == "Steam", "'" + client.ReportedPlatform + "'");
            yield return Step("pl-reported");

            // ---- P5: near ----
            var home = me.Position;
            if (!home.HasValue) { Check("players: the host has a position", false); yield break; }
            var near = PlGround(home.Value + new Vector3(15f, 0f, 0f)) ?? PlGround(home.Value + new Vector3(0f, 0f, 15f));
            if (!near.HasValue) Skip("players P5 to P9", "no ground near the host");
            else
            {
                yield return PlPrepared("players P5", client, near.Value, 5f);

                // ---- P6: far, in the air ----
                yield return PlPrepared("players P6", client, home.Value + new Vector3(400f, 60f, 0f), 10f);
                var back = PlTeleport(client, near.Value);
                yield return PlAnswer(back);
                Check("players P6: and back near the host", back.Ok, back.Show);
                yield return Wait(3f);

                yield return PlSeated(client, near.Value);
                yield return PlSeats(client, me, near.Value);
                yield return PlLandings(client, near.Value);
                yield return PlMoving(client, me);
                yield return PlRespawns(client, near.Value);
            }

            yield return PlGuest(home.Value);
        }

        // A Teleport of the client's player, with its "skip the pop-in" note counted on both sides and watched on the client.
        private IEnumerator PlPrepared(string what, ModPlayer client, Vector3 at, float seconds)
        {
            var before = new StepCall();
            yield return Step("pl-preps", before);
            int sent = KitProbe.MovePrepsSent();
            yield return Step("pl-arm", PlText(at.x, at.y, at.z));
            var m = PlTeleport(client, at);
            yield return PlAnswer(m);
            Check(what + ": Teleport is Done", m.Ok, m.Show);
            yield return Step("pl-armed", seconds.ToString(CultureInfo.InvariantCulture));
            var after = new StepCall();
            yield return Step("pl-preps", after);
            int.TryParse(before.Data, out var was);
            int.TryParse(after.Data, out var now);
            Check(what + ": one note to skip the pop-in, sent and received", KitProbe.MovePrepsSent() == sent + 1 && now == was + 1,
                $"sent {KitProbe.MovePrepsSent() - sent}, received {now - was}");
        }

        private IEnumerator PlSeated(ModPlayer client, Vector3 near)
        {
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            var prefab = !vm ? null : ModInterop.Items<AllVehiclesAssetReferences>(vm.allVehiclesAssetReferences).Where(x => x)
                .SelectMany(x => ModInterop.Items<VehicleAssetReference>(x.vehicleAssetReferences))
                .FirstOrDefault(x => x != null && x.prefab != null && PlCars.Contains(x.guidStr))?.prefab;
            var spawn = ModInterop.Method(typeof(NetworkPrefab), nameof(NetworkPrefab.SpawnNetworkPrefab),
                typeof(AssetReference), typeof(Action<HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
            var at = client.Position;
            if (prefab == null || spawn == null || !at.HasValue) { Skip("players P7", "no car to spawn"); yield break; }
            HawkNetworkBehaviour car = null;
            bool done = false;
            ModInterop.Call(spawn, null, prefab, (Action<HawkNetworkBehaviour>)(nb => { car = nb; done = true; }), at.Value + new Vector3(0f, 2f, 5f), Quaternion.identity, null, false);
            yield return Until(() => done, 20f);
            if (!car) { Check("players P7: the car spawns", false); yield break; }
            yield return Wait(3f);
            var action = car.GetComponentInChildren<ActionEnterExitInteract>(true);
            var pc = (PlayerController)client.GameController;
            for (int tries = 0; tries < 3 && client.IsSeated != true; tries++)
            {
                action.RequestEnter(pc);
                yield return Until(() => client.IsSeated == true, 5f);
            }
            if (client.IsSeated != true) Check("players P7: the client's player sits in the car", false);
            else
            {
                yield return Step("pl-seated");
                var spot = PlGround(near + new Vector3(0f, 0f, 8f)) ?? near;
                var m = PlTeleport(client, spot);
                yield return PlAnswer(m);
                Check("players P7: a seated player is teleported out", m.Ok && client.IsSeated == false, $"{m.Show}, seated {client.IsSeated}");
                yield return Step("pl-unseated", PlText(spot.x, spot.y, spot.z));
            }
            var veh = car.GetComponentInChildren<PlayerVehicle>(true);
            try { if (veh) veh.DestroyGameObject(); else UnityEngine.Object.Destroy(car.gameObject); }
            catch (Exception) { UnityEngine.Object.Destroy(car.gameObject); }
            yield return Wait(1f);
        }

        // 0.8.0: the toolkit seats the client's player, changes their seat, swaps the vehicle with the host riding along, and
        // stands them up where they're teleported.
        private IEnumerator PlSeats(ModPlayer client, ModPlayer me, Vector3 near)
        {
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            var prefab = !vm ? null : ModInterop.Items<AllVehiclesAssetReferences>(vm.allVehiclesAssetReferences).Where(x => x)
                .SelectMany(x => ModInterop.Items<VehicleAssetReference>(x.vehicleAssetReferences))
                .FirstOrDefault(x => x != null && x.prefab != null && PlCars.Contains(x.guidStr))?.prefab;
            var spawn = ModInterop.Method(typeof(NetworkPrefab), nameof(NetworkPrefab.SpawnNetworkPrefab),
                typeof(AssetReference), typeof(Action<HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
            if (prefab == null || spawn == null) { Skip("players seats", "no car to spawn"); yield break; }
            var cars = new HawkNetworkBehaviour[2];
            for (int i = 0; i < cars.Length; i++)
            {
                int n = i;
                ModInterop.Call(spawn, null, prefab, (Action<HawkNetworkBehaviour>)(nb => cars[n] = nb), near + new Vector3(7f * i, 2f, 8f), Quaternion.identity, null, false);
                yield return Until(() => cars[n], 20f);
            }
            if (!cars[0] || !cars[1]) { Check("players seats: two cars spawn", false); yield break; }
            yield return Wait(3f);

            ModMoveResult r = null;
            client.EnterVehicle(this, cars[0].gameObject, ModVehicleSeat.Driver, x => r = x);
            yield return Until(() => r != null, 30f);
            Check("players seats: the client's player gets the driver's seat", r?.Status == ModMoveStatus.Done && r.Vehicle, $"{r}");
            var first = r?.Vehicle;
            if (!first) yield break;
            yield return PlInVehicle(first);

            r = null;
            client.EnterVehicle(this, cars[1].gameObject, ModVehicleSeat.Driver, x => r = x);
            yield return Until(() => r != null, 30f);
            Check("players seats: seated from another seat", r?.Status == ModMoveStatus.Done && r.Vehicle && r.Vehicle != first, $"{r}");
            var from = r?.Vehicle;
            if (!from) yield break;
            yield return PlInVehicle(from);

            r = null;
            me.EnterVehicle(this, from, ModVehicleSeat.Passenger, x => r = x);
            yield return Until(() => r != null, 30f);
            Check("players seats: the host gets in as passenger", r?.Status == ModMoveStatus.Done, $"{r}");
            ModVehicleMoveResult swap = null;
            ModVehicles.MovePlayers(this, from, first, x => swap = x);
            yield return Until(() => swap != null, 30f);
            Check("players seats: a swap takes the client and the host along", swap?.Status == ModMoveStatus.Done && swap.Moved.Count == 2
                && swap.LeftOut.Count == 0 && swap.Moved[0].Equals(client), $"{swap}");
            yield return PlInVehicle(swap?.Vehicle);
            if (swap?.Vehicle) yield return PlManySwaps(client, swap.Vehicle, from);

            var spot = PlGround(near + new Vector3(0f, 0f, -8f)) ?? near;
            var out1 = PlTeleport(me, spot + new Vector3(4f, 0f, 0f));
            yield return PlAnswer(out1);
            var out2 = PlTeleport(client, spot);
            yield return PlAnswer(out2);
            yield return Wait(1f);
            var ch = ((PlayerController)client.GameController).GetPlayerCharacter();
            ch.GetRagdollController().Knockout();
            yield return Wait(1.5f);
            var land = new PlMove();
            client.Teleport(this, spot, Quaternion.Euler(0f, 90f, 0f), true, land.Done);
            yield return PlAnswer(land);
            Check("players seats: a knocked-out player lands on their feet", land.Ok, land.Show);
            yield return Wait(1f);
            yield return Step("pl-standing", PlText(spot.x, spot.y, spot.z));

            foreach (var car in cars.Concat(new[] { first ? first.GetComponent<HawkNetworkBehaviour>() : null, from ? from.GetComponent<HawkNetworkBehaviour>() : null }))
            {
                if (!car) continue;
                var veh = car.GetComponentInChildren<PlayerVehicle>(true);
                if (veh) veh.DestroyGameObject();
                else UnityEngine.Object.Destroy(car.gameObject);
            }
            yield return Wait(1f);
        }

        // What the host told the joined PCs the client's controller follows: one entry per message.
        private sealed class PlSent
        {
            internal long Stamp, After;   // the timestep read before and after the send; equal: that one was sent
            internal string Follows;
            internal bool Again;          // the toolkit's second message
        }

        private static readonly System.Collections.Generic.List<PlSent> PlSends = new System.Collections.Generic.List<PlSent>();
        private static PlayerController _plRecorded;

        private static void PlSendPrefix(PlayerController __instance, out PlSent __state)
        {
            __state = null;
            if (__instance != _plRecorded) return;
            var t = __instance.GetPlayerTransform();
            var nb = t ? t.GetComponentInParent<HawkNetworkBehaviour>() : null;
            __state = new PlSent
            {
                Stamp = (long)HawkNetworkManager.DefaultInstance.GetTimestep(),
                Follows = nb && nb.networkObject != null ? nb.networkObject.GetNetworkID().ToString() : "none",
                Again = new System.Diagnostics.StackTrace().ToString().Contains("TellTransform")
            };
        }

        private static void PlSendPostfix(PlSent __state)
        {
            if (__state == null) return;
            __state.After = (long)HawkNetworkManager.DefaultInstance.GetTimestep();
            PlSends.Add(__state);
        }

        // The client's rule: a message is taken only with a higher timestep than the last one taken.
        private static string PlTaken(System.Collections.Generic.IEnumerable<PlSent> sends)
        {
            long last = long.MinValue;
            string follows = "";
            foreach (var s in sends)
            {
                if (s.Stamp <= last) continue;
                last = s.Stamp;
                follows = s.Follows;
            }
            return follows;
        }

        // Swaps back and forth until the two messages of a swap have shared a millisecond 3 times (30 to 60 swaps).
        private IEnumerator PlManySwaps(ModPlayer client, GameObject occupied, GameObject empty)
        {
            var target = HarmonyLib.AccessTools.Method(typeof(PlayerController), "ServerInformPlayerTransform");
            if (target == null) { Check("rows: many swaps: the game's ServerInformPlayerTransform is found", false); yield break; }
            var harmony = new HarmonyLib.Harmony("cwan.twopctest.transform");
            _plRecorded = (PlayerController)client.GameController;
            harmony.Patch(target, new HarmonyLib.HarmonyMethod(typeof(TwoPc), nameof(PlSendPrefix)),
                new HarmonyLib.HarmonyMethod(typeof(TwoPc), nameof(PlSendPostfix)));
            int swaps = 0, done = 0, right = 0, same = 0, lost = 0, again = 0, split = 0;
            while (swaps < 60 && (swaps < 30 || lost < 3))
            {
                var veh = empty ? empty.GetComponentInChildren<PlayerVehicle>(true) : null;
                if (!occupied || !veh) break;
                veh.ServerSetGameObjectActive(true);
                yield return Wait(0.5f);
                PlSends.Clear();
                ModVehicleMoveResult r = null;
                ModVehicles.MovePlayers(this, occupied, empty, x => r = x);
                yield return Until(() => r != null, 30f);
                swaps++;
                if (r?.Status != ModMoveStatus.Done || !r.Vehicle) { Info($"rows: many swaps: {swaps}: {r}"); break; }
                done++;
                var id = PlVehicleId(r.Vehicle);
                var sends = PlSends.ToList();
                var game = sends.Where(x => !x.Again).ToList();
                bool shared = game.Count >= 2 && game[game.Count - 1].Stamp == game[game.Count - 2].Stamp;
                bool without = PlTaken(game) != id, with = PlTaken(sends) == id;
                if (shared) same++;
                if (without) lost++;
                if (with) right++;
                if (sends.Any(x => x.Again)) again++;
                if (sends.Any(x => x.Stamp != x.After)) split++;
                Info($"rows: many swaps: {swaps}, vehicle {id}, sent {string.Join(", ", sends.Select(x => $"{x.Stamp}{(x.After != x.Stamp ? "-" + x.After : "")}:{x.Follows}{(x.Again ? " (again)" : "")}").ToArray())}; "
                    + $"taken {PlTaken(sends)}, without the second {PlTaken(game)}");
                if (client.Peer != null) yield return Step("pl-seated", id);   // a plain client's own log has follows=
                yield return Wait(0.7f);
                empty = occupied;
                occupied = r.Vehicle;
            }
            harmony.UnpatchSelf();
            _plRecorded = null;
            var said = $"{swaps} swaps, {done} Done, second message sent {again}, same millisecond: {same} of {swaps}; "
                + $"without the second message wrong: {lost}; with it wrong: {done - right}; stamps that changed during a send: {split}";
            Check("rows: many swaps: every swap is Done and the client's rule ends on the new vehicle", done == swaps && swaps >= 30 && right == swaps && again == swaps, said);
            if (lost == 0) Skip("rows: many swaps: a lost message is made good", "the case never came up: " + said);
            else Check("rows: many swaps: a lost message is made good", right == swaps, said);
        }

        private IEnumerator PlRespawns(ModPlayer client, Vector3 near)
        {
            var old = new StepCall();
            yield return Step("pl-char", old);
            var m = new PlMove();
            client.Respawn(this, m.Done);
            yield return PlAnswer(m);
            Check("players P8: Respawn of the client's player is Done", m.Ok, m.Show);
            yield return Step("pl-newchar", old.Data ?? "0");

            yield return Step("pl-arm", PlText(near.x, near.y, near.z));
            var at = new PlMove();
            client.Respawn(this, near, Quaternion.Euler(0f, 180f, 0f), at.Done);
            yield return PlAnswer(at);
            Check("players P9: Respawn at a spot is Done", at.Ok, at.Show);
            yield return Step("pl-armed", "10");
            yield return Step("pl-yaw", "180");
        }

        private IEnumerator PlGuest(Vector3 home)
        {
            var join = new StepCall { Arg = "", Timeout = 200f };
            yield return Step("cmd-join", join);
            yield return Until(() => Net.Players.Count == 3, 30f);
            var guest = Net.Players.FirstOrDefault(p => !p.IsLocal && p.LocalPlayerId > 0);
            if (join.Data != "1" || guest == null) { Skip("players P10: a split-screen guest", "the client couldn't join a guest"); yield break; }
            yield return Wait(3f);
            var first = RemoteFirst;
            var spot = PlGround(home + new Vector3(10f, 0f, 0f)) ?? PlGround(home + new Vector3(0f, 0f, 10f));
            if (!spot.HasValue) Skip("players P10: moving the guest", "no ground near the host");
            else
            {
                var before = first.Position;
                var theirs = new StepCall();
                yield return Step("pl-pos", theirs);
                var m = PlTeleport(guest, spot.Value);
                yield return PlAnswer(m);
                Check("players P10: Teleport of the guest is Done", m.Ok, m.Show);
                yield return Wait(1f);
                yield return Step("pl-still", theirs.Data ?? "");
                var after = first.Position;
                float moved = before.HasValue && after.HasValue ? Vector3.Distance(before.Value, after.Value) : -1f;
                Check("players P10: the host sees the client's first player where it was", moved >= 0f && moved < 0.5f, $"{moved:0.00} m");
            }
            var d = guest.Disconnect(this, null, onlyThisPlayer: true);
            Check("players P10: the guest is dropped again", d == ModDisconnectResult.Done, $"{d}");
            yield return Until(() => Net.Players.Count == 2, 3f);
            yield return Step("cmd-guest-gone");
        }

        // ---- 0.8.0 rows for any joined player, with or without mods: the host measures; a client with the kit checks itself too ----

        // PeerMode = plain: the client is tests/NetPartner with no toolkit and [Observe] on, whose log says where it saw itself.
        private IEnumerator HostPlain()
        {
            var client = RemoteFirst;
            var me = Me;
            if (client == null || me == null || !me.Position.HasValue) { Check("plain: both players are there", false); yield break; }
            Check("plain: the client has no toolkit", client.Peer == null, $"{client.Peer}");
            var mine = LocalPc(0).GetPlayerCharacter();
            if (mine) mine.GetRagdollController().Wakeup(true);
            yield return Until(() => client.Position.HasValue && client.Money.HasValue, 30f);
            yield return Wait(2f);
            var near = PlGround(me.Position.Value + new Vector3(15f, 0f, 0f)) ?? PlGround(me.Position.Value + new Vector3(0f, 0f, 15f));
            if (!near.HasValue) { Check("plain: ground near the host", false); yield break; }

            // TakeMoney needs the toolkit on their PC: said beforehand, and nothing is taken.
            var had = client.Money;
            ModMoneyResult take = null;
            client.TakeMoney(this, 1, x => take = x);
            yield return Until(() => take != null, 15f);
            Check("plain: CanTakeMoney is false, and TakeMoney takes nothing", !client.CanTakeMoney && take?.Outcome == ModMoneyOutcome.NoToolkit
                && client.Money == had, $"{take}, {had} -> {client.Money}");

            yield return PlSeats(client, me, near.Value);
            yield return PlLandings(client, near.Value);
            yield return PlMoving(client, me);
        }

        private static PlayerCharacter PlChar(ModPlayer p) => ((PlayerController)p.GameController).GetPlayerCharacter();
        private static Vector3 PlFeet(ModPlayer p) => PlChar(p).GetPlayerCharacterMovement().GetCenterFeetPosition();
        private static float PlOff(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
        private static string PlUtc => "utc=" + DateTime.UtcNow.ToString("HHmmss.fff", CultureInfo.InvariantCulture);

        // Stands within "within" metres of the spot (feet), on the host; then the same on a client with the kit.
        private IEnumerator PlStands(string what, ModPlayer client, PlMove move, Vector3 at, float within)
        {
            yield return PlAnswer(move);
            yield return Wait(1.5f);
            var ch = PlChar(client);
            var feet = PlFeet(client);
            float off = PlOff(feet, at), hip = ch.GetHipRigidbody().position.y - feet.y;
            Check(what, move.Ok && ch.GetRagdollController().IsActiveRagdoll() && client.IsSeated == false && off <= within && hip >= 0.35f
                && Mathf.Abs(feet.y - at.y) <= 0.15f,
                $"{move.Show}, feet {off:0.000} m from the spot, {feet.y - at.y:0.00} m over it, hip {hip:0.00} m over the feet; spot ({at.x:0.00}, {at.y:0.00}, {at.z:0.00}) {PlUtc}");
            yield return Step("pl-feet", PlText(at.x, at.y, at.z, within));
        }

        // The feet's offset from the spot, along and across the way that yaw faces.
        private static string PlOffset(Vector3 feet, Vector3 at, float yaw)
        {
            var turn = Quaternion.Euler(0f, yaw, 0f);
            var d = feet - at;
            return string.Format(CultureInfo.InvariantCulture, "along {0:0.00} across {1:0.00} m",
                Vector3.Dot(d, turn * Vector3.forward), Vector3.Dot(d, turn * Vector3.right));
        }

        private sealed class PlTrail { internal Vector3? Before, Answer, Later; }

        // The feet every frame from the call on: the last one before the answer (after the first placing), and 0.3 s after it.
        private IEnumerator PlFollow(ModPlayer p, PlMove m, PlTrail trail)
        {
            while (m.Result == null)
            {
                trail.Before = PlFeet(p);
                yield return null;
            }
            yield return Wait(0.3f);
            trail.Later = PlFeet(p);
        }

        private void PlTrailInfo(string what, ModPlayer p, PlTrail t, Vector3 at)
        {
            Func<Vector3?, string> say = v => v.HasValue ? PlOffset(v.Value, at, 90f) : "not seen";
            Info($"{what}: feet before the answer {say(t.Before)}; at the answer {say(t.Answer)}; 0.3 s after {say(t.Later)}; at the end {say(PlFeet(p))}");
        }

        // Info only: the host's own player, limp, lands where the Game Pass run was off, facing two ways.
        private IEnumerator PlHostAtSpot2()
        {
            var me = Me;
            var home = me?.Position;
            var ground = PlGround(new Vector3(308.7f, 32f, 2.6f));
            if (!home.HasValue || !ground.HasValue) { Info("rows: host at (308.7, 2.6): no player or no ground"); yield break; }
            var at = ground.Value - Vector3.up * 0.25f;
            foreach (var yaw in new[] { 280f, 110f })
            {
                PlChar(me).GetRagdollController().Ragdoll();
                yield return Wait(1.5f);
                var m = new PlMove();
                me.Teleport(this, at, Quaternion.Euler(0f, yaw, 0f), true, m.Done);
                yield return PlAnswer(m);
                yield return Wait(1.5f);
                var feet = PlFeet(me);
                Info(string.Format(CultureInfo.InvariantCulture, "rows: host at (308.7, {0:0.00}, 2.6) yaw {1:0}: {2}, feet {3}, {4:0.000} m off, {5:0.00} m over the spot",
                    at.y, yaw, m.Show, PlOffset(feet, at, yaw), PlOff(feet, at), feet.y - at.y));
            }
            var back = PlTeleport(me, home.Value);
            yield return PlAnswer(back);
        }

        private PlMove PlLand(ModPlayer p, Vector3 at, Action done = null)
        {
            var m = new PlMove();
            p.Teleport(this, at, Quaternion.Euler(0f, 90f, 0f), true, r => { m.Done(r); done?.Invoke(); });
            return m;
        }

        private static object PlCar()
        {
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            return !vm ? null : ModInterop.Items<AllVehiclesAssetReferences>(vm.allVehiclesAssetReferences).Where(x => x)
                .SelectMany(x => ModInterop.Items<VehicleAssetReference>(x.vehicleAssetReferences))
                .FirstOrDefault(x => x != null && x.prefab != null && PlCars.Contains(x.guidStr))?.prefab;
        }

        private IEnumerator PlSpawn(object prefab, Vector3 at, float yaw, Action<GameObject> got)
        {
            var spawn = ModInterop.Method(typeof(NetworkPrefab), nameof(NetworkPrefab.SpawnNetworkPrefab),
                prefab is string ? typeof(string) : typeof(AssetReference), typeof(Action<HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
            HawkNetworkBehaviour made = null;
            if (prefab != null && spawn != null)
                ModInterop.Call(spawn, null, prefab, (Action<HawkNetworkBehaviour>)(nb => made = nb), at, Quaternion.Euler(0f, yaw, 0f), null, false);
            yield return Until(() => made, 20f);
            if (made) got(made.gameObject);
        }

        private static void PlRemove(GameObject go)
        {
            if (!go) return;
            var veh = go.GetComponentInChildren<PlayerVehicle>(true);
            if (veh) veh.DestroyGameObject();
            else UnityEngine.Object.Destroy(go);
        }

        private IEnumerator PlSit(ModPlayer client, GameObject car)
        {
            var sit = new PlMove();
            client.EnterVehicle(this, car, ModVehicleSeat.Driver, sit.Done);
            yield return PlAnswer(sit);
            yield return Wait(1f);
            Check("rows: the client's player gets into the car", sit.Ok && client.IsSeated == true, sit.Show);
        }

        // Limp; out of a seat; out of a seat and held in the same frame as the answer.
        private IEnumerator PlLandings(ModPlayer client, Vector3 near)
        {
            // PlGround lifts by 0.3 m: the spot is put back to just over the ground, so that the height can be checked.
            var spot = (PlGround(near + new Vector3(0f, 0f, -12f)) ?? near) - Vector3.up * 0.25f;
            PlChar(client).GetRagdollController().Ragdoll();
            yield return Wait(1.5f);
            yield return PlStands("rows: a limp player lands on their feet", client, PlLand(client, spot), spot, 0.3f);

            GameObject car = null;
            yield return PlSpawn(PlCar(), near + new Vector3(0f, 2f, 16f), 0f, x => car = x);
            if (!car) { Check("rows: a car spawns", false); yield break; }
            yield return Wait(3f);
            yield return PlSit(client, car);
            var trail = new PlTrail();
            var out1 = PlLand(client, spot, () => trail.Answer = PlFeet(client));
            StartCoroutine(PlFollow(client, out1, trail));
            yield return PlStands("rows: out of a seat, the feet land on the spot", client, out1, spot, 0.1f);
            PlTrailInfo("rows: out of a seat", client, trail, spot);

            yield return PlSit(client, car);
            var pc = (PlayerController)client.GameController;
            var body = PlChar(client).GetRagdollController();
            var keys = pc.GetPlayerControllerInputManager();
            bool held = false;
            var heldTrail = new PlTrail();
            var move = PlLand(client, spot, () =>
            {
                heldTrail.Answer = PlFeet(client);
                keys.DisablePlayerTransformInput(gameObject);
                body.LockRagdollState();
                held = true;
            });
            StartCoroutine(PlFollow(client, move, heldTrail));
            yield return PlStands("rows: out of a seat and held right after, the feet are on the spot", client, move, spot, 0.1f);
            PlTrailInfo("rows: out of a seat, held", client, heldTrail, spot);
            if (held)
            {
                body.UnlockRagdollState();
                keys.EnablePlayerTransformInput(gameObject);
            }
            PlRemove(car);
            yield return Wait(1f);
            yield return PlHostAtSpot2();
        }

        // MovePlayers with a speed while nobody presses a key: car to car with the host riding along, then into a plane.
        private IEnumerator PlMoving(ModPlayer client, ModPlayer me)
        {
            const string plane = "401b180b1fd5d2244816f8c7f9c14c78";   // yellow_plane
            // The lane the one-PC run found flat and clear (Steam 1.2, 2026-12-31): 60 m towards yaw 180.
            var back = new Vector3(293f, 39.5f, -267.3f);
            const float lane = 180f;
            var turn = Quaternion.Euler(0f, lane, 0f);
            Vector3 middle = back + turn * Vector3.forward * 6f + Vector3.up, right = turn * Vector3.right;
            // Both players go there first, so that the area is loaded on both PCs.
            var one = PlTeleport(me, back - right * 7f + Vector3.up * 0.3f);
            yield return PlAnswer(one);
            var two = PlTeleport(client, back + right * 7f + Vector3.up * 0.3f);
            yield return PlAnswer(two);
            yield return Wait(4f);
            GameObject start = null, car = null, flyer = null;
            var prefab = PlCar();
            yield return PlSpawn(prefab, middle - right * 4f, lane, x => start = x);
            yield return PlSpawn(prefab, middle, lane, x => car = x);
            yield return PlSpawn(plane, back + Vector3.up * 200f, lane + 180f, x => flyer = x);
            if (!start || !car || !flyer) { Check("rows: two cars and a plane spawn", false); yield break; }
            yield return Wait(1f);
            yield return PlSit(client, start);
            var ride = new PlMove();
            me.EnterVehicle(this, start, ModVehicleSeat.Passenger, ride.Done);
            yield return PlAnswer(ride);
            yield return Wait(1f);

            ModVehicleMoveResult drive = null;
            ModVehicles.MovePlayers(this, start, car, 25f, x => drive = x);
            yield return Until(() => drive != null, 15f);
            var from = car ? car.transform.position : Vector3.zero;
            yield return Wait(0.5f);
            if (!car) Check("rows: the car is still there", false);
            else
            {
                float went = Vector3.Distance(car.transform.position, from);
                Check("rows: a car given 25 m/s goes on with the client driving and the host riding", drive?.Status == ModMoveStatus.Done
                    && drive.Moved.Count == 2 && drive.LeftOut.Count == 0 && went > 8f && client.IsSeated == true && me.IsSeated == true,
                    $"{drive}, {went:0.0} m in 0.5 s, {PlUtc}");
                yield return PlInVehicle(car);
            }

            if (!car || !flyer) Check("rows: the plane is still there", false);
            else
            {
                // A plane has one seat: the host gets out, whatever the run of the car was.
                ModVehicleMoveResult fly = null;
                float nose = flyer.transform.eulerAngles.y;
                ModVehicles.MovePlayers(this, car, flyer, 50f, x => fly = x);
                yield return Until(() => fly != null, 15f);
                var at = flyer ? flyer.transform.position : Vector3.zero;
                yield return Wait(3f);
                if (!flyer) Check("rows: the plane is still there", false);
                else
                {
                    var moved = flyer.transform.position - at;
                    float off = Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(moved.x, moved.z) * Mathf.Rad2Deg, nose));
                    float speed = flyer.GetComponentInChildren<PlayerVehicleMovement>(true).GetRigidbody().velocity.magnitude;
                    Check("rows: the plane flies on with the client in it and no key pressed", fly?.Status == ModMoveStatus.Done
                        && moved.magnitude > 100f && off <= 15f && client.IsSeated == true && client.IsKnockedOut == false,
                        $"{fly}, {moved.magnitude:0} m in 3 s, {off:0.0} degrees off the nose, {-moved.y:0} m lower, {speed:0.0} m/s, {PlUtc}");
                    yield return PlInVehicle(flyer);
                }
            }

            yield return PlAnswer(PlTeleport(client, back + right * 7f + Vector3.up * 0.3f));
            yield return PlAnswer(PlTeleport(me, back - right * 7f + Vector3.up * 0.3f));
            foreach (var go in new[] { start, car, flyer }) PlRemove(go);
            yield return Wait(1f);
        }

        // ================================================================== client

        private IEnumerator PlWatch(Vector3 at)
        {
            _plCame = false;
            _plWatching = true;
            float until = Time.realtimeSinceStartup + 60f;
            while (_plWatching && !_plCame && Time.realtimeSinceStartup < until)
            {
                _plCame = PlNear(Me?.Position, at, 2f);
                yield return null;
            }
        }

        private IEnumerator PlClient(string name, string[] parts, Action<string> detail)
        {
            yield return Until(() => Me != null && Me.Position.HasValue, 30f);
            var me = Me;
            if (me == null) { Check($"client {name}: a local player", false); yield break; }
            var inv = CultureInfo.InvariantCulture;
            switch (name)
            {
                case "pl-wake":
                {
                    var ch = LocalPc(0).GetPlayerCharacter();
                    if (ch) ch.GetRagdollController().Wakeup(true);
                    break;
                }
                case "pl-ids":
                {
                    var hosts = Net.Players.Where(p => !p.IsLocal).ToList();
                    Check("client players P3: the host's players read Unknown", hosts.Count > 0 && hosts.All(p => p.PlatformId == null && p.Platform == ModPlatform.Unknown),
                        string.Join(", ", hosts.Select(p => p.Platform.ToString()).ToArray()));
                    var host = HawkNetworkManager.DefaultInstance.GetHost();
                    var seen = Net.PlatformIdOf(host);
                    Check("client players P3: PlatformIdOf the host's connection is an IP address", seen.Platform == ModPlatform.DirectIp && seen.Id == PlAddress(host),
                        seen + ", matches " + (seen.Id == PlAddress(host)));
                    if (!PlSteamSignedIn()) Skip("client players P3: the own ID", "Steam not signed in");
                    else Check("client players P3: its own player is Steam", me.Platform == ModPlatform.Steam && me.PlatformId != null && me.PlatformId.Length == 17,
                        me.Platform + ", 17 digits " + (me.PlatformId?.Length == 17));
                    break;
                }
                case "pl-reported":
                {
                    var host = Net.Players.FirstOrDefault(p => !p.IsLocal && p.LocalPlayerId == 0) ?? Remote;
                    yield return Until(() => host.ReportedPlatform == "Steam", 5f);
                    Check("client players P4: it sees Steam for the host's player", host.ReportedPlatform == "Steam", "'" + host.ReportedPlatform + "'");
                    break;
                }
                case "pl-preps":
                    StepData(KitProbe.MovePrepsReceived().ToString(inv));
                    break;
                case "pl-arm":
                    _plWatching = false;
                    yield return null;
                    StartCoroutine(PlWatch(PlVector(parts)));
                    break;
                case "pl-armed":
                {
                    yield return Until(() => _plCame, PlFloat(parts[0]));
                    _plWatching = false;
                    Check("client players: it sees itself at the spot", _plCame, me.Position.HasValue ? me.Position.Value.ToString("F1") : "no position");
                    break;
                }
                case "pl-seated":
                {
                    // With a network ID: in that vehicle, as IsSeated alone stays true when the change failed here.
                    var id = parts.Length > 0 ? parts[0] : "";
                    yield return Until(() => me.IsSeated == true && (id.Length == 0 || PlEnteredId(me) == id), 5f);
                    Check("client players P7: it is seated" + (id.Length == 0 ? "" : " in that vehicle"),
                        me.IsSeated == true && (id.Length == 0 || PlEnteredId(me) == id), $"{me.IsSeated}, in {PlEnteredId(me)}, want {id}");
                    break;
                }
                case "pl-unseated":
                {
                    var at = PlVector(parts);
                    yield return Until(() => me.IsSeated == false && PlNear(me.Position, at, 2f), 5f);
                    Check("client players P7: out of the seat and at the spot", me.IsSeated == false && PlNear(me.Position, at, 2f),
                        $"seated {me.IsSeated}, {me.Position}");
                    break;
                }
                case "pl-standing":
                {
                    var at = PlVector(parts);
                    var ch = LocalPc(0).GetPlayerCharacter();
                    Func<bool> stands = () => ch && ch.GetRagdollController().IsActiveRagdoll() && PlNear(me.Position, at, 1f)
                        && ch.GetHipRigidbody().position.y - ch.GetPlayerCharacterMovement().GetCenterFeetPosition().y >= 0.35f;
                    yield return Until(stands, 5f);
                    Check("client players seats: it stands at the spot", stands(), $"{me.Position}");
                    break;
                }
                case "pl-feet":
                {
                    var at = PlVector(parts);
                    float within = PlFloat(parts[3]);
                    var ch = LocalPc(0).GetPlayerCharacter();
                    Func<float> off = () => PlOff(ch.GetPlayerCharacterMovement().GetCenterFeetPosition(), at);
                    Func<bool> stands = () => ch && ch.GetRagdollController().IsActiveRagdoll() && me.IsSeated == false && off() <= within;
                    yield return Until(stands, 3f);
                    Check("client players rows: its own feet are on the spot", stands(), ch ? $"{off():0.000} m from the spot, seated {me.IsSeated}" : "no character");
                    break;
                }
                case "pl-char":
                    StepData(PlCharacterId().ToString(inv));
                    break;
                case "pl-newchar":
                {
                    int old = int.Parse(parts[0], inv);
                    yield return Until(() => PlCharacterId() != 0 && PlCharacterId() != old, 10f);
                    Check("client players P8: it has a new character", PlCharacterId() != 0 && PlCharacterId() != old, $"new {PlCharacterId() != old}");
                    break;
                }
                case "pl-yaw":
                {
                    yield return Wait(1f);
                    var ch = LocalPc(0).GetPlayerCharacter();
                    float body = ch ? ch.GetPlayerTransform().eulerAngles.y : -999f;
                    float? yaw = me.Yaw;
                    Check("client players P9: it faces the asked way, and Yaw reads it", Mathf.Abs(Mathf.DeltaAngle(body, PlFloat(parts[0]))) <= 20f
                        && yaw.HasValue && Mathf.Abs(Mathf.DeltaAngle(yaw.Value, body)) <= 5f, $"body {body:0}, Yaw {yaw:0}");
                    break;
                }
                case "pl-pos":
                {
                    var p = me.Position.Value;
                    StepData(PlText(p.x, p.y, p.z));
                    break;
                }
                case "pl-still":
                {
                    float moved = parts.Length == 3 && me.Position.HasValue ? Vector3.Distance(PlVector(parts), me.Position.Value) : -1f;
                    Check("client players P10: its first player didn't move", moved >= 0f && moved < 0.5f, $"{moved:0.00} m");
                    break;
                }
                default:
                    Check($"client: knows the case '{name}'", false);
                    break;
            }
        }

        private static int PlCharacterId()
        {
            var pc = LocalPc(0);
            var ch = pc ? pc.GetPlayerCharacter() : null;
            return ch ? ch.GetInstanceID() : 0;
        }
    }
}
