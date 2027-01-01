// TwoPcTest's game mode rows (0.9.0, Only = gamemode): the guest runs this toolkit. Both PCs have Cheats Menu for the
// infinite money and noclip rows (skipped without it). The trip to Space needs a game that has it. With Only = gamemode
// alone, the host also quits during a mode at the end, so no other case can follow.
using System;
using System.Collections;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

#if !OLDCLIENT
namespace TwoPcTest
{
    public partial class TwoPc
    {
        private const string CheatsMenuGuid = "cwan.cheatsmenu";
        private const string GmRefused = "Cheats are off while Race is running.";
        private const string GmGiftDetail = "a game mode started before she answered";

        private static bool CmLoaded => Chainloader.PluginInfos.ContainsKey(CheatsMenuGuid);

        private static object CmRule(string name) => Enum.Parse(AccessTools.TypeByName("CheatsMenu.Rule"), name);

        private static bool CmOn(string rule) =>
            (bool)AccessTools.Method(AccessTools.TypeByName("CheatsMenu.Rules"), "On").Invoke(null, new[] { CmRule(rule) });

        private static WorldSetting<bool> CmSetting(string rule) =>
            (WorldSetting<bool>)AccessTools.Method(AccessTools.TypeByName("CheatsMenu.Rules"), "Setting").Invoke(null, new[] { CmRule(rule) });

        private static bool CmNoclip(ModPlayer p) =>
            (bool)AccessTools.Method(AccessTools.TypeByName("CheatsMenu.SandboxState"), "ShownNoclip").Invoke(null, new object[] { p });

        private static ModGameModeOptions Race => new ModGameModeOptions { Pack = "tpc", Mode = "race", Name = "Race" };

        private ModGameModeHold _gm;

        private ModGameModeHold GmBegin()
        {
            _gm = ModGameMode.Begin(this, Race, out var why);
            Check("gamemode: the host takes control", _gm != null, why ?? "");
            return _gm;
        }

        // ================================================================== host

        private IEnumerator HostGameMode()
        {
            var client = Remote;
            if (!ModCheats.On)
            {
                var on = new Said();
                yield return TypeAndWait("cheats on", 8f, on);
                if (on.Text.Contains("cheats confirm")) yield return TypeAndWait("cheats confirm", 8f, on);
            }
            Check("gamemode: cheats are on before the mode", ModCheats.On);
            if (!ModCheats.On) yield break;
            bool cm = CmLoaded;
            WorldSetting<bool> infinite = cm ? CmSetting("InfiniteMoney") : null;
            bool infiniteWas = infinite != null && infinite.Value;
            if (cm) infinite.Value = true;
            else Skip("gamemode: infinite money and noclip", "Cheats Menu isn't installed");
            try
            {
                yield return Wait(2f);
                yield return Step("gm-free", cm ? "cm" : "");
                if (cm)
                {
                    yield return WaitFor(() => CmNoclip(client), 10f);
                    Check("gamemode: the guest flies before the mode", CmNoclip(client));
                }

                // The mode starts and ends with the guest in.
                if (GmBegin() == null) yield break;
                yield return Step("gm-mode", cm ? "cm" : "");
                if (cm) Check("gamemode: the guest's noclip is off on the host", !CmNoclip(client));
                _gm.Dispose();
                Check("gamemode: free roam on the host", !ModGameMode.Running && ModCheats.On);
                yield return Step("gm-back", cm ? "cm" : "");

                // A lost "off" and a lost "on again": the repeats repair both.
                KitProbe.GameModeSkipCheats(1);
                if (GmBegin() == null) yield break;
                yield return Step("gm-drop-off", "", 60f);
                KitProbe.GameModeSkipCheats(1);
                _gm.Dispose();
                yield return Step("gm-drop-on", "", 60f);
                yield return Wait(22f);   // the later sends of the end are through

                yield return HostGameModeGifts(client);

                // The guest leaves during a mode and joins in the middle of it.
                if (GmBegin() == null) yield break;
                yield return Wait(3f);
                var o = new Outcome();
                yield return ClientRejoin(o, 5f);
                Check("gamemode: the guest leaves during the mode and joins again", o.Ok, $"{o.Seconds:F0} s");
                client = Remote;
                yield return Step("gm-joined", cm ? "cm" : "", 90f);

                // A trip ends the mode. Cheats are on again at the other end.
                var trip = new Outcome();
                yield return TravelAll(WorldKind.Space, trip);
                if (!trip.Ok) Skip("gamemode: a trip to Space ends the mode", "the trip didn't work: " + trip.Detail);
                else
                {
                    Check("gamemode: the trip ends the mode on the host", !ModGameMode.Running && _gm != null && !_gm.Active && ModCheats.On, $"running {ModGameMode.Running}, cheats {ModCheats.On}");
                    yield return Step("gm-free-again", "Space", 60f);
                    var back = new Outcome();
                    yield return TravelAll(WorldKind.Island, back);
                    Check("gamemode: back on the island", back.Ok, back.Detail ?? "");
                }
                _gm?.Dispose();

                // Put back while this world is still loaded.
                if (cm) infinite.Value = infiniteWas;
                if (_only.Value.Trim() == "gamemode") yield return HostGameModeQuit();
            }
            finally
            {
                _gm?.Dispose();
                if (cm && ModWorld.Kind == WorldKind.Island) infinite.Value = infiniteWas;
            }
        }

