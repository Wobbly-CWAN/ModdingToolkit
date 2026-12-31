// ToolkitSelfTest: checks for ModdingToolkit 0.4.5's on-screen text (ModNotify, D67): the feed, centre and headline, the
// game's prompt with up to 8 choices (two columns from 4, the game's row given back), and the input line under the feed.
// In a single-player world every player is local, so this covers what a player sees; the wire to another machine is the
// two-PC test, but the order rules it relies on (sequence numbers) are checked here on the toolkit's own state.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using ModdingToolkit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static readonly Type NFeature = AccessTools.TypeByName("ModdingToolkit.NotifyFeature");
        private static readonly Type NInput = AccessTools.TypeByName("ModdingToolkit.NotifyInput");

        private static Transform View(PlayerController pc)
        {
            var ext = pc.GetPlayerBasedUI()?.GetUIGameplayCanvas()?.GetExternalCanvas();
            return ext ? ext.transform.Find($"ModNotify P{pc.GetLocalPlayerid() + 1} (ModdingToolkit)") : null;
        }

        private static List<string> FeedShown(PlayerController pc)
        {
            var v = View(pc);
            if (!v) return new List<string>();
            return Enumerable.Range(0, ModNotify.FeedLines).Select(i => v.Find("Feed " + i)).Where(t => t && t.gameObject.activeSelf)
                .Select(t => t.GetComponent<TMP_Text>()).Where(t => t.color.a > 0.01f).Select(t => t.text).ToList();
        }

        private static string Shown(PlayerController pc, string name)
        {
            var t = View(pc)?.Find(name);
            if (!t || !t.gameObject.activeSelf) return null;
            var tx = t.GetComponent<TMP_Text>();
            return tx.color.a > 0.01f ? tx.text : null;
        }

        private static UIPlayerBasedPromptBasicPrompt Basic(PlayerController pc) =>
            StFields.BasicPrompt(pc.GetPlayerBasedUI().GetUIPromptCanvas());

        private static HorizontalOrVerticalLayoutGroup Row(UIPlayerBasedPromptBasicPrompt b) =>
            StFields.ButtonRow(b);

        /// <summary>The prompt's live buttons (old ones wait a frame for Destroy, so they're skipped by count).</summary>
        private static List<Button> PromptButtons(UIPlayerBasedPromptBasicPrompt b, int n)
        {
            var row = Row(b).transform;
            return Enumerable.Range(Math.Max(0, row.childCount - n), Math.Min(n, row.childCount)).Select(i => row.GetChild(i).GetComponentInChildren<Button>()).ToList();
        }

        private static RectTransform PromptBack(UIPlayerBasedPromptBasicPrompt b) => Row(b).transform.parent.Find("Background") as RectTransform;

        private static readonly Type NView = AccessTools.TypeByName("ModdingToolkit.NotifyView");

        /// <summary>The feed's bottom line and the input row sit above this player's minimap, on screen.</summary>
        private void CheckAboveMinimap(string what, PlayerController pc)
        {
            var view = View(pc);
            var comp = view ? StGame.GetComponent(view, NView) : null;
            bool fromMinimap = comp != null && (bool)AccessTools.Property(NView, "FromMinimap").GetValue(comp);
            float baseY = comp != null ? (float)AccessTools.Property(NView, "BaseY").GetValue(comp) : -1f;
            var mm = pc.GetPlayerBasedUI()?.GetComponentInChildren<UIGameplayMinimap>(true)?.transform as RectTransform;
            var line = view ? view.Find("Feed 0") as RectTransform : null;
            float ScreenY(RectTransform r, int corner)
            {
                var cs = StGame.Corners(r);
                var c = r.GetComponentInParent<Canvas>().rootCanvas;
                return RectTransformUtility.WorldToScreenPoint(c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera, cs[corner]).y;
            }
            float mmTop = mm ? ScreenY(mm, 1) : -1f, lineBottom = line ? ScreenY(line, 0) : -1f;
            float mmLeft = mm ? RectTransformUtility.WorldToScreenPoint(mm.GetComponentInParent<Canvas>().rootCanvas.worldCamera, StGame.Corners(mm)[0]).x : -1f;
            Check($"{what}: the feed is placed from the minimap's top edge, and its bottom line is above the minimap on screen",
                fromMinimap && mm && line && lineBottom > mmTop, $"from minimap {fromMinimap}, base {baseY:F0} units; screen: feed bottom {lineBottom:F0}, minimap top {mmTop:F0}, minimap left {mmLeft:F0}");
        }

        private static void Key(char c, KeyCode k = KeyCode.None, EventModifiers mods = EventModifiers.None)
        {
            var e = new Event { type = EventType.KeyDown, character = c, keyCode = k, modifiers = mods };
            AccessTools.Method(NInput, "OnKey").Invoke(null, new object[] { e });
        }

        private static void TypeText(string s) { foreach (var c in s) Key(c); }

        /// <summary>ModNotify.Input as the first ModNotify call for a player in a world draws its box (--only 0.7.2).</summary>
        private IEnumerator InputFirstChecks072()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("input first: a local player", false); yield break; }
            if (!ModNotify.Available) { Skip("input first", "ModNotify is off on this game version"); yield break; }
            var pc = (PlayerController)p1.GameController;
            var states = (IDictionary)AccessTools.Field(NFeature, "States").GetValue(null);
            // With Only, a section picked along with this one may have shown text already: the check below would test nothing.
            if (states.Contains(pc) && !string.IsNullOrWhiteSpace(_only?.Value)) { Skip("input first", "text was shown before"); yield break; }
            Check("input first: nothing has used ModNotify for this player since the world loaded (else the next check tests nothing)",
                !states.Contains(pc));
            var line = ModNotify.Input(this, p1, "First> ", null);
            yield return Frames(3);
            var box = View(pc)?.Find("Input");
            Check("input first: the input box is on screen", line.Active && box && box.gameObject.activeInHierarchy,
                $"active {line.Active}, view {(View(pc) ? "found" : "missing")}, box {(box ? box.gameObject.activeInHierarchy.ToString() : "missing")}; {line.Error}");
            yield return Shot("notify-input-first");
            line.Close();
            yield return Frames(2);
        }

        private IEnumerator NotifyChecks045()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("notify: a local player", false); yield break; }
            var pc = (PlayerController)p1.GameController;
            Check("notify: Available, 8 feed lines, prompts take 8 choices", ModNotify.Available && ModNotify.FeedLines == 8 && ModNotify.MaxChoices == 8,
                $"available {ModNotify.Available}, lines {ModNotify.FeedLines}, choices {ModNotify.MaxChoices}");
            if (!ModNotify.Available) yield break;
            var toolkit = PluginInstance("cwan.moddingtoolkit") as BaseUnityPlugin;

            // ---- the feed, centre and headline ----
            var r = ModNotify.Show(this, p1, ModNotifyPlace.Feed, "Feed line one");
            yield return Frames(2);
            Check("notify: Show to a local player runs here and puts a line in the feed", r == ModSendResult.RanHere && FeedShown(pc).SequenceEqual(new[] { "Feed line one" }),
                $"{r}; feed [{string.Join(" | ", FeedShown(pc))}]; view {(View(pc) ? "found" : "missing")}");
            ModNotify.Show(this, p1, ModNotifyPlace.Feed, "Feed line one");
            yield return Frames(2);
            Check("notify: the same text again restarts its time instead of a second line", FeedShown(pc).Count == 1, string.Join(" | ", FeedShown(pc)));
            for (int i = 2; i <= 10; i++) ModNotify.Show(this, p1, ModNotifyPlace.Feed, $"Line {i}: the quick brown fox jumps over the lazy dog");
            yield return Frames(2);
            var feed = FeedShown(pc);
            Check("notify: the feed shows the newest 8 lines, newest at the bottom (first in the list)", feed.Count == 8 && feed[0].StartsWith("Line 10") && feed[7].StartsWith("Line 3"),
                $"{feed.Count}: [{string.Join(" | ", feed.Select(f => f.Split(':')[0]))}]");
            var bottom = View(pc)?.Find("Feed 0") as RectTransform;
            var input = View(pc)?.Find("Input") as RectTransform;
            CheckAboveMinimap("notify", pc);

            ModNotify.Show(this, p1, ModNotifyPlace.Center, "3");
            ModNotify.Show(this, p1, ModNotifyPlace.UpperCenter, "Lap 2/3", new ModNotifyOptions { Color = new Color(1f, 0.85f, 0.3f) });
            yield return Frames(2);
            ModNotify.Show(this, p1, ModNotifyPlace.Center, "2");
            yield return Frames(2);
            Check("notify: Center and UpperCenter show; a new Center replaces the old", Shown(pc, "Center") == "2" && Shown(pc, "Upper center") == "Lap 2/3",
                $"center {Shown(pc, "Center")}, upper {Shown(pc, "Upper center")}");
            var upperTx = View(pc)?.Find("Upper center")?.GetComponent<TMP_Text>();
            Check("notify: the colour option colours the text", upperTx && Mathf.Abs(upperTx.color.b - 0.3f) < 0.05f, upperTx ? upperTx.color.ToString() : "-");
            yield return Shot("notify-feed-center-upper");

            ModNotify.Show(this, p1, ModNotifyPlace.Center, "Short", new ModNotifyOptions { Seconds = 0.4f });
            yield return new WaitForSecondsRealtime(1.2f);
            Check("notify: Seconds sets how long it shows", Shown(pc, "Center") == null, Shown(pc, "Center"));
            ModNotify.Show(this, p1, ModNotifyPlace.UpperCenter, "Waiting for players", new ModNotifyOptions { Seconds = 0f });
            yield return new WaitForSecondsRealtime(4.6f);
            Check("notify: Seconds 0 stays past the default", Shown(pc, "Upper center") == "Waiting for players", Shown(pc, "Upper center"));
            if (toolkit != null) ModNotify.Clear(toolkit, p1, ModNotifyPlace.UpperCenter);
            yield return Frames(2);
            Check("notify: Clear by another mod leaves this mod's text", Shown(pc, "Upper center") == "Waiting for players", Shown(pc, "Upper center"));
            var cr = ModNotify.Clear(this, p1, ModNotifyPlace.UpperCenter);
            yield return Frames(2);
            Check("notify: Clear takes this mod's text off", cr == ModSendResult.RanHere && Shown(pc, "Upper center") == null, $"{cr}, {Shown(pc, "Upper center")}");
            ModNotify.Clear(this, p1, ModNotifyPlace.Feed);
            yield return Frames(2);
            Check("notify: Clear(Feed) takes this mod's lines off", FeedShown(pc).Count == 0, string.Join(" | ", FeedShown(pc)));

            string longText = new string('x', 300);
            ModNotify.Show(this, p1, ModNotifyPlace.Feed, longText);
            yield return Frames(2);
            Check("notify: text is cut to 200 characters", FeedShown(pc).FirstOrDefault()?.Length == 200, $"{FeedShown(pc).FirstOrDefault()?.Length}");
            ModNotify.Clear(this, p1, ModNotifyPlace.Feed);
            Check("notify: no player is NoPeer", ModNotify.Show(this, null, ModNotifyPlace.Feed, "x") == ModSendResult.NoPeer);
            ModSendResult offMain = ModSendResult.Queued;
            var th = new System.Threading.Thread(() => offMain = ModNotify.Show(this, p1, ModNotifyPlace.Feed, "from a thread"));
            th.Start(); th.Join();
            Check("notify: a call from another thread is Failed and shows nothing", offMain == ModSendResult.Failed, offMain.ToString());

            // ---- order of the host's messages (the rule the wire relies on) ----
            var apply = AccessTools.Method(NFeature, "Apply");
            var clear = AccessTools.Method(NFeature, "ApplyClear");
            string g = "cwan.selftest.seq";
            apply.Invoke(null, new object[] { pc, ModNotifyPlace.Center, "seq 5", 0f, Color.white, g, (uint?)5u });
            apply.Invoke(null, new object[] { pc, ModNotifyPlace.Center, "seq 4", 0f, Color.white, g, (uint?)4u });
            clear.Invoke(null, new object[] { pc, ModNotifyPlace.Center, g, (uint?)3u });
            foreach (var s in new uint[] { 8, 6, 7 }) apply.Invoke(null, new object[] { pc, ModNotifyPlace.Feed, "seq " + s, 0f, Color.white, g, (uint?)s });
            yield return Frames(2);
            Check("notify: a host message older than the one shown is skipped (Center, Clear)", Shown(pc, "Center") == "seq 5", Shown(pc, "Center"));
            Check("notify: the host's feed lines go in by sequence", FeedShown(pc).Take(3).SequenceEqual(new[] { "seq 8", "seq 7", "seq 6" }), string.Join(" | ", FeedShown(pc)));
            clear.Invoke(null, new object[] { pc, ModNotifyPlace.Center, g, (uint?)9u });
            clear.Invoke(null, new object[] { pc, ModNotifyPlace.Feed, g, (uint?)9u });
            yield return Frames(2);
            Check("notify: a newer Clear takes them off", Shown(pc, "Center") == null && FeedShown(pc).Count == 0, $"{Shown(pc, "Center")}; {string.Join(" | ", FeedShown(pc))}");
            // Out of order: a feed line sent before a Clear that came first stays cleared.
            clear.Invoke(null, new object[] { pc, ModNotifyPlace.Feed, g, (uint?)12u });
            apply.Invoke(null, new object[] { pc, ModNotifyPlace.Feed, "seq 11, sent before the clear", 0f, Color.white, g, (uint?)11u });
            // A repeat takes the newer number: a Clear sent between the two doesn't take it off.
            apply.Invoke(null, new object[] { pc, ModNotifyPlace.Feed, "repeat", 0f, Color.white, g, (uint?)30u });
            apply.Invoke(null, new object[] { pc, ModNotifyPlace.Feed, "repeat", 0f, Color.white, g, (uint?)32u });
            clear.Invoke(null, new object[] { pc, ModNotifyPlace.Feed, g, (uint?)31u });
            // Another mod's Clear that overtook this mod's Show doesn't hide it.
            clear.Invoke(null, new object[] { pc, ModNotifyPlace.Center, "cwan.selftest.other", (uint?)42u });
            apply.Invoke(null, new object[] { pc, ModNotifyPlace.Center, "mod B's", 0f, Color.white, g, (uint?)41u });
            yield return Frames(2);
            Check("notify: out of order, a feed line older than its mod's Clear stays off; a repeat keeps the newer number",
                FeedShown(pc).SequenceEqual(new[] { "repeat" }), string.Join(" | ", FeedShown(pc)));
            Check("notify: out of order, another mod's Clear doesn't hide this mod's Center text", Shown(pc, "Center") == "mod B's", Shown(pc, "Center"));
            clear.Invoke(null, new object[] { pc, ModNotifyPlace.Feed, g, (uint?)50u });
            clear.Invoke(null, new object[] { pc, ModNotifyPlace.Center, g, (uint?)50u });
            AccessTools.Method(NFeature, "ResetSequences").Invoke(null, null);

            ModNotify.Show(this, p1, ModNotifyPlace.Feed, "Ma\u0219ina \u2713 caf\u00e9");   // ș and ✓ aren't in the game's font, é is
            yield return Frames(2);
            Check("notify: characters the game's font lacks show as '?', Latin-1 stays", FeedShown(pc).FirstOrDefault() == "Ma?ina ? caf\u00e9", FeedShown(pc).FirstOrDefault());
            ModNotify.Clear(this, p1, ModNotifyPlace.Feed);

            yield return PromptChecks045(p1, pc);
            yield return InputChecks045(p1, pc);
        }

        private IEnumerator PromptChecks045(ModPlayer p1, PlayerController pc)
        {
            var basic = Basic(pc);
            if (!basic) { Check("prompt: the game's prompt exists", false); yield break; }
            var mgr = pc.GetPlayerControllerInputManager();
            bool inputBefore = mgr.IsGameplayInputEnabled();
            var row = Row(basic);
            var back = PromptBack(basic);
            Vector2 backSize = back ? back.sizeDelta : Vector2.zero;
            string desc = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"Line {i}: vote for where the next race goes."));

            // three choices: the game's own row
            ModPromptAnswer got = null;
            var h = ModNotify.Prompt(this, p1, "Pick one", "Three choices stay in the game's row.", new[] { "Red", "Green", "Blue" }, a => got = a);
            yield return WaitFor(() => basic.IsShowing(), 3f);
            yield return Frames(2);
            Check("prompt: shows the game's prompt; 3 choices keep its row", h.Result == ModSendResult.RanHere && basic.IsShowing() && row.enabled,
                $"{h.Result}, showing {basic.IsShowing()}, row {row.enabled}");
            var bs = PromptButtons(basic, 3);
            yield return new WaitForSecondsRealtime(0.5f);   // the game's buttons ignore clicks for 0.3 s (Hide still runs)
            bs[1].onClick.Invoke();
            yield return Frames(2);
            Check("prompt: a click answers once with the index and text", got != null && got.How == ModPromptEnd.Chosen && got.Choice == 1 && got.ChoiceText == "Green" && !h.Active,
                got?.ToString() ?? "no answer");
            yield return WaitFor(() => !basic.IsShowing(), 3f);

            // eight choices: two columns, then the game's layout back
            got = null;
            var labels = new[] { "Harbour sprint", "Mountain climb", "Desert loop", "Space station dash", "City streets", "Island tour, the long way", "Docks figure of eight", "Skip this vote" };
            h = ModNotify.Prompt(this, p1, "Vote: the next race", desc, labels, a => got = a);
            yield return WaitFor(() => basic.IsShowing(), 3f);
            yield return Frames(3);
            bs = PromptButtons(basic, 8);
            var rts = bs.Select(b => (RectTransform)b.transform).ToList();
            bool twoCols = !row.enabled && rts.Count == 8 && rts[0].anchoredPosition.x < 0 && rts[1].anchoredPosition.x > 0 && rts[6].anchoredPosition.y < rts[0].anchoredPosition.y;
            Check("prompt: 8 choices stand in two columns in a taller frame", twoCols && back && back.sizeDelta.y > backSize.y,
                $"row {row.enabled}; first {rts.FirstOrDefault()?.anchoredPosition}, second {rts.Skip(1).FirstOrDefault()?.anchoredPosition}; frame {back?.sizeDelta} (was {backSize})");
            var nav = bs[0].navigation;
            Check("prompt: arrow keys move down and across the columns", nav.selectOnDown == bs[2] && nav.selectOnRight == bs[1], $"down {nav.selectOnDown?.name}, right {nav.selectOnRight?.name}");
            yield return Shot("notify-prompt-8");
            yield return new WaitForSecondsRealtime(0.5f);   // the game's buttons ignore clicks for 0.3 s (Hide still runs)
            bs[6].onClick.Invoke();
            yield return WaitFor(() => !basic.IsShowing(), 3f);
            yield return Frames(3);
            Check("prompt: the seventh choice answers 6", got != null && got.Choice == 6 && got.ChoiceText == "Docks figure of eight", got?.ToString());
            Check("prompt: the game's row and frame are back after it closes", row.enabled && back && back.sizeDelta == backSize, $"row {row.enabled}, frame {back?.sizeDelta}");

            // no choices: the game's OK
            got = null;
            ModNotify.Prompt(this, p1, "Notice", "Just the game's OK.", null, a => got = a);
            yield return WaitFor(() => basic.IsShowing(), 3f);
            yield return Frames(2);
            bs = PromptButtons(basic, 1);
            string okLabel = bs[0]?.GetComponentInChildren<TMP_Text>()?.text;
            yield return new WaitForSecondsRealtime(0.5f);   // the game's buttons ignore clicks for 0.3 s (Hide still runs)
            bs[0].onClick.Invoke();
            yield return WaitFor(() => !basic.IsShowing(), 3f);
            Check("prompt: no choices shows the game's OK, which answers 0", got != null && got.How == ModPromptEnd.Chosen && got.Choice == 0, $"{got}; label {okLabel}");

            // two at once: the second waits
            ModPromptAnswer first = null, second = null;
            var h1 = ModNotify.Prompt(this, p1, "First", "", new[] { "A", "B" }, a => first = a);
            var h2 = ModNotify.Prompt(this, p1, "Second", "", new[] { "C", "D" }, a => second = a);
            yield return WaitFor(() => basic.IsShowing(), 3f);
            yield return Frames(2);
            var titleTx = StFields.PromptTitle(basic);
            Check("prompt: a second prompt waits while the first shows", titleTx?.text == "First" && h2.Active && second == null, $"title {titleTx?.text}");
            h1.Close();
            yield return WaitFor(() => titleTx.text == "Second" && basic.IsShowing(), 4f);
            Check("prompt: Close answers Closed, then the waiting one shows", first?.How == ModPromptEnd.Closed && titleTx.text == "Second", $"{first}; title {titleTx.text}");
            h2.Close();
            yield return WaitFor(() => !basic.IsShowing(), 3f);
            Check("prompt: Close on the showing one hides it", second?.How == ModPromptEnd.Closed && !basic.IsShowing(), second?.ToString());

            // a timeout
            got = null;
            ModNotify.Prompt(this, p1, "Quick", "", new[] { "Yes", "No" }, a => got = a, new ModPromptOptions { TimeoutSeconds = 1f });
            yield return WaitFor(() => got != null, 4f);
            Check("prompt: TimeoutSeconds closes it with TimedOut", got?.How == ModPromptEnd.TimedOut && got.Choice == -1, got?.ToString());
            yield return WaitFor(() => !basic.IsShowing(), 3f);

            // too many choices: NotShown, answered on the next frame
            got = null;
            int calls = 0;
            var bad = ModNotify.Prompt(this, p1, "Too many", "", Enumerable.Range(1, 9).Select(i => "C" + i).ToList(), a => { got = a; calls++; });
            bool sync = got != null;
            bad.Close();   // a Close in the same frame finds it already ended
            yield return Frames(2);
            Check("prompt: 9 choices isn't shown; done runs once, on a later frame, as NotShown even after a Close",
                !sync && calls == 1 && got?.How == ModPromptEnd.NotShown && bad.How == ModPromptEnd.NotShown && !bad.Active && bad.Error != null && !basic.IsShowing(), $"{got}; calls {calls}; {bad.Error}");

            // 16 waiting at most: the 17th is Busy and answered NotShown
            var many = new List<ModPrompt>();
            var manyAnswers = new List<ModPromptAnswer>();
            for (int i = 0; i < 17; i++) many.Add(ModNotify.Prompt(this, p1, "Queued " + i, "", new[] { "OK" }, a => manyAnswers.Add(a)));
            yield return Frames(2);
            Check("prompt: a 17th waiting prompt for one player is Busy and answered NotShown",
                many[16].Result == ModSendResult.Busy && !many[16].Active && manyAnswers.Count == 1 && manyAnswers[0].How == ModPromptEnd.NotShown && many[15].Active,
                $"{many[16].Result}; answers {manyAnswers.Count}; 16th active {many[15].Active}");
            foreach (var m in many) m.Close();
            yield return WaitFor(() => !basic.IsShowing(), 3f);
            Check("prompt: closing them all answers each once", manyAnswers.Count == 17, $"{manyAnswers.Count}");

            // the game's own prompt over ours: ours ends, and the game gets its row
            got = null;
            ModNotify.Prompt(this, p1, "Ours", desc, labels, a => got = a);
            yield return WaitFor(() => basic.IsShowing(), 3f);
            yield return Frames(2);
            pc.GetPlayerBasedUI().GetUIPromptCanvas().ShowPrompt("The game's", "A prompt the game shows.", new PromptButtonAction("OK", null), new PromptButtonAction("Back", null));
            yield return Frames(3);
            Check("prompt: the game's prompt over ours ends ours (ClosedByGame) and has its own row and frame",
                got?.How == ModPromptEnd.ClosedByGame && row.enabled && back.sizeDelta == backSize, $"{got}; row {row.enabled}, frame {back?.sizeDelta}");
            yield return Shot("notify-prompt-game-after-ours");
            // ours waits behind the game's
            got = null;
            ModNotify.Prompt(this, p1, "After the game's", "", new[] { "One", "Two" }, a => got = a);
            yield return Frames(10);
            Check("prompt: a prompt waits while the game's is showing", titleTx.text == "The game's" && got == null, titleTx.text);
            pc.GetPlayerBasedUI().GetUIPromptCanvas().HidePrompt();
            yield return WaitFor(() => titleTx.text == "After the game's" && basic.IsShowing(), 4f);
            Check("prompt: it shows once the game's closes", titleTx.text == "After the game's", titleTx.text);
            pc.GetPlayerBasedUI().GetUIPromptCanvas().HidePrompt();
            yield return Frames(3);
            Check("prompt: hidden by the game, it answers ClosedByGame", got?.How == ModPromptEnd.ClosedByGame, got?.ToString());
            yield return WaitFor(() => !basic.IsShowing(), 3f);
            yield return Frames(3);
            Check("prompt: after all of them (the game's over ours included) the player's movement and camera are back",
                inputBefore && mgr.IsGameplayInputEnabled(), $"before {inputBefore}, after {mgr.IsGameplayInputEnabled()}");
        }

        private IEnumerator InputChecks045(ModPlayer p1, PlayerController pc)
        {
            var mgr = pc.GetPlayerControllerInputManager();
            bool before0 = mgr.IsGameplayInputEnabled();
            ModNotify.Show(this, p1, ModNotifyPlace.Feed, "An old line, faded by now", new ModNotifyOptions { Seconds = 0.3f });
            ModNotify.Show(this, p1, ModNotifyPlace.Feed, "Another line");
            yield return new WaitForSecondsRealtime(1f);
            int before = FeedShown(pc).Count;

            ModInputAnswer got = null;
            var line = ModNotify.Input(this, p1, "Custom Text> ", a => got = a);
            Key('t');   // the frame it opened: dropped, like the key a mod opens it with
            yield return Frames(2);
            var kb = Rewired.ReInput.controllers.Keyboard;
            Check("input: opens for player 1; IsTyping; the player's game input and Rewired's keyboard are off",
                line.Active && ModNotify.IsTyping && !mgr.IsGameplayInputEnabled() && kb != null && !kb.enabled,
                $"active {line.Active}, typing {ModNotify.IsTyping}, gameplay {mgr.IsGameplayInputEnabled()}, keyboard {kb?.enabled}; {line.Error}");
            Check("input: the key in the frame it opened isn't typed", line.Text == "", $"\"{line.Text}\"");
            Check("input: while typing the feed shows its faded lines too", FeedShown(pc).Count > before, $"{FeedShown(pc).Count} vs {before}");
            var second = ModNotify.Input(this, p1, "Again> ", null);
            Check("input: a second input line while one is open isn't shown", !second.Active && second.Error != null, second.Error);

            TypeText("Hello wobbly"); Key('\0', KeyCode.Backspace);
            Key('\0', KeyCode.Backspace, EventModifiers.Control);
            TypeText("world ✓");   // ✓ isn't in the game's font: dropped
            yield return Frames(2);
            Check("input: typing, Backspace, Ctrl+Backspace; characters the font lacks are dropped", line.Text == "Hello world ", $"\"{line.Text}\"");
            GUIUtility.systemCopyBuffer = "pasted\ntext";
            Key('v', KeyCode.V, EventModifiers.Control);
            yield return Frames(2);
            Check("input: Ctrl+V pastes on one line", line.Text == "Hello world pasted text", $"\"{line.Text}\"");
            var inputTx = View(pc)?.Find("Input/Text")?.GetComponent<TMP_Text>();
            Check("input: the line shows under the feed with the label", View(pc)?.Find("Input")?.gameObject.activeSelf == true && inputTx && inputTx.text.StartsWith("Hello world"),
                inputTx ? inputTx.text : "no line");
            yield return Shot("notify-input-line");
            Key('\0', KeyCode.Return);
            yield return Frames(3);
            Check("input: Enter answers Submitted with the text", got?.How == ModInputEnd.Submitted && got.Text == "Hello world pasted text", got?.ToString());
            Check("input: closed, the player's game input and the keyboard come back", !ModNotify.IsTyping && mgr.IsGameplayInputEnabled() == before0 && before0 && kb.enabled,
                $"typing {ModNotify.IsTyping}, gameplay {mgr.IsGameplayInputEnabled()} (before the line opened: {before0}), keyboard {kb.enabled}");

            got = null;
            line = ModNotify.Input(this, p1, "> ", a => got = a, new ModInputOptions { Text = "draft", MaxLength = 7 });
            yield return Frames(2);
            TypeText("123");
            Check("input: Text starts the line; MaxLength caps it", line.Text == "draft12", $"\"{line.Text}\"");
            Key('\0', KeyCode.Escape);
            yield return Frames(2);
            Check("input: Esc answers Cancelled with no text", got?.How == ModInputEnd.Cancelled && got.Text == null, got?.ToString());

            got = null;
            line = ModNotify.Input(this, p1, "> ", a => got = a);
            yield return Frames(2);
            line.Close();
            yield return Frames(2);
            Check("input: Close answers Closed and gives the input back", got?.How == ModInputEnd.Closed && mgr.IsGameplayInputEnabled() && kb.enabled, $"{got}; gameplay {mgr.IsGameplayInputEnabled()}, keyboard {kb.enabled}");
            ModNotify.Clear(this, p1, ModNotifyPlace.Feed);
        }

        private static readonly Type CBehaviour = AccessTools.TypeByName("ModdingToolkit.ConsoleBehaviour");
        private static readonly Type CWindow = AccessTools.TypeByName("ModdingToolkit.ConsoleWindow");

        private static string FocusAt(string pass) => AccessTools.Field(CWindow, "FocusAt" + pass).GetValue(null) as string ?? "";
        private static bool ConsoleOpen() => (bool)AccessTools.Property(CBehaviour, "WindowOpen").GetValue(null);

        /// <summary>The input line has the keys: focused at Layout (laid out like the key events' pass) and Repaint, one id.</summary>
        private static bool ConsoleTyping(out string seen)
        {
            string l = FocusAt("Layout"), r = FocusAt("Repaint");
            seen = $"layout {l}, repaint {r}";
            return l.StartsWith("toolkit_console_input:") && l == r;
        }

        /// <summary>The console window: typing goes in without a click (also after a stale focus id), F6 and Esc close it.</summary>
        private IEnumerator ConsoleChecks045()
        {
            var inst = AccessTools.Property(CBehaviour, "Instance").GetValue(null) as MonoBehaviour;
            if (!inst) { Check("console: the window exists", false); yield break; }
            var open = AccessTools.Method(CBehaviour, "Open");
            var close = AccessTools.Method(CBehaviour, "Close");
            var window = AccessTools.Field(CBehaviour, "window").GetValue(inst);
            var keys = AccessTools.Method(CWindow, "Keys");
            var released = AccessTools.Field(CWindow, "KeyReleased");
            bool Closes(KeyCode k, EventModifiers mods = EventModifiers.None) =>
                !(bool)keys.Invoke(window, new object[] { new Event { type = EventType.KeyDown, keyCode = k, modifiers = mods } });
            ModConsole.Print("selftest: a line in the log, so the log draws its rows");

            open.Invoke(inst, null);
            yield return Frames(4);
            bool typing1 = ConsoleTyping(out var seen1);
            Check("console: opened, the input line has the keys at once, with one control id in every pass (no click needed)", ConsoleOpen() && typing1, seen1);
            yield return Shot("console-open");
            GUIUtility.keyboardControl = 987654;   // the focus moved away while open (a stale id, another IMGUI window)
            yield return Frames(3);
            Check("console: the focus moved away while open, the input line takes it back", ConsoleTyping(out var seen2), seen2);

            released.SetValue(window, false);   // as if F6 were still held from opening it
            Check("console: a held console key's repeats don't close it", !Closes(KeyCode.F6));
            yield return Frames(3);
            Check("console: once released, the console key (F6) closes it from inside the window", (bool)released.GetValue(window) && Closes(KeyCode.F6));
            Check("console: Esc closes it", Closes(KeyCode.Escape));
            Check("console: Shift+F6 and typing don't", !Closes(KeyCode.F6, EventModifiers.Shift) && !Closes(KeyCode.A));
            close.Invoke(inst, null);
            yield return Frames(3);
            Check("console: closing drops its focus", GUIUtility.keyboardControl == 0 && !ConsoleOpen(), $"focus {GUIUtility.keyboardControl}");
            open.Invoke(inst, null);
            yield return Frames(4);
            Check("console: opened again, the input line has the keys again", ConsoleTyping(out var seen3), seen3);
            close.Invoke(inst, null);
            yield return Frames(2);
        }

        /// <summary>Two-way split-screen: player 2's view (narrow) gets its own text and the 8-choice prompt; player 2 can't type.</summary>
        private IEnumerator NotifySplitChecks045()
        {
            var joined = new Outcome();
            yield return JoinLocalPlayer(joined);
            if (!joined.Ok) { Skip("notify split: a second local player", "the join didn't work here"); yield break; }
            yield return new WaitForSecondsRealtime(2f);
            var p2 = Net.PlayerFor(LastJoined);
            var p1 = Net.LocalPlayers.FirstOrDefault(p => p.LocalPlayerId == 0);
            if (p2 == null || p1 == null) { Check("notify split: both players", false); yield return DropLocalPlayer(new Outcome()); yield break; }
            for (int i = 1; i <= 8; i++) ModNotify.Show(this, p2, ModNotifyPlace.Feed, $"Player 2, line {i}");
            ModNotify.Show(this, p2, ModNotifyPlace.UpperCenter, "Lap 1/3");
            ModNotify.Show(this, p1, ModNotifyPlace.Center, "Go!");
            ModPromptAnswer got = null;
            string desc = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"Line {i}: vote for where the next race goes."));
            var h = ModNotify.Prompt(this, p2, "Vote: the next race", desc, new[] { "Harbour sprint", "Mountain climb", "Desert loop", "Space station dash", "City streets", "Island tour, the long way", "Docks figure of eight", "Skip this vote" }, a => got = a);
            var basic2 = Basic(LastJoined);
            yield return WaitFor(() => basic2.IsShowing(), 4f);
            yield return Frames(3);
            Check("notify split: each player's text is in their own view", FeedShown(LastJoined).Count == 8 && Shown(LastJoined, "Upper center") == "Lap 1/3" && Shown((PlayerController)p1.GameController, "Center") == "Go!" && Shown(LastJoined, "Center") == null,
                $"p2 feed {FeedShown(LastJoined).Count}, p2 upper {Shown(LastJoined, "Upper center")}, p1 center {Shown((PlayerController)p1.GameController, "Center")}");
            var back = PromptBack(basic2);
            var canvasRt = basic2.GetComponentInParent<Canvas>()?.transform as RectTransform;
            Info($"notify split: player 2's canvas {canvasRt?.rect.size}, prompt frame {back?.sizeDelta}, screen {Screen.width}x{Screen.height}");
            CheckAboveMinimap("notify split: player 2", LastJoined);
            yield return Shot("notify-split-prompt-8");
            var bad = ModNotify.Input(this, p2, "> ", null);
            Check("notify split: player 2 can't type (the keyboard is player 1's)", !bad.Active && bad.Error != null, bad.Error);
            h.Close();
            yield return WaitFor(() => !basic2.IsShowing(), 3f);
            ModNotify.Clear(this, p2, ModNotifyPlace.Feed);
            ModNotify.Clear(this, p2, ModNotifyPlace.UpperCenter);
            yield return Frames(3);
            Check("notify split: Close on player 2's prompt answers Closed", got?.How == ModPromptEnd.Closed, got?.ToString());

            // Four-way: the smallest views get the 8-choice prompt, the feed and the headline (D67).
            var joinedAll = new List<PlayerController> { LastJoined };
            for (int n = 0; n < 2; n++)
            {
                var more = new Outcome();
                yield return JoinLocalPlayer(more);
                if (!more.Ok) break;
                joinedAll.Add(LastJoined);
                yield return new WaitForSecondsRealtime(2f);
            }
            if (joinedAll.Count < 3) Skip("notify split: four players", "the third or fourth join didn't work here");
            else
            {
                var labels8 = new[] { "Harbour sprint", "Mountain climb", "Desert loop", "Space station dash", "City streets", "Island tour, the long way", "Docks figure of eight", "Skip this vote" };
                var handles = new List<ModPrompt>();
                var all = LocalPcs();
                foreach (var pc in all)
                {
                    var mp = Net.PlayerFor(pc);
                    for (int i = 1; i <= 3; i++) ModNotify.Show(this, mp, ModNotifyPlace.Feed, $"P{pc.GetLocalPlayerid() + 1}: feed line {i} of a chat");
                    ModNotify.Show(this, mp, ModNotifyPlace.UpperCenter, "Lap 2/3");
                    handles.Add(ModNotify.Prompt(this, mp, "Vote: the next race", desc, labels8, null));
                }
                yield return WaitFor(() => all.All(pc => Basic(pc).IsShowing()), 5f);
                yield return Frames(4);
                yield return Shot("notify-split4-prompt-8");
                var outside = new List<string>();
                foreach (var pc in all)
                {
                    var back4 = PromptBack(Basic(pc));
                    var cam = pc.GetGameplayCamera()?.GetCamera();
                    var canvas = back4 ? back4.GetComponentInParent<Canvas>().rootCanvas : null;
                    if (!back4 || !cam || !canvas) { outside.Add($"P{pc.GetLocalPlayerid() + 1}: no frame or camera"); continue; }
                    var cs = StGame.Corners(back4);
                    var a0 = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, cs[0]);
                    var a2 = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, cs[2]);
                    var view = cam.pixelRect;
                    if (a0.x < view.xMin - 1 || a0.y < view.yMin - 1 || a2.x > view.xMax + 1 || a2.y > view.yMax + 1)
                        outside.Add($"P{pc.GetLocalPlayerid() + 1}: frame {a0}-{a2} in view {view}");
                    Info($"notify split4: P{pc.GetLocalPlayerid() + 1} canvas {(canvas.transform as RectTransform).rect.size}, view {view}, frame on screen {a0}-{a2}");
                }
                Check("notify split: with four players each 8-choice prompt stays inside its own view", outside.Count == 0, string.Join("; ", outside));
                CheckAboveMinimap("notify split: player 4", all.Last());
                foreach (var hh in handles) hh.Close();
                foreach (var pc in all) { var mp = Net.PlayerFor(pc); ModNotify.Clear(this, mp, ModNotifyPlace.Feed); ModNotify.Clear(this, mp, ModNotifyPlace.UpperCenter); }
                yield return WaitFor(() => all.All(pc => !Basic(pc).IsShowing()), 4f);
            }
            for (int i = joinedAll.Count - 1; i >= 0; i--)
            {
                yield return DropLocalPlayer(new Outcome(), joinedAll[i]);
                yield return Frames(5);
            }
        }
    }
}
