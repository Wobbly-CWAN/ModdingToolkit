// TwoPcTest's ModHud rows (0.9.0, Only = hud): the guest runs this toolkit. With Only = hud alone the host quits at the end,
// so no other case can follow. PeerMode = oldhud is the guest with a toolkit from before ModHud (tests/NetPartner).
using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;

#if !OLDCLIENT
namespace TwoPcTest
{
    public partial class TwoPc
    {
        private static string HudUp(string part)
        {
            var root = Me == null ? null : KitProbe.HudRoot(Me);
            if (!root || !root.activeSelf) return null;
            var t = root.transform.Find("Group/" + part);
            return t && t.gameObject.activeSelf ? t.GetComponent<TMP_Text>().text : null;
        }

        private static int HudSeconds(string clock)
        {
            if (clock == null) return -1;
            int total = 0;
            foreach (var part in clock.Replace(" left", "").Split(':')) total = total * 60 + int.Parse(part, CultureInfo.InvariantCulture);
            return total;
        }

        // The guest's clock against the host's own stopwatch: the answer travels in well under a second.
        private IEnumerator HudSameClock(string when, string text, Func<float> left)
        {
            var call = new StepCall { Arg = text, Timeout = 30f, Check = false };
            yield return Step("hud-read", call);
            float mine = left();
            var said = (call.Data ?? "").Split('|');
            int theirs = said.Length > 0 && int.TryParse(said[0], out int n) ? n : -1;
            Info($"hud: {when}: the guest says {theirs}, the host has {mine:F1}, utc={DateTime.UtcNow:HHmmss.fff}");
            Check($"hud: {when}: the guest shows the card with the clock within 1 s", call.Ok && theirs >= 0 && Mathf.Abs(theirs - mine) <= 1.2f,
                $"guest {call.Data}, host {mine:F1}, {call.Error ?? call.Detail}");
        }

        private IEnumerator HostHud()
        {
            if (!HasPartner) { Skip("hud: two PCs", "the client doesn't run this test"); yield break; }
            yield return WaitFor(() => ModHud.CanShow(Remote) == ModHudReach.Yes, 10f);
            Check("hud: CanShow says Yes for the guest's player", ModHud.CanShow(Remote) == ModHudReach.Yes, $"{ModHud.CanShow(Remote)}");

            float start = Time.realtimeSinceStartup;
            Func<float> left = () => 600f - (Time.realtimeSinceStartup - start);
            ModHudCard Card(string text) => new ModHudCard { Text = text, Details = "Lap 1 of 3", SecondsLeft = left() };
            var sent = ModHud.Show(this, Remote, Card("TPC race"));
            Check("hud: Show to the guest is queued", sent == ModSendResult.Queued, $"{sent}");
            yield return HudSameClock("the first card", "TPC race", left);
            yield return Wait(8f);   // past the first refresh
            yield return HudSameClock("after the refresh", "TPC race", left);

            // The guest leaves with that card up and comes back halfway. The card is shown once, as soon as it can be, while
            // the guest's PC is still loading.
            var o = new Outcome();
            var shown = new Outcome();
            float shownAt = 0f;
            IEnumerator Once()
            {
                yield return Until(() => ModHud.CanShow(Remote) == ModHudReach.Yes, 60f, shown);
                if (!shown.Ok) yield break;
                shownAt = Time.realtimeSinceStartup;
                var queued = ModHud.Show(this, Remote, Card("TPC back"));
                shown.Ok = queued == ModSendResult.Queued;
                shown.Detail = queued.ToString();
            }
            yield return ClientRejoin(o, 5f, null, Once);
            Check("hud: the guest leaves with a card up and joins again", o.Ok, $"{o.Seconds:F0} s {o.Detail}");
            if (!o.Ok) yield break;
            Check("hud: joining halfway, one Show while it loads is queued", shown.Ok, $"{shown.Detail}, CanShow {ModHud.CanShow(Remote)}");
            Info($"hud: the guest's self-test said hello {Time.realtimeSinceStartup - shownAt:F0} s after that Show (loading, then 5 s settling)");
            yield return HudSameClock("joined halfway, shown once", "TPC back", left);

            // A world trip clears it on both sides.
            var trip = new Outcome();
            yield return TravelAll(WorldKind.Space, trip);
            if (!trip.Ok) Skip("hud: a world trip", "the trip didn't work: " + trip.Detail);
            else
            {
                yield return Step("hud-none");
                ModHud.Show(this, Remote, Card("TPC space"));
                yield return HudSameClock("in the other world", "TPC space", left);
                var back = new Outcome();
                yield return TravelAll(WorldKind.Island, back);
                Check("hud: back on the island", back.Ok, back.Detail ?? "");
                yield return Step("hud-none");
                ModHud.Show(this, Remote, Card("TPC island"));
                yield return HudSameClock("back again", "TPC island", left);
            }

            // A guest that doesn't answer for 12 s. A card has to change for the host to notice.
            yield return Step("hud-deaf", "12");
            float deaf = Time.realtimeSinceStartup;
            ModHud.Show(this, Remote, Card("TPC deaf"));
            var no = new Outcome();
            yield return Until(() => ModHud.CanShow(Remote) == ModHudReach.No, 12f, no);
            Check("hud: CanShow turns to No after 10 s without an answer", no.Ok && Time.realtimeSinceStartup - deaf >= 9f, $"{Time.realtimeSinceStartup - deaf:F1} s");
            var yes = new Outcome();
            yield return Until(() => ModHud.CanShow(Remote) == ModHudReach.Yes, 15f, yes);
            Check("hud: and back to Yes when it answers again", yes.Ok, $"{Time.realtimeSinceStartup - deaf:F1} s after it went deaf");
            yield return HudSameClock("after the silence the same card is back by itself", "TPC deaf", left);

            var cleared = ModHud.Clear(this, Remote);
            Check("hud: Clear to the guest is queued", cleared == ModSendResult.Queued, $"{cleared}");
            yield return Step("hud-none");

            if (_only.Value.Trim() != "hud") yield break;
            // The host leaves with a card up.
            ModHud.Show(this, Remote, Card("TPC bye"));
            yield return HudSameClock("before the host leaves", "TPC bye", left);
            var c = new StepCall { Arg = "hud-quit", Timeout = 20f };
            yield return Step(LeaveStep, c);   // the guest now waits for the host to go (ClientHudQuit)
            if (!c.Ok) yield break;
            _kicked = true;   // no leave case after this one
            yield return Wait(2f);
            WobblyNetworkManager.Instance?.Disconnect();
            UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu);
            var gone = new Outcome();
            yield return Until(() => OnMainMenu, 120f, gone);
            Check("hud: the host is on the main menu", gone.Ok, $"{gone.Seconds:F0} s");
        }