        private IEnumerator HostGameModeGifts(ModPlayer client)
        {
            KitProbe.MoneyPromptSeconds(60f);   // the command cases leave it at 5 s
            var toolkit = Chainloader.PluginInfos[ToolkitGuid].Instance;
            yield return Step("gm-gift-arm");
            // Another mod's gift closes when a mode starts.
            ModMoneyResult result = null;
            client.ExchangeMoney(toolkit, false, 5, r => result = r);
            yield return Step("gm-gift-open");
            Check("gamemode: the gift waits for an answer", result == null, $"{result}; {result?.Reason}");
            if (GmBegin() == null) yield break;
            yield return WaitFor(() => result != null, 15f);
            Check("gamemode: an open gift ends Failed when a mode starts", result != null && result.Status == ModMoneyStatus.Failed && (result.Reason ?? "").Contains(GmGiftDetail), $"{result}; {result?.Reason}");
            yield return Step("gm-gift-closed", "5");
            _gm.Dispose();
            yield return Wait(2f);
            // The gift of the mod in control stays.
            result = null;
            client.ExchangeMoney(this, false, 5, r => result = r);
            yield return Step("gm-gift-open");
            Check("gamemode: the gift waits for an answer", result == null, $"{result}; {result?.Reason}");
            if (GmBegin() == null) yield break;
            yield return Wait(3f);
            Check("gamemode: the gift of the mod in control stays", result == null, $"{result}");
            yield return Step("gm-gift-refuse");
            yield return WaitFor(() => result != null, 15f);
            Check("gamemode: and is answered as usual", result != null && result.Outcome == ModMoneyOutcome.Refused, $"{result}; {result?.Reason}");
            _gm.Dispose();
            yield return Step("gm-gift-disarm");
        }

        private IEnumerator HostGameModeQuit()
        {
            if (GmBegin() == null) yield break;
            yield return Wait(3f);
            var c = new StepCall { Arg = "gm-quit", Timeout = 20f };
            yield return Step(LeaveStep, c);   // the guest now waits for the host to go (ClientHostQuit)
            if (!c.Ok) yield break;
            _kicked = true;   // no leave case after this one
            yield return Wait(2f);
            WobblyNetworkManager.Instance?.Disconnect();
            UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu);
            var o = new Outcome();
            yield return Until(() => OnMainMenu, 120f, o);
            Check("gamemode quit: the host is on the main menu, in free roam", o.Ok && !ModGameMode.Running && !_gm.Active, $"{o.Seconds:F0} s, running {ModGameMode.Running}");
        }

        // ================================================================== host, a guest with an older toolkit

