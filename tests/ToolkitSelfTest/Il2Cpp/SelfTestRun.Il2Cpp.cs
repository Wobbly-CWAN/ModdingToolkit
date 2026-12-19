// Game Pass build of the run. Two differences from Steam's, both about the Xbox sign-in:
// - [SelfTest] BlockSignIn (on by default) keeps the game from opening the Xbox sign-in: a key press at the title screen
//   would (GameCoreUserManager.AddUser). The runner's --keys refuses to post until the log says "sign-in guard on". Turn it
//   off for a run on a signed-in account (D93).
// - GDK saves load only for a signed-in user, so with nobody signed in the run makes the main-menu checks, skips the world
//   and ends with its RESULT line instead of failing on a save list that never comes.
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
                "Game Pass: keep the game from opening the Xbox sign-in (GameCoreUserManager.AddUser). Turn it off for a run on a signed-in account.");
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

        private static bool SignedIn() => GameCoreUserManager.SystemUser != null;

        protected override IEnumerator Run() => NetMode ? base.Run() : GamePassRun();

        private IEnumerator GamePassRun()
        {
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            Info($"Game Pass: Xbox user signed in {SignedIn()}");
            yield return MenuChecks();   // each of its sections is guarded
            float t0 = Time.realtimeSinceStartup;
            while (!SignedIn() && Time.realtimeSinceStartup - t0 < 20f) yield return null;
            if (!SignedIn())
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
