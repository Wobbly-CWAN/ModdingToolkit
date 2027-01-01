// The joined PC in TwoPcTest's game mode run with an older toolkit (PeerMode = oldmode on the host): it watches, by
// reflection, what its own toolkit and Cheats Menu say while the host starts and ends a game mode, and types three lines.
// The host begins once it sees this player fly; noclip going off is how this PC knows that the mode began.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NetPartner
{
    public partial class NetPartnerPlugin
    {
        private ConfigEntry<bool> _gameMode;

        private void BindGameMode() =>
            _gameMode = Config.Bind("GameMode", "Enabled", false, "Client only: the game mode rows for a joined PC with an older toolkit and Cheats Menu.");

        private static object GmStatic(string type, string member)
        {
            var t = AccessTools.TypeByName(type);
            return AccessTools.Property(t, member).GetValue(null, null);
        }

        private static bool GmCheats() => (bool)GmStatic("ModdingToolkit.ModCheats", "On");

        private static object GmMe() => ((IEnumerable)GmStatic("ModdingToolkit.Net", "LocalPlayers")).Cast<object>().FirstOrDefault();

        private static bool GmInfinite()
        {
            var rule = Enum.Parse(AccessTools.TypeByName("CheatsMenu.Rule"), "InfiniteMoney");
            return (bool)AccessTools.Method(AccessTools.TypeByName("CheatsMenu.Rules"), "On").Invoke(null, new[] { rule });
        }

        private static bool GmNoclip()
        {
            var me = GmMe();
            return me != null && (bool)AccessTools.Method(AccessTools.TypeByName("CheatsMenu.SandboxState"), "ShownNoclip").Invoke(null, new[] { me });
        }

        private static bool Safe(Func<bool> f) { try { return f(); } catch { return false; } }

        private static string Utc() => DateTime.UtcNow.ToString("HHmmss.fff", CultureInfo.InvariantCulture);

        private static IEnumerator GmUntil(Func<bool> cond, float timeout)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!Safe(cond) && Time.realtimeSinceStartup - t0 < timeout) yield return null;
        }

        private IEnumerator GmType(string line, List<string> said)
        {
            try
            {
                var run = AccessTools.Method(AccessTools.TypeByName("ModdingToolkit.ModConsole"), "Execute");
                run.Invoke(null, new object[] { this, GmMe(), line, (Action<string, bool>)((text, error) => said.Add(text)) });
            }
            catch (Exception e) { said.Add("could not type it: " + e.Message); }
            yield return Wait(4f);
            Say($"gamemode: typed '{line}': {string.Join(" / ", said.ToArray())}");
        }

        private IEnumerator GameModeRun()
        {
            yield return GmUntil(() => GmCheats() && GmInfinite(), 600f);
            Check("game mode: cheats and infinite money are on before the mode", Safe(() => GmCheats() && GmInfinite()));
            yield return GmType("noclip", new List<string>());
            yield return GmUntil(GmNoclip, 10f);
            Check("game mode: noclip is on", Safe(GmNoclip));

            yield return GmUntil(() => !GmNoclip(), 300f);
            Check("game mode: noclip goes off (the mode began)", !Safe(GmNoclip), $"utc={Utc()}");
            float t0 = Time.realtimeSinceStartup;
            yield return Wait(1f);
            Check("game mode: 'cheats off' was lost, so cheats are still on 1 s later", Safe(GmCheats));
            yield return GmUntil(() => !GmCheats(), 11f);
            float after = Time.realtimeSinceStartup - t0;
            Check("game mode: cheats go off within 11 s, by the repeat", !Safe(GmCheats) && after <= 11.5f, $"{after:F1} s, utc={Utc()}");
            yield return GmUntil(() => !GmInfinite(), 5f);
            Check("game mode: infinite money is off", !Safe(GmInfinite));

            var money = new List<string>();
            yield return GmType("money +5", money);
            Check("game mode: money is refused", string.Join(" ", money.ToArray()).Contains("Cheats are off"), string.Join(" / ", money.ToArray()));
            var cheats = new List<string>();
            yield return GmType("cheats", cheats);
            Check("game mode: cheats says they are off", string.Join(" ", cheats.ToArray()).Contains("Cheats are off"), string.Join(" / ", cheats.ToArray()));

            yield return GmUntil(() => GmCheats() && GmInfinite(), 120f);
            Check("game mode: cheats and infinite money are back after the mode", Safe(() => GmCheats() && GmInfinite()), $"utc={Utc()}");
            Check("game mode: noclip stays off", !Safe(GmNoclip));

            yield return Wait(5f);
            Say("gamemode: leaving");
            try
            {
                WobblyNetworkManager.Instance.Disconnect();
                UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu);
            }
            catch (Exception e) { Say("gamemode: leaving failed: " + e.Message); }
            _menuAgain = false;
            yield return GmUntil(() => _menuAgain, 90f);
            Check("game mode: back on the main menu", _menuAgain);
        }
    }
}