        /// <summary>PeerMode = oldmode: the guest is tests/NetPartner ([GameMode] Enabled = true) with toolkit 0.7.2 and Cheats
        /// Menu. It checks its own side; here the host starts and ends the mode, with one lost send each.</summary>
        private IEnumerator HostGameModeOld()
        {
            var client = Remote;
            if (!ModCheats.On)
            {
                var on = new Said();
                yield return TypeAndWait("cheats on", 8f, on);
                if (on.Text.Contains("cheats confirm")) yield return TypeAndWait("cheats confirm", 8f, on);
            }
            Check("old gamemode: cheats are on before the mode", ModCheats.On);
            if (!CmLoaded) { Check("old gamemode: Cheats Menu is installed on the host", false); yield break; }
            var infinite = CmSetting("InfiniteMoney");
            bool infiniteWas = infinite.Value;
            infinite.Value = true;
            try
            {
                yield return WaitFor(() => CmNoclip(client), 300f);
                Check("old gamemode: the guest flies before the mode", CmNoclip(client));
                yield return Wait(3f);
                KitProbe.GameModeSkipCheats(1);
                Info($"old gamemode: the mode begins, utc={DateTime.UtcNow:HHmmss.fff}");
                if (GmBegin() == null) yield break;
                yield return WaitFor(() => !CmNoclip(client), 5f);
                Check("old gamemode: the guest's noclip is off on the host", !CmNoclip(client));
                yield return Wait(30f);
                KitProbe.GameModeSkipCheats(1);
                Info($"old gamemode: the mode ends, utc={DateTime.UtcNow:HHmmss.fff}");
                _gm.Dispose();
                var gone = new Outcome();
                yield return Until(() => !Net.HasGuests, 120f, gone);
                Check("old gamemode: the guest leaves after its checks", gone.Ok, $"{gone.Seconds:F0} s");
            }
            finally
            {
                _gm?.Dispose();
                infinite.Value = infiniteWas;
            }
        }

        // ================================================================== guest

        private int _gmMoney;
        private bool _gmGiftWasOpen;

