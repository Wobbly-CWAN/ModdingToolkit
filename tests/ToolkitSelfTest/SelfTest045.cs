// ToolkitSelfTest: checks for ModdingToolkit 0.4.5's typed messages (toolkit-0.4.md, "Typed messages"). In a single-player
// world this machine is the authority, so ToHost and ToPlayer(local player) run here: the API, the payload format, the
// results and the handler rules are checked without a second machine. The wire is the offline NetLayerTests and the
// two-PC test.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using ModdingToolkit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator TypedChecks045()
        {
            var ch = Net.Channel(this, "cwan.selftest.typed");
            var p1 = Net.LocalPlayers.FirstOrDefault();
            Check("typed: in a session, as the authority", Net.InSession && Net.IsAuthority, $"session {Net.InSession}, authority {Net.IsAuthority}");
            if (p1 == null) { Check("typed: a local player", false); yield break; }

            var got = new List<(byte type, string text, int n, bool here, bool host, ModPlayer target)>();
            ch.On(1, m => got.Add((m.Type, m.Reader.ReadString(), m.Reader.ReadInt32(), m.IsFromThisMachine, m.IsFromHost, m.Target)));
            var r = ch.ToHost(1, w => { w.Write("hello ✓"); w.Write(42); });
            Check("typed: ToHost on the authority runs here, at once on the main thread", r == ModSendResult.RanHere && got.Count == 1, $"{r}, {got.Count} handled");
            if (got.Count == 1)
                Check("typed: the handler reads what write wrote (UTF-8), from this machine and the host, no target",
                    got[0].type == 1 && got[0].text == "hello ✓" && got[0].n == 42 && got[0].here && got[0].host && got[0].target == null,
                    $"{got[0].type} \"{got[0].text}\" {got[0].n} here {got[0].here} host {got[0].host} target {got[0].target}");

            ModPlayer targeted = null, own = null; uint? targetId = null;
            ch.On(2, m => { targeted = m.Target; targetId = m.TargetId; own = m.ReadOwnPlayer(); });
            r = ch.ToPlayer(p1, 2, w => w.Write(p1.NetworkId));
            Check("typed: ToPlayer(a local player) runs here, with Target and TargetId that player; ReadOwnPlayer accepts this machine's own player",
                r == ModSendResult.RanHere && targeted != null && targeted.Equals(p1) && targetId == p1.NetworkId && own != null && own.Equals(p1),
                $"{r}, target {targeted}, id {targetId}, own {own}");

            Check("typed: a null peer or player is NoPeer, never this machine", ch.To(null, 1, null) == ModSendResult.NoPeer && ch.ToPlayer(null, 1, null) == ModSendResult.NoPeer);
            Check("typed: ToClients with no clients queues to none", ch.ToClients(1, w => { w.Write("x"); w.Write(1); }) == 0);

            // Reply from a message that ran here runs here too.
            bool replied = false;
            ch.On(3, m => replied = true);
            ch.On(4, m => m.Reply(3, null));
            ch.ToHost(4, null);
            bool atOnce = replied;
            yield return Frames(2);
            Check("typed: Reply to a message that ran here runs here, by the next frame (a send from inside a handler never recurses)", !atOnce && replied, $"at once {atOnce}, later {replied}");

            // Two handlers that answer each other: one step a frame, no stack overflow, no frozen frame.
            int ping = 0, pong = 0;
            ch.On(8, m => { ping++; if (ping < 1000) m.Reply(9, null); });
            ch.On(9, m => { pong++; ch.ToHost(8, null); });
            ch.ToHost(8, null);
            int after0 = ping + pong;
            yield return Frames(10);
            int after10 = ping + pong;
            ch.On(8, null); ch.On(9, null);
            Check("typed: two handlers that answer each other here go one step a frame", after0 == 1 && after10 >= 5 && after10 <= 12, $"at once {after0}, after 10 frames {after10}");

            // MaxMessageSize holds here too, so a mod sees the limit before it plays online.
            int big = 0;
            ch.On(10, m => big++);
            ch.MaxMessageSize = 1000;
            r = ch.ToHost(10, w => w.Write(new byte[2000]));
            ch.MaxMessageSize = 64 * 1024;
            Check("typed: a message over the channel's MaxMessageSize is TooLarge and doesn't run, even here", r == ModSendResult.TooLarge && big == 0, $"{r}, handled {big}");
            ch.On(10, null);

            // One handler per type; null removes it.
            int first = 0, second = 0;
            ch.On(5, m => first++);
            ch.On(5, m => second++);
            ch.ToHost(5, null);
            ch.On(5, null);
            ch.ToHost(5, null);
            Check("typed: a second handler replaces the first; null removes it", first == 0 && second == 1, $"first {first}, second {second}");

            // A throwing handler doesn't reach the sender, and the next message is handled.
            int after = 0;
            ch.On(6, m => { if (after++ == 0) throw new InvalidOperationException("selftest: a throwing handler"); });
            bool threw = false;
            try { ch.ToHost(6, null); ch.ToHost(6, null); } catch { threw = true; }
            Check("typed: a handler that throws doesn't throw into the sender, and the next message is handled", !threw && after == 2, $"threw {threw}, handled {after}");

            // A message type with no handler is fine.
            Check("typed: a type with no handler runs nothing and still returns RanHere", ch.ToHost(200, null) == ModSendResult.RanHere);

            // MaxMessageSize: 1000 bytes to 1 MB, 64 KB by default.
            int def = ch.MaxMessageSize;
            ch.MaxMessageSize = 10; int low = ch.MaxMessageSize;
            ch.MaxMessageSize = 5_000_000; int high = ch.MaxMessageSize;
            ch.MaxMessageSize = def;
            Check("typed: MaxMessageSize is 64 KB by default and stays within 1000 bytes to 1 MB", def == 64 * 1024 && low == 1000 && high == 1024 * 1024, $"default {def}, low {low}, high {high}");

            // From another thread: write runs there, the handler on the main thread.
            int mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId, writeThread = 0, handlerThread = 0;
            ch.On(7, m => handlerThread = System.Threading.Thread.CurrentThread.ManagedThreadId);
            var t = new System.Threading.Thread(() => ch.ToHost(7, w => writeThread = System.Threading.Thread.CurrentThread.ManagedThreadId));
            t.Start();
            yield return WaitFor(() => handlerThread != 0, 3f);
            Check("typed: from another thread, write runs on that thread and the handler on the main thread",
                writeThread != 0 && writeThread != mainThread && handlerThread == mainThread, $"main {mainThread}, write {writeThread}, handler {handlerThread}");
            for (byte b = 1; b <= 10; b++) ch.On(b, null);
        }

        // ModUI.CloneButton on the main menu, beside the toolkit's own Mods button (cloned from the game's Options button).
        private IEnumerator CloneButtonChecks045()
        {
            var mm = UnityEngine.Object.FindObjectsOfType<UIMainMenu>(true).FirstOrDefault(m => m);
            var mods = mm ? FindButton(mm.transform.root, "Mods") : null;
            if (!mods) { CheckMenu("clone button: the main menu's Mods button is there to work beside", false); yield break; }
            // The cloner's rule: a button alone in a holder that sits in a layout is cloned with its holder.
            Transform UnitOf(Transform b)
            {
                var par = b.parent;
                return par && !par.GetComponent<LayoutGroup>() && par.parent && par.parent.GetComponent<LayoutGroup>() && par.GetComponentsInChildren<Selectable>(true).Length == 1 ? par : b;
            }
            var unit = UnitOf(mods.transform);
            var srcUnit = unit.parent.GetChild(Math.Max(0, unit.GetSiblingIndex() - 1));
            var source = srcUnit.GetComponentInChildren<Button>(true);
            if (!source || source == mods) { Check("clone button: the game's button before Mods", false); yield break; }

            var bad = ModUI.CloneButton(this, null, "x", () => { });
            Check("clone button: no source gives an inactive handle with an Error, no throw", !bad.Active && bad.Button == null && bad.Error != null, $"{bad}");

            // Manual: where the source is, nothing else changes.
            var before = StGame.Children(unit.parent).OfType<RectTransform>().ToDictionary(t => t, t => t.anchoredPosition);
            var srcNav = source.navigation;
            int clicks = 0;
            var h = ModUI.CloneButton(this, source, "Self-test manual", () => clicks++, ModUIPlacement.Manual);
            yield return Frames(2);
            string Text(ModUIButton b) => b.Button ? b.Button.GetComponentInChildren<TMP_Text>(true)?.text : null;
            Check("clone button (manual): made, with the label, a click event of its own and none of the game's handlers",
                h.Active && Text(h) == "Self-test manual" && h.Button.onClick.GetPersistentEventCount() == 0 && h.Visible, $"{h}, text '{Text(h)}'");
            var hUnit = UnitOf(h.Button.transform);
            bool laidOut = srcUnit.parent.GetComponent<LayoutGroup>();   // a layout group places the extra child, moving the others itself
            Check("clone button (manual): under the source's parent, right after it, and (with no layout group) nothing moved",
                hUnit.parent == srcUnit.parent && hUnit.GetSiblingIndex() == srcUnit.GetSiblingIndex() + 1 && (laidOut || before.All(kv => !kv.Key || kv.Key.anchoredPosition == kv.Value)),
                $"sibling {hUnit.GetSiblingIndex()} after {srcUnit.GetSiblingIndex()}, layout group {laidOut}");
            h.Button.onClick.Invoke();
            h.Label = "Self-test renamed";
            yield return null;
            Check("clone button: a click runs onClick once; Label changes the text", clicks == 1 && Text(h) == "Self-test renamed" && h.Label == "Self-test renamed", $"clicks {clicks}, text '{Text(h)}'");
            h.Visible = false;
            Check("clone button: Visible false hides it", !h.Visible && !hUnit.gameObject.activeSelf);
            h.Dispose(); h.Dispose();
            yield return Frames(2);
            Check("clone button: Dispose removes it (twice is harmless)", !h.Active && h.Button == null && !hUnit);

            // A throwing onClick is logged with the mod's name, never thrown into the game's click.
            var ht = ModUI.CloneButton(this, source, "Self-test throws", () => throw new InvalidOperationException("selftest: a throwing onClick"), ModUIPlacement.Manual);
            bool threw = false;
            try { ht.Button.onClick.Invoke(); } catch { threw = true; }
            Check("clone button: an onClick that throws doesn't throw into the click", ht.Active && !threw);
            ht.Dispose();

            // Next to the source: the toolkit makes room (0.9's row has no layout group) and links the arrows; Dispose puts
            // the neighbours and their arrows back.
            var hn = ModUI.CloneButton(this, source, "Self-test next", () => { });
            yield return Frames(3);
            Check("clone button (next to source): made and shown", hn.Active && hn.Visible, $"{hn}");
            if (srcNav.mode == Navigation.Mode.Explicit)
            {
                // Two copies of one source: source, second, first, then what followed. Removing the first keeps the second linked.
                var h2 = ModUI.CloneButton(this, source, "Self-test second", () => { });
                yield return Frames(3);
                bool row = source.navigation.selectOnRight == h2.Button;
                Selectable Next(Selectable s) => row ? s.navigation.selectOnRight : s.navigation.selectOnDown;
                Selectable Prev(Selectable s) => row ? s.navigation.selectOnLeft : s.navigation.selectOnUp;
                var first = hn.Button;
                var after = Next(first);
                bool chain = Next(source) == h2.Button && Next(h2.Button) == first && Prev(first) == h2.Button;
                bool pointedBack = after && Prev(after) == first;
                hn.Dispose();
                yield return Frames(2);
                bool kept = Next(source) == h2.Button && Next(h2.Button) == after && (!pointedBack || Prev(after) == h2.Button);
                Check("clone button: two copies of one source link in order, and removing the first keeps the second on the arrow path",
                    chain && kept, $"chain {chain}, kept {kept}, after {(after ? after.name : "none")}");
                h2.Dispose();
                yield return Frames(2);
            }
            else hn.Dispose();
            yield return Frames(3);
            var moved = before.Where(kv => kv.Key && (kv.Key.anchoredPosition - kv.Value).sqrMagnitude > 0.01f).Select(kv => kv.Key.name).ToList();
            var nav = source.navigation;
            Check("clone button (next to source): after Dispose every neighbour is back in place, and the source's arrows are its own again",
                moved.Count == 0 && nav.mode == srcNav.mode && nav.selectOnRight == srcNav.selectOnRight && nav.selectOnDown == srcNav.selectOnDown,
                $"moved: {string.Join(", ", moved)}; nav {nav.mode}");
            var p0 = ButtonLineProblems(mods, true, out var d0);
            Check("clone button: the Mods button still lines up with the row afterwards", p0 == "", p0 + " | " + d0);
        }

        // Another mod's prefix on RagdollController.Knockout (Cheats Menu's "No knockouts") stops the game's knockout; null when none.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string KnockoutBlockedBy045()
        {
            var m = HarmonyLib.AccessTools.Method(typeof(RagdollController), "Knockout", Type.EmptyTypes);
            var info = m == null ? null : HarmonyLib.Harmony.GetPatchInfo(m);
            if (info == null) return null;
            var owners = info.Prefixes.Select(p => p.owner)
                .Where(o => o != null && !o.StartsWith("cwan.moddingtoolkit") && !o.StartsWith("cwan.toolkitselftest")).Distinct().ToArray();
            return owners.Length == 0 ? null : string.Join(", ", owners);
        }

        // ModPlayer's nullable state reads, on this machine (the authority). Remote and client-side nulls are two-PC checks.
        private IEnumerator PlayerReadChecks045()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("reads: a local player", false); yield break; }
            var pc = (PlayerController)p1.GameController;
            if (p1.IsSeated == true) { LeaveSeat(pc); yield return WaitFor(() => p1.IsSeated == false, 5f); }
            var chr = pc.GetPlayerCharacter();
            if (!chr) { Check("reads: the player has a character", false); yield break; }

            var pos = p1.Position;
            Check("reads: Position is the character's body position", pos.HasValue && (pos.Value - chr.GetPlayerPosition()).sqrMagnitude < 0.01f, $"{pos} vs {chr.GetPlayerPosition()}");
            Check("reads: a standing player isn't dead, knocked out or seated", p1.IsDead == false && p1.IsKnockedOut == false && p1.IsSeated == false,
                $"dead {p1.IsDead}, knocked out {p1.IsKnockedOut}, seated {p1.IsSeated}");
            Check("reads: InWater is known", p1.InWater.HasValue, $"{p1.InWater}");
            bool tracksCutscenes = typeof(PlayerCharacter).GetMethod("IsInCutscene", Type.EmptyTypes) != null;
            Check(tracksCutscenes ? "reads: InCutscene is false outside a cutscene" : "reads: InCutscene is null on a game without it (0.9.6.5), and the other reads still work",
                tracksCutscenes ? p1.InCutscene == false : p1.InCutscene == null && p1.Position.HasValue, $"{p1.InCutscene}");

            // Off the main thread every read is null, never a throw.
            bool? offDead = true; Vector3? offPos = Vector3.one; bool done = false; Exception err = null;
            var t = new System.Threading.Thread(() => { try { offDead = p1.IsDead; offPos = p1.Position; } catch (Exception e) { err = e; } done = true; });
            t.Start();
            yield return WaitFor(() => done, 3f);
            Check("reads: off the main thread they read null", done && err == null && offDead == null && offPos == null, $"dead {offDead}, pos {offPos}, error {err?.GetType().Name}");

            // A knockout (the game's own, from the host) shows, and the wake-up clears it.
            var rc = chr.GetRagdollController();
            rc.Knockout();
            yield return Frames(3);
            bool? ko = p1.IsKnockedOut;
            rc.Wakeup(true);
            yield return WaitFor(() => p1.IsKnockedOut == false, 5f);
            var koBy = ko == true ? null : KnockoutBlockedBy045();
            if (koBy != null) Skip("reads: IsKnockedOut follows the game's knockout and wake-up", "another mod stops knockouts (" + koBy + ")");
            else Check("reads: IsKnockedOut follows the game's knockout and wake-up", ko == true && p1.IsKnockedOut == false, $"knocked out {ko}, after wake-up {p1.IsKnockedOut}");
            // The true cases that need a vehicle, water or a death: seen by hand (and on the two-PC test for remote players).
            Skip("reads: seated in a vehicle or a bed, IsSeated is true and Position is still the body, not the seat");
            Skip("reads: swimming, InWater is true");
            yield return Frames(30);
        }

        // A real death on this machine (the authority), twice, with no IsDead read between the death and the check, so only
        // the game's events can make these pass: the death event sets the toolkit's record (read once the dead character
        // has gone), a spawn event clears it (seen in the record itself, before any read), and the new character is
        // followed too (the second death). Free roam asks for the respawn in the frame the dead character goes, which
        // leaves no gap on the host (on a client the respawn comes later), so a test-only prefix holds that request and the
        // test makes it. Last in the run.
        private static bool _holdRespawn;
        private static bool HoldRespawnPrefix() => !_holdRespawn;   // FreemodeGamemode.OnServerPlayerDied: base is empty, then ClientRequestRespawn

        private static bool RecordSaysDead(ModPlayer p)
        {
            var set = HarmonyLib.AccessTools.Field(HarmonyLib.AccessTools.TypeByName("ModdingToolkit.PlayerReads"), "SeenDead")?.GetValue(null) as HashSet<uint>;
            return set != null && set.Contains(p.NetworkId);
        }

        private IEnumerator DeathChecks045()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();   // also lets the toolkit follow this controller's events
            if (p1 == null || !Net.IsAuthority) { Check("death: a local player on the authority", false); yield break; }
            var pc = (PlayerController)p1.GameController;
            if (p1.IsSeated == true) { LeaveSeat(pc); yield return WaitFor(() => p1.IsSeated == false, 5f); }
            if (!pc.GetPlayerCharacter()) { Check("death: the player has a character", false); yield break; }
            Check("death: alive before", p1.IsDead == false, $"{p1.IsDead}");

            var hold = new HarmonyLib.Harmony("cwan.toolkitselftest.respawn");
            var died = HarmonyLib.AccessTools.Method(typeof(FreemodeGamemode), "OnServerPlayerDied");
            if (died == null) { Check("death: free roam's death handler to hold the respawn", false); yield break; }
            hold.Patch(died, prefix: new HarmonyLib.HarmonyMethod(typeof(SelfTest), nameof(HoldRespawnPrefix)));
            // Which spawn events this machine fires (the toolkit follows both): for the notes.
            int clientSpawned = 0, serverSpawned = 0, killed = 0;
            Action<PlayerController, PlayerCharacter> onClient = (c, x) => clientSpawned++, onServer = (c, x) => serverSpawned++;
            Action<PlayerCharacter> onKilled = x => killed++;
            pc.onPlayerSpawned += onClient;
            pc.onServerPlayerSpawned += onServer;
            try
            {
                for (int round = 1; round <= 2; round++)
                {
                    string r = round == 1 ? "first death" : "second death (the respawned character is followed too)";
                    var ch = pc.GetPlayerCharacter();
                    if (!ch) { Check($"death ({r}): a character to kill", false); yield break; }
                    _holdRespawn = true;
                    ch.onPlayerCharacterKilled += onKilled;
                    ch.Kill(1f);   // the game's own death, its character removed 1 s later; nothing reads IsDead until it's gone
                    yield return WaitFor(() => !ch, 5f);
                    bool gone = !ch && !pc.GetPlayerCharacter();
                    int frames = 0, readTrue = 0; string other = "";
                    for (int f = 0; f < 20 && gone; f++)
                    {
                        var d = p1.IsDead;   // no character: only the toolkit's record answers, which a read can't set
                        frames++;
                        if (d == true) readTrue++; else if (other.Length < 40) other += (d?.ToString() ?? "null") + " ";
                        yield return null;
                    }
                    Check($"death ({r}): once the game has removed the dead character, IsDead reads true until the respawn",
                        gone && frames > 0 && readTrue == frames, $"character gone {gone}; {readTrue} of {frames} frames true; others: {other}");

                    _holdRespawn = false;
                    pc.ClientRequestRespawn();
                    yield return WaitFor(() => pc.GetPlayerCharacter(), 10f);
                    if (!pc.GetPlayerCharacter())
                    {
                        Info("death: no respawn after 10 s (a respawn picker?); asking for the first spawn point");
                        pc.ClientRequestRespawn(0);
                        yield return WaitFor(() => pc.GetPlayerCharacter(), 15f);
                    }
                    bool spawned = pc.GetPlayerCharacter();
                    bool recordAfter = RecordSaysDead(p1);   // before any read: only the spawn event can have cleared it
                    yield return Frames(5);
                    Check($"death ({r}): the game's spawn event clears the death, and IsDead is false after the respawn",
                        spawned && !recordAfter && p1.IsDead == false, $"character {spawned}, record still dead {recordAfter}, IsDead {p1.IsDead}");
                    yield return Frames(30);
                }
            }
            finally
            {
                _holdRespawn = false; hold.UnpatchSelf();
                pc.onPlayerSpawned -= onClient; pc.onServerPlayerSpawned -= onServer;
                Info($"death: this machine (the host) fired the death event {killed} times, onPlayerSpawned {clientSpawned}, onServerPlayerSpawned {serverSpawned}, for two deaths");
            }
        }

        // ModWorld.CanTravel / Travel, the refusals. A real trip shows the game's Yes/No and can load Space mid-run (and
        // needs a save with astronaut training), so that part is hands-on.
        private IEnumerator TravelChecks045()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("travel: a local player", false); yield break; }
            bool hasSpace = HarmonyLib.AccessTools.TypeByName("WobblySceneTransition") != null;
            Check("travel: on the island", ModWorld.Kind == WorldKind.Island, $"{ModWorld.Kind}");
            if (!hasSpace)
            {
                Check("travel: a game without Space (0.9.6.5): CanTravel false, Travel NotAvailable",
                    !ModWorld.CanTravel(p1, WorldKind.Space) && ModWorld.Travel(p1, WorldKind.Space) == ModTravelResult.NotAvailable);
                yield break;
            }
            Check("travel: from the island a trip goes to Space, none to the island or the arcade",
                ModWorld.CanTravel(p1, WorldKind.Space) && !ModWorld.CanTravel(p1, WorldKind.Island) && !ModWorld.CanTravel(p1, WorldKind.Arcade));
            Check("travel: Travel to the island from the island is NoRoute", ModWorld.Travel(p1, WorldKind.Island) == ModTravelResult.NoRoute);
            Check("travel: no player is NotLocal, and CanTravel is false", ModWorld.Travel(null, WorldKind.Space) == ModTravelResult.NotLocal && !ModWorld.CanTravel(null, WorldKind.Space));

            ModTravelResult off = ModTravelResult.Started; bool offCan = true, done = false;
            var t = new System.Threading.Thread(() => { off = ModWorld.Travel(p1, WorldKind.Space); offCan = ModWorld.CanTravel(p1, WorldKind.Space); done = true; });
            t.Start();
            yield return WaitFor(() => done, 3f);
            Check("travel: off the main thread, NotNow and CanTravel false", done && off == ModTravelResult.NotNow && !offCan, $"{off}, can {offCan}");

            // An open prompt (here a stand-in for another player's travel vote) isn't replaced: PromptOpen, and it's still open.
            {
                var canvas = ((PlayerController)p1.GameController).GetPlayerBasedUI().GetUIPromptCanvas();
                canvas.ShowPrompt("Toolkit self-test", "A prompt that's already open", new PromptButtonAction("OK", null));
                yield return Frames(3);
                var basic = canvas.GetComponentInChildren<UIPlayerBasedPromptBasicPrompt>(true);
                var r = ModWorld.Travel(p1, WorldKind.Space);
                bool stillOpen = basic && basic.IsShowing();
                canvas.HidePrompt();
                yield return Frames(3);
                Check("travel: with a prompt already open, PromptOpen, and that prompt stays", r == ModTravelResult.PromptOpen && stillOpen, $"{r}, still open {stillOpen}");
            }
            Check("travel: a ModTravelResult nobody set reads Failed, not Started", default(ModTravelResult) == ModTravelResult.Failed && default(ModSendResult) == ModSendResult.Failed);

            // Knocked out: refused before anything shows. The game ignores a knockout within 0.5 s of the last one (the reads
            // stage just did one), so Travel is only called once the knockout has taken: on a standing player it would open
            // the game's real Yes/No.
            var pc = (PlayerController)p1.GameController;
            var rc = pc.GetPlayerCharacter().GetRagdollController();
            for (int attempt = 0; attempt < 3 && p1.IsKnockedOut != true; attempt++)
            {
                yield return new WaitForSecondsRealtime(0.6f);
                rc.Knockout();
                yield return WaitFor(() => p1.IsKnockedOut == true, 1f);
            }
            if (p1.IsKnockedOut != true) Skip("travel: a knocked-out player gets NotNow", "world: the game didn't knock the player out");
            else
            {
                var ko = ModWorld.Travel(p1, WorldKind.Space);
                if (ko == ModTravelResult.Started || ko == ModTravelResult.RequirementsNotMet)
                    pc.GetPlayerBasedUI().GetUIPromptCanvas().HidePrompt();   // closed unanswered: nothing goes to the host
                Check("travel: a knocked-out player gets NotNow", ko == ModTravelResult.NotNow, $"{ko}");
            }
            rc.Wakeup(true);
            yield return WaitFor(() => p1.IsKnockedOut == false, 5f);
            Skip("travel: Travel(Space) shows the game's Yes/No (Started) or its training reason (RequirementsNotMet); Yes takes everyone to Space");
            yield return Frames(30);
        }

        // A game exception passed on by the toolkit's finalizers keeps its stack trace (PassOn). Without that, Harmony's rethrow
        // leaves only the patched method's DMD frame, and the game's shutdown NRE in WobblyTerrain.OnApplySettings showed up as
        // the toolkit's. A throwing handler on the game's own onApplySettings, subscribed last, then ApplyAllSettings: the
        // toolkit's ModGraphics finalizer is on that method.
        private IEnumerator TraceChecks045()
        {
            if (StGame.GamePass)
            {
                // BepInEx 6's detours catch every exception a patched method throws, so none reaches the game's caller (the
                // toolkit's PassOn logs and swallows there): nothing to keep a trace for.
                Skip("trace: a game exception passes the toolkit's finalizer with its trace", "Game Pass: exceptions never leave a patched method");
                yield break;
            }
            var sgm = SaveGameManager.Instance;
            if (sgm == null) { Check("trace: a SaveGameManager", false); yield break; }
            Info($"trace: the toolkit's ApplyAllSettings finalizer is {(ModGraphics.Available ? "on" : "off (nothing to pass on)")}");
            Action thrower = TraceCheckThrower;
            SaveGameManager.onApplySettings += thrower;
            Exception got = null;
            try { sgm.ApplyAllSettings(); }
            catch (Exception e) { got = e; }
            finally { SaveGameManager.onApplySettings -= thrower; }
            Check("trace: the game's exception still reaches the caller, same type", got is TraceCheckException, got?.GetType().Name ?? "nothing thrown");
            string st = got?.StackTrace ?? "", first = st.Split('\n').FirstOrDefault()?.Trim() ?? "";
            Check("trace: its stack trace starts where it was thrown", first.Contains(nameof(TraceCheckThrower)), first);
            string logged = got == null ? "" : StGame.ExceptionText(got);
            Check("trace: and Unity's log text has that frame", logged.Contains(nameof(TraceCheckThrower)), logged.Split('\n').Skip(1).FirstOrDefault()?.Trim());
            sgm.ApplyAllSettings();   // once more without the thrower, so every handler has run on the current settings
            yield return Frames(2);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void TraceCheckThrower() => throw new TraceCheckException();

        private sealed class TraceCheckException : Exception
        {
            public TraceCheckException() : base("the self-test's onApplySettings handler") { }
        }
    }
}
