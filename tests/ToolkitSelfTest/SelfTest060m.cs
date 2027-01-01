// 0.6.0: platform IDs, Teleport and Respawn (--only platformid,playermoves,playersplit). One source for both editions; this
// PC is the host. Log lines state facts about an ID's shape only, never the ID.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string Pm6Command = "stest.tp";
        private bool _pm6CommandAdded;
        private Vector3 _pm6CommandTarget;
        private List<string> _pm6Order;
        private ModMoveResult _pm6CommandResult;

        private sealed class Pm6Move
        {
            internal ModMoveResult Result;
            internal int Calls;
            internal Action<ModMoveResult> Done => r => { Result = r; Calls++; };
            internal string Show => Result == null ? "no answer" : Result.ToString();
            internal bool Is(ModMoveStatus s) => Result != null && Result.Status == s;
            internal bool Is(ModMoveStatus s, string reason) => Is(s) && Result.Reason == reason;
        }

        private Pm6Move Pm6Teleport(ModPlayer p, Vector3 at, Quaternion? rotation = null)
        {
            var m = new Pm6Move();
            p.Teleport(this, at, rotation, m.Done);
            return m;
        }

        private static IEnumerator Pm6Answer(Pm6Move m, float limit) => WaitFor(() => m.Result != null, limit);

        private static PlayerCharacter Pm6Character(ModPlayer p) => ((PlayerController)p.GameController).GetPlayerCharacter();

        private static int Pm6CharacterId(ModPlayer p)
        {
            var ch = Pm6Character(p);
            return ch ? ch.GetInstanceID() : 0;
        }

        private static float Pm6Yaw(ModPlayer p) => Pm6Character(p).GetPlayerTransform().eulerAngles.y;

        private static float Pm6Off(ModPlayer p, Vector3 at) => p.Position.HasValue ? Vector3.Distance(p.Position.Value, at) : -1f;

        private static bool Pm6Near(ModPlayer p, Vector3 at) => p.Position.HasValue && Vector3.Distance(p.Position.Value, at) <= 2f;

        // The ground under a point beside the start spot, seen from 200 m up; players don't count.
        private static Vector3? Pm6Ground(Vector3 column)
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

        private static Vector3? Pm6Spot(Vector3 start, float dx)
        {
            var spot = Pm6Ground(start + new Vector3(dx, 0f, 0f)) ?? Pm6Ground(start + new Vector3(0f, 0f, dx));
            if (!spot.HasValue) Skip("players: a case at " + dx + " m", "no ground near the start spot");
            return spot;
        }

        private static IEnumerator Pm6Ready(ModPlayer p)
        {
            var pc = (PlayerController)p.GameController;
            if (p.IsSeated == true) { LeaveSeat(pc); yield return WaitFor(() => p.IsSeated == false, 5f); }
            var ch = pc.GetPlayerCharacter();
            if (ch) ch.GetRagdollController().Wakeup(true);   // nothing when they're up already
            yield return Wait(1f);
        }

        // ================================================================== identity

        private IEnumerator PlatformIdChecks060m()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority) { Check("platformid: a local player on the authority", false); yield break; }
            yield return Pm6Ready(p);
            using (var log = new LogCapture(true))
            {
                var conn = KitProbe.OwnConnection();
                string id = p.PlatformId;
                var platform = p.Platform;
                bool eos = GameInfo.UsesEosTransport;
                bool signedIn = eos ? KitProbe.EosUserConnected() : StGame.SteamSignedIn();
                if (!signedIn)
                {
                    Check("platformid I1: without a sign-in the own account reads Unknown", id == null && platform == ModPlatform.Unknown, "platform " + platform);
                    Skip("platformid I1: player 1's ID", eos ? "EOS not signed in" : "Steam not signed in");
                }
                else if (eos)
                {
                    bool shape = id != null && id.Length == 32;
                    Check("platformid I1: player 1's ID is this PC's Epic account", platform == ModPlatform.Epic && shape && id == KitProbe.EosUserId(),
                        shape ? "32 hex, the EOS user's: " + (id == KitProbe.EosUserId()) : "platform " + platform + ", not 32 characters");
                }
                else
                {
                    bool shape = id != null && id.Length == 17;
                    Check("platformid I1: player 1's ID is this PC's Steam account", platform == ModPlatform.Steam && shape && id == StGame.SteamOwnId(),
                        shape ? "17 digits, the Steam client's: " + (id == StGame.SteamOwnId()) : "platform " + platform + ", not 17 characters");
                }

                var own = Net.PlatformIdOf(conn);
                Check("platformid I2: PlatformIdOf of the own connection is player 1's", conn != null && own.Platform == platform && own.Id == id && (!signedIn || id != null),
                    "connection " + (conn != null) + ", " + own);
                Check("platformid I2: PlatformIdOf null and a string are Unknown", !Net.PlatformIdOf(null).Known && !Net.PlatformIdOf("x").Known);
                bool read = Net.TryPlatformIdOf(conn, out var tried);
                Check("platformid I2c: TryPlatformIdOf of the own connection is true when signed in, with PlatformIdOf's ID",
                    read == signedIn && tried.Platform == own.Platform && tried.Id == own.Id, "read " + read + ", " + tried);
                bool readNull = Net.TryPlatformIdOf(null, out var ofNull), readText = Net.TryPlatformIdOf("x", out var ofText);
                Check("platformid I2c: TryPlatformIdOf of null and a string is false and Unknown", !readNull && !readText && !ofNull.Known && !ofText.Known);

                if (id == null) Skip("platformid I2b: From and TryParseKey", "no own ID");
                else
                {
                    var made = ModPlatformId.From(platform, id);
                    var key = made.Key;
                    bool parsed = ModPlatformId.TryParseKey(key, out var back);
                    Check("platformid I2b: From and TryParseKey give the same ID back", made.Equals(own) && parsed && back.Equals(own), "parsed " + parsed);
                }

                var want = Old ? "" : StGame.GamePass ? "XboxWindows" : "Steam";   // before 1.0 the game reports no platform
                yield return WaitFor(() => p.ReportedPlatform != "", Old ? 0f : 5f);
                Check("platformid I3: ReportedPlatform", p.ReportedPlatform == want, "'" + p.ReportedPlatform + "'");

                string offId = "unread", offReported = "unread";
                var offPlatform = ModPlatform.Steam;
                var offConnection = new ModPlatformId();
                var offTried = new ModPlatformId();
                bool offRead = true;
                float? offYaw = 1f;
                Exception thrown = null;
                StGame.OnWorkerThread(() =>
                {
                    try
                    {
                        offId = p.PlatformId; offPlatform = p.Platform; offReported = p.ReportedPlatform;
                        offConnection = Net.PlatformIdOf(conn); offYaw = p.Yaw;
                        offRead = Net.TryPlatformIdOf(conn, out offTried);
                    }
                    catch (Exception e) { thrown = e; }
                });
                Check("platformid I5: off the main thread everything reads unknown",
                    thrown == null && offId == null && offPlatform == ModPlatform.Unknown && offReported == "" && !offConnection.Known && !offRead && !offTried.Known && !offYaw.HasValue,
                    thrown == null ? $"ID null {offId == null}, {offPlatform}, '{offReported}', yaw {offYaw}" : thrown.GetType().Name);

                var watch = Stopwatch.StartNew();
                for (int i = 0; i < 1000; i++) { var unused = p.PlatformId; }
                watch.Stop();
                double ms = watch.Elapsed.TotalMilliseconds;
                Check("platformid I6: 1000 reads are cheap", ms <= (StGame.GamePass ? 50.0 : 5.0), ms.ToString("0.00") + " ms");

                if (id == null) Skip("platformid I4: the ID stays out of text and logs", "no own ID");
                else
                {
                    yield return Wait(1f);
                    Check("platformid I4: ToString never shows the ID", p.ToString().IndexOf(id, StringComparison.OrdinalIgnoreCase) < 0 && own.ToString().IndexOf(id, StringComparison.OrdinalIgnoreCase) < 0);
                    // The game writes Epic IDs to its own log (the Unity source).
                    int leaks = log.Lines.Count(l => l.IndexOf(":Unity", StringComparison.Ordinal) < 0 && l.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0);
                    Check("platformid I4: no plugin log line holds the ID", leaks == 0, leaks + " lines");
                }
            }
        }

        // ================================================================== moves

        private IEnumerator PlayerMoveChecks060m()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority) { Check("playermoves: a local player on the authority", false); yield break; }
            yield return Pm6Ready(p);
            if (!p.Position.HasValue) { Check("playermoves: the player has a character", false); yield break; }
            var pc = (PlayerController)p.GameController;
            var start = p.Position.Value;
            // All spots now: the start area may unload during the far move.
            Vector3? s0 = Pm6Spot(start, 0f), s5 = Pm6Spot(start, 5f), s10 = Pm6Spot(start, 10f), s12 = Pm6Spot(start, 12f),
                s15 = Pm6Spot(start, 15f), s20 = Pm6Spot(start, 20f), s25 = Pm6Spot(start, 25f);
            object handle = null;
            ActionEnterExitInteract locked = null;
            bool cutscene = false;
            Action<ModCommandRan> ran = r =>
            {
                if (r.Command != Pm6Command) return;
                _pm6Order?.Add("ran " + r.Result + " " + r.Reason);
            };
            ModConsole.Ran += ran;
            try
            {
                // ---- M1: a near teleport ----
                if (s25.HasValue)
                {
                    using (var log = new LogCapture(true))
                    {
                        var m = Pm6Teleport(p, s25.Value);
                        yield return Pm6Answer(m, 3f);
                        yield return Frames(5);
                        Check("playermoves M1: a near Teleport is Done", m.Is(ModMoveStatus.Done) && m.Calls == 1 && m.Result.Reason == null && m.Result.Position.HasValue
                            && Vector3.Distance(m.Result.Position.Value, s25.Value) <= 2f, $"{m.Show}, done ran {m.Calls} times");
                        int lines = log.Lines.Count(l => l.Contains("[players] " + Guid + " teleported"));
                        Check("playermoves M1: one log line for it", lines == 1, lines + " lines");
                    }

                    // ---- M2, M3: rotation and Yaw ----
                    var turned = Pm6Teleport(p, s25.Value, Quaternion.Euler(0f, 90f, 0f));
                    yield return Pm6Answer(turned, 5f);
                    yield return Wait(1f);
                    float body = Pm6Yaw(p);
                    float? yaw = p.Yaw;
                    Check("playermoves M2: the rotation is applied, and Yaw reads it", turned.Is(ModMoveStatus.Done) && Mathf.Abs(Mathf.DeltaAngle(body, 90f)) <= 20f
                        && yaw.HasValue && Mathf.Abs(Mathf.DeltaAngle(yaw.Value, body)) <= 5f, $"{turned.Show}, body {body:0}, Yaw {yaw:0}");
                    var same = Pm6Teleport(p, s25.Value);
                    yield return Pm6Answer(same, 5f);
                    yield return Wait(1f);
                    float after = Pm6Yaw(p);
                    Check("playermoves M3: no rotation keeps the facing", same.Is(ModMoveStatus.Done) && Mathf.Abs(Mathf.DeltaAngle(after, body)) <= 20f,
                        $"{same.Show}, {body:0} then {after:0}");
                }

                // ---- M4: far, in the air ----
                {
                    var far = start + new Vector3(400f, 60f, 0f);
                    var m = Pm6Teleport(p, far);
                    yield return Pm6Answer(m, 30f);
                    Check("playermoves M4: a far Teleport is Done", m.Is(ModMoveStatus.Done), m.Show);
                    Check("playermoves M4: it waited for the chunk, which was loaded at the move", KitProbe.MoveLastWaitedChunk() && KitProbe.MoveLastChunkLoaded(),
                        $"waited {KitProbe.MoveLastWaitedChunk()}, loaded {KitProbe.MoveLastChunkLoaded()}");
                    float age = KitProbe.MoveLastNoDelayAge();
                    Check("playermoves M4: the loading delay was skipped right before the move", age >= 0f && age < 0.05f, age.ToString("0.000") + " s");
                    var back = s0.HasValue ? Pm6Teleport(p, s0.Value) : null;
                    if (back != null) yield return Pm6Answer(back, 30f);
                    if (back != null) Check("playermoves M4: and back", back.Is(ModMoveStatus.Done), back.Show);
                    yield return Wait(3f);
                    Check("playermoves M4: the chunk holders are gone", KitProbe.MoveChunkHolders() == 0, KitProbe.MoveChunkHolders() + " left");
                }

                // ---- M5, M6, M7: seats ----
                yield return EnsureCar();
                if (!P5Seated) Skip("playermoves M5 to M7", "no seated car");
                else
                {
                    var car = P5CarBody();
                    var action = _p5Car.GetComponentInChildren<ActionEnterExitInteract>(true);
                    if (s10.HasValue)
                    {
                        var carAt = car.position;
                        var m = Pm6Teleport(p, s10.Value);
                        yield return Pm6Answer(m, 15f);
                        float moved = Vector3.Distance(carAt, car.position);
                        Check("playermoves M5: a seated player is moved out of the car", m.Is(ModMoveStatus.Done) && p.IsSeated == false && moved < 1f,
                            $"{m.Show}, seated {p.IsSeated}, the car moved {moved:0.00} m");
                        bool? guard = StFields.Try(() => StFields.KnockoutAtSpeed(action));
                        Check("playermoves M6: the knockout guard is set and restored", KitProbe.MoveLastKnockoutGuard() == "set false, restored true" && guard == true,
                            $"'{KitProbe.MoveLastKnockoutGuard()}', the car's flag {guard}");
                    }

                    yield return EnsureCar();
                    if (!P5Seated) Skip("playermoves M7 and M15 locked", "no seated car");
                    else if (s12.HasValue)
                    {
                        locked = action;
                        action.SetLocked(true);
                        yield return Frames(5);
                        var m = Pm6Teleport(p, s12.Value);
                        yield return Pm6Answer(m, 1.5f);
                        Check("playermoves M7: a locked seat is StillSeated", m.Is(ModMoveStatus.StillSeated, p.Name + " can't leave that seat right now (it's locked, as in some jobs).")
                            && p.IsSeated == true, $"{m.Show}, seated {p.IsSeated}");

                        // ---- M15, the refused half ----
                        yield return Pm6Run(p, s12.Value);
                        Check("playermoves M15: the same command with the seat locked is Refused with the reason",
                            _pm6Order.Any(l => l.StartsWith("ran Refused ") && l.Contains("can't leave that seat")), string.Join(" | ", _pm6Order.ToArray()));
                        action.SetLocked(false);
                        locked = null;
                        yield return Frames(5);
                        LeaveSeat(pc);
                        yield return WaitFor(() => p.IsSeated == false, 5f);
                    }
                }

                // ---- M8: knocked out ----
                if (s15.HasValue)
                {
                    var ch = pc.GetPlayerCharacter();
                    var ragdoll = ch.GetRagdollController();
                    for (int attempt = 0; attempt < 3 && p.IsKnockedOut != true; attempt++)
                    {
                        yield return Wait(0.6f);
                        ragdoll.Knockout();
                        yield return WaitFor(() => p.IsKnockedOut == true, 1f);
                    }
                    if (p.IsKnockedOut != true) Skip("playermoves M8", "the game didn't knock the player out");
                    else
                    {
                        yield return Wait(0.5f);
                        var m = Pm6Teleport(p, s15.Value);
                        yield return Pm6Answer(m, 15f);
                        yield return Wait(1f);
                        var head = Pm6Head(ch);
                        float gap = head ? Vector3.Distance(head.position, ch.GetPlayerTransform().position) : -1f;
                        Check("playermoves M8: a knocked-out player arrives in one piece", m.Is(ModMoveStatus.Done) && gap >= 0f && gap <= 2f, $"{m.Show}, head {gap:0.00} m from the hip");
                    }
                    ragdoll.Wakeup(true);
                    yield return Wait(1f);
                }

                // ---- M9, M10: respawns ----
                {
                    int old = Pm6CharacterId(p);
                    var m = new Pm6Move();
                    p.Respawn(this, m.Done);
                    yield return Pm6Answer(m, 15f);
                    yield return Frames(10);
                    Check("playermoves M9: Respawn gives a new character", m.Is(ModMoveStatus.Done) && m.Calls == 1 && Pm6CharacterId(p) != old && Pm6CharacterId(p) != 0 && p.IsSeated == false,
                        $"{m.Show}, done ran {m.Calls} times, new {Pm6CharacterId(p) != old}, seated {p.IsSeated}");
                }
                if (s5.HasValue)
                {
                    int old = Pm6CharacterId(p);
                    var m = new Pm6Move();
                    p.Respawn(this, s5.Value, Quaternion.Euler(0f, 180f, 0f), m.Done);
                    yield return Pm6Answer(m, 25f);
                    yield return Wait(1f);
                    float yaw = Pm6Character(p) ? Pm6Yaw(p) : -999f;
                    Check("playermoves M10: Respawn at a spot, facing the asked way", m.Is(ModMoveStatus.Done) && Pm6CharacterId(p) != old
                        && Pm6Near(p, s5.Value) && Mathf.Abs(Mathf.DeltaAngle(yaw, 180f)) <= 20f, $"{m.Show}, {Pm6Off(p, s5.Value):0.0} m off, yaw {yaw:0}");

                    old = Pm6CharacterId(p);
                    var again = new Pm6Move();
                    p.Respawn(this, s5.Value, done: again.Done);
                    yield return Pm6Answer(again, 25f);
                    yield return Wait(1f);
                    float kept = Pm6Character(p) ? Pm6Yaw(p) : -999f;
                    Check("playermoves M10b: Respawn without a rotation keeps the facing", again.Is(ModMoveStatus.Done) && Pm6CharacterId(p) != old
                        && Mathf.Abs(Mathf.DeltaAngle(kept, yaw)) <= 20f, $"{again.Show}, {yaw:0} then {kept:0}");
                }

                // ---- M11: a respawn handle ----
                if (s20.HasValue)
                {
                    var h = StGame.NewHandle();
                    pc.SetAllowedToRespawn(h, false);
                    handle = h;
                    yield return Frames(5);
                    var m = new Pm6Move();
                    p.Respawn(this, m.Done);
                    Check("playermoves M11: a held respawn is RespawnNotAllowed at once",
                        m.Is(ModMoveStatus.RespawnNotAllowed, "The game doesn't let " + p.Name + " respawn right now (a job, a mission or sleeping)."), m.Show);
                    var tp = Pm6Teleport(p, s20.Value);
                    yield return Pm6Answer(tp, 15f);
                    Check("playermoves M11: Teleport ignores the handle", tp.Is(ModMoveStatus.Done), tp.Show);
                    pc.SetAllowedToRespawn(h, true);
                    handle = null;
                }

                // ---- M12: busy ----
                if (s12.HasValue)
                {
                    var first = Pm6Teleport(p, s12.Value);
                    var second = Pm6Teleport(p, s12.Value);
                    Check("playermoves M12: a second Teleport is Busy at once",
                        second.Is(ModMoveStatus.Busy, p.Name + " is already being moved by " + ((ToolkitMod)this).Info.Metadata.Name + "."), second.Show);
                    yield return Pm6Answer(first, 15f);
                    Check("playermoves M12: the first ends Done", first.Is(ModMoveStatus.Done), first.Show);
                }

                // ---- M13: bad input ----
                if (s12.HasValue)
                {
                    const string bad = "That position or rotation isn't a valid number.";
                    var nan = Pm6Teleport(p, new Vector3(float.NaN, s12.Value.y, s12.Value.z));
                    Check("playermoves M13: a NaN position is Failed at once", nan.Is(ModMoveStatus.Failed, bad), nan.Show);
                    var zero = Pm6Teleport(p, s12.Value, default(Quaternion));
                    var zeroRespawn = new Pm6Move();
                    p.Respawn(this, s12.Value, default(Quaternion), zeroRespawn.Done);
                    Check("playermoves M13: a zero rotation is Failed at once, nothing pending",
                        zero.Is(ModMoveStatus.Failed, bad) && zeroRespawn.Is(ModMoveStatus.Failed, bad) && KitProbe.MovesPending() == 0,
                        $"{zero.Show} / {zeroRespawn.Show}, pending {KitProbe.MovesPending()}");
                    using (var log = new LogCapture(true))
                    {
                        var long3 = Pm6Teleport(p, s12.Value, new Quaternion(0f, 0f, 0f, 3f));
                        yield return Pm6Answer(long3, 15f);
                        yield return Wait(1f);
                        var q = Pm6Character(p).GetPlayerTransform().rotation;
                        float length = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                        Check("playermoves M13: a long rotation is normalised", long3.Is(ModMoveStatus.Done) && Mathf.Abs(length - 1f) < 0.01f
                            && !log.Contains("Quaternion To Matrix conversion failed"), $"{long3.Show}, length {length:0.000}");
                    }
                    using (var log = new LogCapture(true))
                    {
                        var m = new Pm6Move();
                        p.Teleport(null, s12.Value, done: m.Done);
                        yield return Frames(2);
                        int warnings = log.Lines.Count(l => l.Contains("[players] Teleport or Respawn was called without a mod"));
                        Check("playermoves M13: no mod is Failed, with one warning", m.Is(ModMoveStatus.Failed) && warnings == 1, $"{m.Show}, {warnings} warnings");
                    }
                }

                // ---- M14: a worker thread ----
                if (s12.HasValue)
                {
                    var spot = s12.Value;
                    int pending = KitProbe.MovesPending();
                    var m = new Pm6Move();
                    int asked = 0, answered = -1;
                    Exception thrown = null;
                    StGame.OnWorkerThread(() =>
                    {
                        asked = Thread.CurrentThread.ManagedThreadId;
                        try { p.Teleport(this, spot, done: r => { answered = Thread.CurrentThread.ManagedThreadId; m.Done(r); }); }
                        catch (Exception e) { thrown = e; }
                    });
                    Check("playermoves M14: a worker thread is Failed at once, on that thread",
                        thrown == null && answered == asked && m.Is(ModMoveStatus.Failed, "Players can only be moved from the main thread.") && KitProbe.MovesPending() == pending,
                        $"{m.Show}, same thread {answered == asked}, pending {KitProbe.MovesPending()}{(thrown != null ? ", threw " + thrown.GetType().Name : "")}");
                }

                // ---- M15: a console command waits for the move ----
                if (s12.HasValue)
                {
                    yield return Pm6Run(p, s12.Value);
                    Check("playermoves M15: the line's Ran comes after done, as Ran",
                        _pm6Order.Count == 2 && _pm6Order[0] == "done" && _pm6Order[1].StartsWith("ran Ran"),
                        string.Join(" | ", _pm6Order.ToArray()) + (_pm6CommandResult != null ? "; " + _pm6CommandResult : ""));
                }

                // ---- M16: a cutscene ----
                if (Old)
                {
                    Check("playermoves M16: before 1.0 InCutscene reads null", p.InCutscene == null, $"{p.InCutscene}");
                    Skip("playermoves M16: in a cutscene both refuse at once", "this game version doesn't track cutscenes");
                    Skip("playermoves M16: the cutscene ends", "this game version doesn't track cutscenes");
                }
                else if (s12.HasValue)
                {
                    var ch = pc.GetPlayerCharacter();
                    ch.OwnerSetIsInCutscene(true);
                    cutscene = true;
                    yield return WaitFor(() => p.InCutscene == true, 3f);
                    var tp = Pm6Teleport(p, s12.Value);
                    var rs = new Pm6Move();
                    p.Respawn(this, rs.Done);
                    string why = p.Name + " is in a cutscene.";
                    Check("playermoves M16: in a cutscene both refuse at once", p.InCutscene == true && tp.Is(ModMoveStatus.InCutscene, why) && rs.Is(ModMoveStatus.InCutscene, why),
                        $"{p.InCutscene}, {tp.Show} / {rs.Show}");
                    ch.OwnerSetIsInCutscene(false);
                    cutscene = false;
                    yield return WaitFor(() => p.InCutscene == false, 3f);
                    Check("playermoves M16: the cutscene ends", p.InCutscene == false, $"{p.InCutscene}");
                }

                // ---- M17: dead (last) ----
                if (s0.HasValue)
                {
                    var ch = pc.GetPlayerCharacter();
                    ch.Kill(1f);
                    yield return WaitFor(() => p.IsDead == true, 1f);
                    var tp = Pm6Teleport(p, s0.Value);
                    var rs = new Pm6Move();
                    p.Respawn(this, rs.Done);
                    string why = p.Name + " is dead; the game respawns them by itself.";
                    Check("playermoves M17: a dead player is refused at once", tp.Is(ModMoveStatus.Dead, why) && rs.Is(ModMoveStatus.Dead, why), $"{tp.Show} / {rs.Show}");
                    yield return WaitFor(() => !ch && pc.GetPlayerCharacter() && p.IsDead == false, 15f);
                    if (!pc.GetPlayerCharacter())
                    {
                        Info("playermoves M17: no respawn after 15 s (a respawn picker?); asking for the first spawn point");
                        pc.ClientRequestRespawn(0);
                        yield return WaitFor(() => pc.GetPlayerCharacter(), 15f);
                    }
                    yield return Pm6Ready(p);
                    var back = Pm6Teleport(p, s0.Value);
                    yield return Pm6Answer(back, 15f);
                    Check("playermoves M17: and after the respawn, back to the start", back.Is(ModMoveStatus.Done), back.Show);
                }

                Check("playermoves: nothing is left pending", KitProbe.MovesPending() == 0, KitProbe.MovesPending() + " pending");
            }
            finally
            {
                ModConsole.Ran -= ran;
                _pm6Order = null;
                if (locked) locked.SetLocked(false);
                if (handle != null && pc) pc.SetAllowedToRespawn(StGame.Key(handle), true);
                if (cutscene && pc && pc.GetPlayerCharacter()) pc.GetPlayerCharacter().OwnerSetIsInCutscene(false);
            }
        }

        // Runs stest.tp to the spot and collects "done" and the line's Ran, in order.
        private IEnumerator Pm6Run(ModPlayer p, Vector3 at)
        {
            if (!_pm6CommandAdded)
            {
                _pm6CommandAdded = ModConsole.Add(this, new ModCommand(Pm6Command, "Self-test teleport", c =>
                    c.Player.Teleport(this, _pm6CommandTarget, done: r => { _pm6CommandResult = r; _pm6Order?.Add("done"); })));
            }
            _pm6CommandTarget = at;
            _pm6CommandResult = null;
            _pm6Order = new List<string>();
            P5Exec(Pm6Command);
            yield return WaitFor(() => _pm6Order.Any(l => l.StartsWith("ran ")), 30f);
        }

        private static Transform Pm6Head(PlayerCharacter ch)
        {
            var animator = ch.GetComponentInChildren<Animator>();
            var head = animator && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            return head ? head : ch.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "Head");
        }

        // ================================================================== split-screen

        private IEnumerator PlayerSplitChecks060m()
        {
            var first = Net.LocalPlayers.FirstOrDefault();
            if (first == null || !Net.IsAuthority) { Check("playersplit: a local player on the authority", false); yield break; }
            yield return Pm6Ready(first);
            var joined = new Outcome();
            yield return JoinLocalPlayer(joined);
            if (!joined.Ok) Skip("playersplit: every check", "no second local player");
            else yield return Pm6Split();
            yield return DropJoinedPlayers();
        }

        private IEnumerator Pm6Split()
        {
            yield return WaitFor(() => Net.LocalPlayers.Count > 1 && Net.LocalPlayers[1].Position.HasValue, 30f);
            if (Net.LocalPlayers.Count < 2) { Check("playersplit: two local players", false); yield break; }
            var p1 = Net.LocalPlayers[0];
            var p2 = Net.LocalPlayers[1];
            yield return Pm6Ready(p2);
            if (!p1.Position.HasValue) { Check("playersplit: player 1 has a character", false); yield break; }

            if (p1.PlatformId == null) Skip("playersplit S1: player 2's ID", "no own ID");
            else Check("playersplit S1: player 2 has this PC's ID", p2.PlatformId == p1.PlatformId && p2.Platform == p1.Platform, $"{p2.Platform}, the same: {p2.PlatformId == p1.PlatformId}");
            yield return WaitFor(() => p2.ReportedPlatform == p1.ReportedPlatform, 5f);
            Check("playersplit S1: and reports the same platform", p2.ReportedPlatform == p1.ReportedPlatform, $"'{p1.ReportedPlatform}' and '{p2.ReportedPlatform}'");

            var spot = Pm6Spot(p1.Position.Value, 8f);
            if (spot.HasValue)
            {
                var before = p1.Position.Value;
                var m = Pm6Teleport(p2, spot.Value);
                yield return Pm6Answer(m, 15f);
                float moved = p1.Position.HasValue ? Vector3.Distance(before, p1.Position.Value) : -1f;
                Check("playersplit S2: Teleport moves player 2 alone", m.Is(ModMoveStatus.Done) && moved >= 0f && moved < 0.5f, $"{m.Show}, player 1 moved {moved:0.00} m");
            }

            int old1 = Pm6CharacterId(p1);
            var rs = new Pm6Move();
            p2.Respawn(this, rs.Done);
            yield return Pm6Answer(rs, 15f);
            Check("playersplit S3: Respawn renews player 2 alone", rs.Is(ModMoveStatus.Done) && Pm6CharacterId(p1) == old1, $"{rs.Show}, player 1 the same: {Pm6CharacterId(p1) == old1}");
        }
    }
}