        private IEnumerator ClientGameMode(string name, string arg)
        {
            var me = Me;
            bool cm = arg == "cm";
            switch (name)
            {
                case "gm-free":
                    yield return WaitFor(() => ModCheats.On && (!cm || CmOn("InfiniteMoney")), 15f);
                    Check("client gamemode: free roam with cheats on", !ModGameMode.Running && ModCheats.On && (!cm || CmOn("InfiniteMoney")), $"cheats {ModCheats.On}");
                    if (!cm) break;
                    yield return TypeAndWait("noclip", 8f, new Said());
                    yield return WaitFor(() => CmNoclip(me), 10f);
                    Check("client gamemode: noclip is on", CmNoclip(me));
                    break;
                case "gm-mode":
                case "gm-joined":
                {
                    yield return WaitFor(() => ModGameMode.Running && !ModCheats.On, 15f);
                    if (name == "gm-joined")
                        Check("client gm-joined: the host's settings are here", WorldConfig.For(Chainloader.PluginInfos[ToolkitGuid].Instance).IsLoaded);
                    var mode = ModGameMode.Current;
                    Check($"client {name}: the guest has the host's mode", mode != null && mode.Name == "Race" && mode.Pack == "tpc" && mode.Mode == "race" && mode.Owner == Guid && mode.OwnerName.Length > 0, $"{mode?.Name}, {mode?.Owner}, {mode?.OwnerName}");
                    Check($"client {name}: cheats are off", !ModCheats.On && !ModGameMode.Allows("cheats"), $"{ModCheats.On}");
                    if (cm)
                    {
                        yield return WaitFor(() => !CmOn("InfiniteMoney") && !CmNoclip(Me), 10f);
                        Check($"client {name}: infinite money and noclip are off", !CmOn("InfiniteMoney") && !CmNoclip(Me));
                    }
                    int m0 = Me.Money.GetValueOrDefault();
                    var money = new Said();
                    yield return TypeAndWait("money +5", 8f, money);
                    Check($"client {name}: money is refused and names the mode", money.Text.Contains(GmRefused) && Me.Money == m0, $"{m0} -> {Me.Money}; {money.Text}");
                    var cheats = new Said();
                    yield return TypeAndWait("cheats", 8f, cheats);
                    Check($"client {name}: cheats names the mode", cheats.Text.Contains(GmRefused), cheats.Text);
                    break;
                }
                case "gm-back":
                    yield return WaitFor(() => !ModGameMode.Running && ModCheats.On && (!cm || CmOn("InfiniteMoney")), 15f);
                    Check("client gm-back: free roam, cheats on again", !ModGameMode.Running && ModCheats.On, $"running {ModGameMode.Running}, cheats {ModCheats.On}");
                    if (cm) Check("client gm-back: infinite money is back, noclip stays off", CmOn("InfiniteMoney") && !CmNoclip(Me));
                    break;
                case "gm-drop-off":
                {
                    yield return WaitFor(() => ModGameMode.Running, 5f);
                    Check("client gm-drop-off: the mode arrives while its 'cheats off' was lost", ModGameMode.Running && ModCheats.On, $"running {ModGameMode.Running}, cheats {ModCheats.On}");
                    float t0 = Time.realtimeSinceStartup;
                    yield return WaitFor(() => !ModCheats.On, 12f);
                    Check("client gm-drop-off: cheats go off by the repeat", !ModCheats.On, $"{Time.realtimeSinceStartup - t0:F1} s");
                    break;
                }
                case "gm-drop-on":
                {
                    yield return WaitFor(() => !ModGameMode.Running, 5f);
                    Check("client gm-drop-on: 'over' arrives while its 'cheats on' was lost", !ModGameMode.Running && !ModCheats.On, $"running {ModGameMode.Running}, cheats {ModCheats.On}");
                    float t0 = Time.realtimeSinceStartup;
                    yield return WaitFor(() => ModCheats.On, 12f);
                    Check("client gm-drop-on: cheats come back by the repeat", ModCheats.On, $"{Time.realtimeSinceStartup - t0:F1} s");
                    break;
                }
                case "gm-gift-arm":
                    KitProbe.MoneyForceUnmarked(true);
                    KitProbe.MoneyQuietSeconds(0f);
                    _gmGiftWasOpen = false;
                    break;
                case "gm-gift-open":
                    yield return WaitFor(() => KitProbe.GiftPromptOpen(Me, out _, out _), 15f);
                    _gmGiftWasOpen = KitProbe.GiftPromptOpen(Me, out _, out _);
                    Check("client gm-gift-open: the gift prompt shows", _gmGiftWasOpen);
                    _gmMoney = Me.Money.GetValueOrDefault();
                    break;
                case "gm-gift-closed":
                    yield return WaitFor(() => !KitProbe.GiftPromptOpen(Me, out _, out _), 10f);
                    // No prompt at all looks the same as a closed one: it has to have been open.
                    Check("client gm-gift-closed: the prompt is gone and nothing was paid", _gmGiftWasOpen && !KitProbe.GiftPromptOpen(Me, out _, out _) && Me.Money == _gmMoney, $"was open {_gmGiftWasOpen}, {_gmMoney} -> {Me.Money}");
                    _gmGiftWasOpen = false;
                    break;
                case "gm-gift-refuse":
                {
                    Check("client gm-gift-refuse: the prompt is still there in the mode", ModGameMode.Running && KitProbe.GiftPromptOpen(Me, out _, out _));
                    var o = new Outcome();
                    yield return Until(() => KitProbe.AnswerGiftPrompt(Me, 1), 10f, o);
                    Check("client gm-gift-refuse: answered No", o.Ok);
                    break;
                }
                case "gm-gift-disarm":
                    KitProbe.MoneyForceUnmarked(false);
                    KitProbe.MoneyQuietSeconds(30f);
                    break;
                case "gm-free-again":
                    yield return WaitFor(() => !ModGameMode.Running && ModCheats.On, 20f);
                    Check($"client gm-free-again: free roam and cheats on in {arg}", !ModGameMode.Running && ModCheats.On && ModWorld.Kind.ToString() == arg, $"{ModWorld.Kind}, running {ModGameMode.Running}, cheats {ModCheats.On}");
                    break;
                default:
                    Check($"client: knows the case '{name}'", false);
                    break;
            }
        }

        private bool _expectHostQuit;

        /// <summary>The guest's LeaveStep when the host quits during a mode: wait for it to go, then load the own world.</summary>
        private IEnumerator ClientHostQuit()
        {
            Check("client gamemode quit: a mode is running", ModGameMode.Running);
            var o = new Outcome();
            yield return Until(() => !Net.IsOnlineClient, 90f, o);
            Check("client gamemode quit: the session ends", o.Ok);
            yield return Until(() => OnMainMenu, 120f, o);
            Check("client gamemode quit: on the main menu, free roam", o.Ok && !ModGameMode.Running, $"{o.Seconds:F0} s, running {ModGameMode.Running}");
            var own = new Outcome();
            yield return EnterWorld(SaveSlot.Value, own);
            Check("client gamemode quit: the own world loads in free roam", own.Ok && !ModGameMode.Running && ModGameMode.Allows("cheats") && !Net.IsOnlineClient, $"running {ModGameMode.Running}");
        }
    }
}
#endif