        /// <summary>PeerMode = oldhud: the guest has a toolkit without ModHud.</summary>
        private IEnumerator HostOldHud()
        {
            yield return WaitFor(() => Remote?.Position.HasValue == true, 60f);
            yield return Wait(5f);
            var client = Remote;
            if (client == null) { Check("old hud: the guest is in", false); yield break; }
            Check("old hud: CanShow says No", ModHud.CanShow(client) == ModHudReach.No, $"{ModHud.CanShow(client)}, {client.Peer}");
            var sent = ModHud.Show(this, client, new ModHudCard { Text = "TPC old", SecondsLeft = 60f });
            var cleared = ModHud.Clear(this, client);
            Check("old hud: Show and Clear answer NoChannel", sent == ModSendResult.NoChannel && cleared == ModSendResult.NoChannel, $"{sent}, {cleared}");
            yield return Wait(12f);
            Check("old hud: still No later, and the guest is still there", ModHud.CanShow(Remote) == ModHudReach.No && Net.HasGuests);
            yield return HostOldMarkers();
        }

        // ================================================================== guest

        private IEnumerator ClientHud(string name, string arg)
        {
            switch (name)
            {
                case "hud-read":
                    yield return WaitFor(() => HudUp("Text") == arg, 10f);
                    Check($"client hud: '{arg}' is up", HudUp("Text") == arg, HudUp("Text") ?? "nothing");
                    StepData($"{HudSeconds(HudUp("Clock"))}|{DateTime.UtcNow:HHmmss.fff}");
                    break;
                case "hud-none":
                    yield return WaitFor(() => HudUp("Text") == null, 10f);
                    Check("client hud: nothing is up", HudUp("Text") == null, HudUp("Text") ?? "");
                    break;
                case "hud-deaf":
                    StartCoroutine(HudDeafFor(float.Parse(arg, CultureInfo.InvariantCulture)));
                    break;
                default:
                    Check($"client: knows the case '{name}'", false);
                    break;
            }
        }

        private static IEnumerator HudDeafFor(float seconds)
        {
            KitProbe.HudDeaf = true;
            yield return new WaitForSecondsRealtime(seconds);
            KitProbe.HudDeaf = false;
        }

        private bool _expectHudQuit;

        /// <summary>The guest's LeaveStep when the host quits with a card up.</summary>
        private IEnumerator ClientHudQuit()
        {
            var o = new Outcome();
            yield return Until(() => !Net.IsOnlineClient, 90f, o);
            Check("client hud quit: the session ends", o.Ok);
            Check("client hud quit: nothing of the host's is left", HudUp("Text") == null, HudUp("Text") ?? "");
            yield return Until(() => OnMainMenu, 120f, o);
            var own = new Outcome();
            yield return EnterWorld(SaveSlot.Value, own);
            yield return Wait(2f);
            Check("client hud quit: and none in the own world", own.Ok && HudUp("Text") == null, HudUp("Text") ?? "");
        }
    }
}
#endif
