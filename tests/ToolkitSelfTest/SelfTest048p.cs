// ToolkitSelfTest: the plugin base, the build flavour and the Guid conversions (the Game Pass port's new public members). One
// source for both editions: on Steam the plugin is BepInEx 5's BaseUnityPlugin (a MonoBehaviour), on Game Pass the toolkit's
// UnityPlugin, which forwards the same Unity messages from one shared host component. The checks hold on both, so a mod that
// relies on them behaves the same. Runs on the main menu, so a Game Pass run that can't enter a world still makes them.
using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        // ---- the Unity messages, counted from the plugin's load ----
        private bool _pbAwake, _pbAwakeEnabled, _pbStartBeforeUpdate, _pbStartResumed;
        private int _pbStart, _pbUpdate, _pbLate, _pbFixed, _pbEnable, _pbDisable, _pbEnableAtAwake;

        private void Awake048p()
        {
            _pbAwake = true;
            _pbAwakeEnabled = enabled;
            _pbEnableAtAwake = _pbEnable;
        }

        private IEnumerator Start()
        {
            _pbStart++;
            _pbStartBeforeUpdate = _pbUpdate == 0;
            yield return null;
            _pbStartResumed = true;
        }

        private void Update() => _pbUpdate++;
        private void LateUpdate() => _pbLate++;
        private void FixedUpdate() { _pbFixed++; _p5Fixed?.Invoke(); _nanFixed?.Invoke(); }
        private void OnEnable() => _pbEnable++;
        private void OnDisable() => _pbDisable++;

        private IEnumerator PluginBaseChecks048()
        {
            // ---- identity ----
            var info = ((BaseUnityPlugin)this).Info;   // the kit's Info(string) logs a line
            Check("plugin base: Info is this plugin's entry", info != null && info.Metadata.GUID == Guid && ReferenceEquals(info.Instance, this),
                info == null ? "no Info" : $"{info.Metadata.GUID}, instance is this {ReferenceEquals(info.Instance, this)}");
            Check("plugin base: gameObject and transform are there and belong together",
                gameObject != null && transform != null && transform == gameObject.transform && GetComponent<Transform>() == transform,
                $"gameObject {(gameObject != null)}, transform {(transform != null)}");
            Check("plugin base: the plugin is enabled", enabled);

            // ---- the messages ----
            Check("plugin base: Awake ran, with the plugin enabled", _pbAwake && _pbAwakeEnabled);
            Check("plugin base: OnEnable ran once after Awake", _pbEnable == 1 && _pbEnableAtAwake == 0 && _pbDisable == 0, $"enable {_pbEnable} (by Awake {_pbEnableAtAwake}), disable {_pbDisable}");
            Check("plugin base: Start ran once, before the first Update, and its coroutine resumed", _pbStart == 1 && _pbStartBeforeUpdate && _pbStartResumed,
                $"start {_pbStart}, before update {_pbStartBeforeUpdate}, resumed {_pbStartResumed}");
            int u0 = _pbUpdate, l0 = _pbLate, f0 = _pbFixed;
            yield return Frames(5);
            yield return new WaitForSecondsRealtime(0.2f);
            Check("plugin base: Update, LateUpdate and FixedUpdate keep running", _pbUpdate > u0 + 4 && _pbLate > l0 + 4 && _pbFixed > f0,
                $"update +{_pbUpdate - u0}, late +{_pbLate - l0}, fixed +{_pbFixed - f0}");

            // ---- enabled ----
            int e0 = _pbEnable, d0 = _pbDisable;
            int stoppedUpdates = -1, resumedUpdates = -1;
            enabled = false;
            try
            {
                int u1 = _pbUpdate;
                yield return Frames(5);
                stoppedUpdates = _pbUpdate - u1;
            }
            finally { enabled = true; }
            int u2 = _pbUpdate;
            yield return Frames(5);
            resumedUpdates = _pbUpdate - u2;
            Check("plugin base: enabled = false stops Update and calls OnDisable once", stoppedUpdates == 0 && _pbDisable == d0 + 1,
                $"updates while off {stoppedUpdates}, OnDisable +{_pbDisable - d0}");
            Check("plugin base: enabled = true calls OnEnable once and Update runs again", _pbEnable == e0 + 1 && resumedUpdates >= 4,
                $"OnEnable +{_pbEnable - e0}, updates after {resumedUpdates}");

            // ---- coroutines ----
            bool done = false; int ticks = 0;
            var c1 = StartCoroutine(Waits(() => done = true));
            var c2 = StartCoroutine(Ticks(() => ticks++));
            Check("plugin base: StartCoroutine returns a handle", c1 != null && c2 != null);
            yield return Frames(3);
            StopCoroutine(c2);
            int stoppedAt = ticks;
            yield return new WaitForSecondsRealtime(0.4f);
            yield return Frames(3);
            Check("plugin base: a coroutine runs through WaitForSeconds to its end", done);
            Check("plugin base: StopCoroutine stops a running coroutine", stoppedAt >= 2 && ticks == stoppedAt, $"ticks {stoppedAt} when stopped, {ticks} after");
            Skip("plugin base: StopAllCoroutines", "it would also stop this run, which is one of the plugin's coroutines");

            // ---- the build flavour ----
            var f = GameInfo.Flavour;
            Check("flavour: GamePass on the Game Pass build, Steam or Eos on Steam's",
                StGame.GamePass ? f == BuildFlavour.GamePass : (f == BuildFlavour.Steam || f == BuildFlavour.Eos), f.ToString());
            Check("flavour: UsesEosTransport on the EOS exe and Game Pass, IsEos on the EOS exe only",
                GameInfo.UsesEosTransport == (f == BuildFlavour.Eos || f == BuildFlavour.GamePass) && GameInfo.IsEos == (f == BuildFlavour.Eos),
                $"{f}: transport {GameInfo.UsesEosTransport}, IsEos {GameInfo.IsEos}");

            // ---- Guid conversions ----
            const string text = "0f8fad5b-d9cb-469f-a165-70867728950e";
            var g = System.Guid.Parse(text);
            Check("guid: ToGame then ToGuid gives the same Guid", g.ToGame().ToGuid() == g);
            Check("guid: the game's own parse, ToGuid, is that Guid", GameGuid.Parse(text).ToGuid() == g, GameGuid.Parse(text).ToGuid().ToString());
            Check("guid: ToGame's value prints the same in the game's format", g.ToGame().ToString() == text, g.ToGame().ToString());
            var n = System.Guid.NewGuid();
            Check("guid: a new Guid keeps its bytes through ToGame", n.ToGame().ToString() == n.ToString() && n.ToGame().ToGuid() == n, $"{n} -> {n.ToGame()}");
            Check("guid: the empty Guid maps to the game's empty one", GameGuid.Empty.ToGuid() == System.Guid.Empty && System.Guid.Empty.ToGame().ToGuid() == System.Guid.Empty);

            // The toolkit's per-player last active controller (hints, glyphs, pad-only keys). On Game Pass Rewired's own
            // Player.controllers.GetLastActiveController() has no code, so the toolkit works it out from the typed overload. A
            // player's value stays none until that player's controllers give input (on Steam too), so this checks that every
            // player reads, that what it names is that player's, and on Steam that it's Rewired's own answer.
            if (Rewired.ReInput.isReady && LastActiveMethod != null)
            {
                var parts = new List<string>();
                bool ok = true;
                foreach (var p in StGame.Items(Rewired.ReInput.players.Players))
                {
                    if (p == null) continue;
                    try
                    {
                        var mine = LastActive(p);
                        bool owned = mine == null || p.controllers.ContainsController(mine.type, mine.id);
                        bool same = StGame.GamePass || ReferenceEquals(mine, p.controllers.GetLastActiveController());
                        ok &= owned && same;
                        parts.Add($"{p.id}: {Ctl047(mine)}{(owned ? "" : " (not the player's)")}{(same ? "" : " (Rewired says otherwise)")}");
                    }
                    catch (Exception e) { ok = false; parts.Add($"{p.id}: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}"); }
                }
                Check("input: GameInput.LastActive reads every player, names only the player's own controllers" + (StGame.GamePass ? "" : " and matches Rewired"),
                    ok && parts.Count > 0, string.Join("; ", parts) + $"; Rewired's last overall {Ctl047(Rewired.ReInput.controllers.GetLastActiveController())}");
            }
            else Check("input: Rewired is ready and the toolkit has GameInput.LastActive", false, $"ready {Rewired.ReInput.isReady}, method {LastActiveMethod != null}");
        }

        private static IEnumerator Waits(Action then)
        {
            yield return new WaitForSeconds(0.1f);
            yield return null;
            then();
        }

        private static IEnumerator Ticks(Action tick)
        {
            for (int i = 0; i < 600; i++) { tick(); yield return null; }
        }
    }
}
