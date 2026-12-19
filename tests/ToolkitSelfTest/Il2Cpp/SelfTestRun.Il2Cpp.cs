// Game Pass build of the run. Its differences from Steam's are about the Xbox sign-in, which the game asks for at the title
// screen ("Press any key to continue"; GDK saves load only for a signed-in user):
// - [SelfTest] BlockSignIn (on by default) keeps the game from opening the Xbox sign-in (GameCoreUserManager.AddUser): a key
//   press at the title would. The runner's --keys refuses to post until the log says "sign-in guard on". The run then makes
//   the main-menu checks under the sign-in prompt, skips the world and ends with its RESULT line.
// - BlockSignIn = false is for a run on the owner's signed-in account (D93; tools/selftest/run --gp-signin, plus
//   --cfg 'BlockSignIn = false'). The run waits up to NetSignInSeconds for the sign-in and the save list, logging the kit's
//   "sign-in: waiting at the title screen" and "sign-in: done" lines, which the runner's sign-in watcher reads. Then it runs
//   as on Steam.
// A network run (NetRole) never gets the guard: the kit's EOS run waits for the sign-in itself.
using System;
using System.Collections;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private ConfigEntry<bool> _blockSignIn;

        private void AwakeEdition()
        {
            _blockSignIn = BindConfig("SelfTest", "BlockSignIn", true,
                "Game Pass: keep the game from opening the Xbox sign-in (GameCoreUserManager.AddUser), and skip the world. Turn it off for a run on a signed-in account. Network runs ignore it.");
            if (NetMode) return;
            if (!_blockSignIn.Value) { Info("sign-in guard off (BlockSignIn = false)"); return; }
            try
            {
                var target = AccessTools.Method(typeof(GameCoreUserManager), nameof(GameCoreUserManager.AddUser));
                new Harmony(Guid + ".signin").Patch(target, prefix: new HarmonyMethod(AccessTools.Method(typeof(SelfTest), nameof(BlockAddUser))));
                Info("sign-in guard on: GameCoreUserManager.AddUser blocked");
            }
            catch (Exception e) { Check("the sign-in guard (GameCoreUserManager.AddUser blocked)", false, e.Message); }
        }

        private static bool BlockAddUser(bool systemUser)
        {
            Info($"sign-in guard: blocked GameCoreUserManager.AddUser(systemUser {systemUser})");
            return false;
        }

        private static bool SignInPromptUp()
        {
            var c = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
            return c && c.IsShowingSignInPrompt();
        }

        private static bool SaveListKnown() => SaveGameManager.Instance != null && SaveGameManager.Instance.GetSaveInfoData() != null;

        private static bool SignedIn() => GameCoreUserManager.SystemUser != null;

        protected override IEnumerator Run() => NetMode ? base.Run() : GamePassRun();

        private IEnumerator GamePassRun()
        {
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            bool blocked = _blockSignIn.Value;
            if (!blocked)
            {
                // The same lines as the kit's EOS run, for the runner's sign-in watcher.
                int limit = NetSignInSeconds.Value;
                float t0 = Time.realtimeSinceStartup, lastNote = -100f;
                string state = null;
                while (Time.realtimeSinceStartup - t0 < limit)
                {
                    string now = SignInPromptUp() ? "waiting at the title screen (Game Pass: press a key, then the Xbox window's Let's go)"
                        : !SignedIn() ? "waiting for the Xbox user"
                        : !SaveListKnown() ? "waiting for the save list"
                        : null;
                    if (now == null) break;
                    if (now != state || Time.realtimeSinceStartup - lastNote > 30f)
                    {
                        Info($"sign-in: {now} ({Time.realtimeSinceStartup - t0:F0} s)");
                        state = now; lastNote = Time.realtimeSinceStartup;
                    }
                    yield return Wait(0.5f);
                }
                bool ok = SignedIn() && SaveListKnown() && !SignInPromptUp();
                Check("Game Pass: signed in to Xbox and the save list loaded", ok, ok ? "" : $"not in {limit} s; last state: {state}");
                if (!ok) { Finish(); yield break; }
                Info("sign-in: done");
            }
            Info($"Game Pass: Xbox user signed in {SignedIn()}, sign-in prompt up {SignInPromptUp()}");
            yield return MenuChecks();   // each of its sections is guarded
            if (!SignedIn() || !SaveListKnown())
            {
                Skip("the world sections (every check after the main menu)", "Game Pass: no Xbox user is signed in, so the game can't load a save");
                Finish();
                yield break;
            }
            var world = new Outcome();
            yield return EnterWorld(SaveSlot.Value, world, BeforeWorld);
            if (!world.Ok) { Finish(); yield break; }
            yield return WorldChecks();
            Finish();
        }
    }
}
