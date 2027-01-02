// 0.9.0: ModHud. --only hud: the display itself. --only hudlook: pictures for picking its dark edge, 0.10.0 (s0: outlined,
// s1: outlined and stronger, s2: plain letters over a widened copy; day, snow as a white wall, night, split screen in two
// and four); runs only when asked for by name.
// One source for both editions; run it as the host, on foot.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private bool HudLookWanted => (_only?.Value ?? "").Contains("hudlook");

        // ---- what's drawn ----

        private static TMP_Text HudPart(ModPlayer p, string name)
        {
            var root = KitProbe.HudRoot(p);
            if (!root || !root.activeSelf) return null;
            var t = root.transform.Find("Group/" + name);
            return t && t.gameObject.activeSelf ? t.GetComponent<TMP_Text>() : null;
        }

        private static string HudText(ModPlayer p, string name) => HudPart(p, name)?.text;

        // Every display that's drawn, whoever's it is: found by name, not through the toolkit's own list.
        private static List<RectTransform> HudObjects() =>
            UnityEngine.Object.FindObjectsOfType<RectTransform>().Where(t => t.name.StartsWith("ModHud P", StringComparison.Ordinal)).ToList();

        private static List<Rect> HudRects(ModPlayer p) =>
            new[] { "Clock", "Text", "Details" }.Select(n => HudPart(p, n)).Where(t => t != null)
                .Select(t => KitProbe.ScreenRect(t.rectTransform)).ToList();

        // "2:05 left", "1:02:03": the seconds it says, or -1.
        private static int HudSeconds(string clock)
        {
            if (clock == null) return -1;
            int total = 0;
            foreach (var part in clock.Replace(" left", "").Split(':'))
            {
                if (!int.TryParse(part, out int n)) return -1;
                total = total * 60 + n;
            }
            return total;
        }

        private static string Show090(Rect r) => $"({r.xMin:F0},{r.yMin:F0} {r.width:F0}x{r.height:F0})";

        private static void Clear090(string what, ModPlayer p, string otherName, Rect other)
        {
            var mine = HudRects(p);
            Check($"hud: nothing of it covers {otherName} ({what})", mine.Count > 0 && mine.All(r => !r.Overlaps(other)),
                $"{otherName} {Show090(other)}; hud {string.Join(" ", mine.Select(Show090))}");
        }

        // Every dark copy is laid out like its letters (0.9.0's wasn't, and smeared over them).
        private static void Copies090(string what, ModPlayer p)
        {
            var seen = new List<string>();
            bool same = true;
            foreach (var n in new[] { "Clock", "Text", "Details" })
            {
                var t = HudPart(p, n);
                if (t == null) continue;
                var copy = HudPart(p, n + " shadow");
                same &= copy != null && Mathf.Approximately(copy.fontSize, t.fontSize) && copy.text == t.text;
                seen.Add($"{n} {t.fontSize:F1}/{(copy != null ? copy.fontSize.ToString("F1") : "none")}");
            }
            Check($"hud: each dark copy has its text's size ({what})", seen.Count > 0 && same, string.Join(", ", seen));
        }

        // Inside this player's view, on screen.
        private static void Inside090(string what, ModPlayer p)
        {
            var root = KitProbe.HudRoot(p);
            var mine = HudRects(p);
            if (!root || mine.Count == 0) { Check($"hud: it shows ({what})", false); return; }
            var view = KitProbe.ScreenRect((RectTransform)root.transform);
            Check($"hud: it's inside the player's view ({what})", mine.All(r => r.xMin >= view.xMin - 1f && r.xMax <= view.xMax + 1f && r.yMin >= view.yMin - 1f && r.yMax <= view.yMax + 1f),
                $"view {Show090(view)}; hud {string.Join(" ", mine.Select(Show090))}");
        }

        private static ModHudCard Race090(float passed = 83f) =>
            new ModHudCard { Text = "2nd of 4 · Harbour sprint", Details = "Checkpoint 3 of 8", SecondsPassed = passed };

        private static ModHudCard Tag090(float left = 9f) =>
            new ModHudCard { Text = "You're it!", Details = "Tag someone before the time runs out", SecondsLeft = left };

        // ================================================================== the display

        private IEnumerator HudChecks090()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null || !me.Position.HasValue) { Check("hud: a local player with a character", false); yield break; }
            Check("hud: ModHud is available", ModHud.Available);
            if (!ModHud.Available) yield break;
            Check("hud: CanShow says Yes for a local player", ModHud.CanShow(me) == ModHudReach.Yes, $"{ModHud.CanShow(me)}");

            // One display per player: a change reuses it and Clear finds it (on Game Pass the player's key is a boxed number).
            ModHud.Show(this, me, new ModHudCard { Text = "one" });
            yield return Frames(2);
            ModHud.Show(this, me, new ModHudCard { Text = "two" });
            yield return Frames(2);
            var up = HudObjects();
            var texts = up.Select(r => { var t = r.transform.Find("Group/Text"); return t ? t.GetComponent<TMP_Text>().text : "?"; }).ToList();
            Check("hud: two changes leave exactly one text", up.Count == 1 && texts[0] == "two", $"{up.Count}: {string.Join(", ", texts)}");
            ModHud.Clear(this, me);
            yield return Frames(2);
            Check("hud: and Clear leaves none", HudObjects().Count == 0, $"{HudObjects().Count}");

            var sent = ModHud.Show(this, me, new ModHudCard { Text = "ST HUD race", Details = "Lap 1 of 3", SecondsLeft = 125f });
            float t0 = Time.realtimeSinceStartup;
            yield return Wait(0.7f);
            Check("hud: Show answers RanHere and the card is up", sent == ModSendResult.RanHere && HudText(me, "Text") == "ST HUD race" && HudText(me, "Details") == "Lap 1 of 3",
                $"{sent}, '{HudText(me, "Text")}', '{HudText(me, "Details")}'");
            Check("hud: the countdown says what is left", HudText(me, "Clock") == "2:05 left" || HudText(me, "Clock") == "2:04 left", HudText(me, "Clock"));
            var root = KitProbe.HudRoot(me);
            Check("hud: text only, no picture or plate under it", root && root.GetComponentsInChildren<Image>(true).Length == 0);
            var shadow = root ? root.transform.Find("Group/Text shadow") : null;
            var letters = HudPart(me, "Text");
            Info($"hud: material {letters?.fontSharedMaterial?.name}, shadow {(shadow ? "yes" : "no")}, screen {Screen.width}x{Screen.height}, hud {string.Join(" ", HudRects(me).Select(Show090))}");
            Copies090("whole screen", me);
            yield return Shot("hud-countdown");

            int worst = 0, frames = 0;
            while (Time.realtimeSinceStartup - t0 < 12f)
            {
                yield return new WaitForEndOfFrame();
                double left = 125d - (Time.realtimeSinceStartup - t0);
                int says = HudSeconds(HudText(me, "Clock"));
                worst = Math.Max(worst, Math.Abs(says - (int)Math.Ceiling(left)));
                frames++;
            }
            Check("hud: over 12 s the clock is never more than 1 s off", worst <= 1, $"{worst} s at worst in {frames} frames");

            float scale = Time.timeScale;
            ModHud.Show(this, me, new ModHudCard { Text = "ST HUD paused", SecondsPassed = 0f });
            yield return Frames(3);
            try
            {
                Time.timeScale = 0f;
                yield return new WaitForSecondsRealtime(2.5f);
                Check("hud: the clock goes on while the game is paused", HudSeconds(HudText(me, "Clock")) >= 2, HudText(me, "Clock"));
            }
            finally { Time.timeScale = scale; }

            yield return HudHiddenCost0100(me);

            var longText = string.Join(" ", Enumerable.Repeat("Wobbly", 40)).Substring(0, 200);
            var longDetails = new string('m', 80);
            ModHud.Show(this, me, new ModHudCard { Text = longText + "xyz", Details = longDetails + "xyz", SecondsLeft = 3700f });
            yield return Wait(0.7f);
            Check("hud: long texts are cut at 200 and 80 characters", HudText(me, "Text")?.Length == 200 && HudText(me, "Details")?.Length == 80,
                $"{HudText(me, "Text")?.Length}, {HudText(me, "Details")?.Length}");
            Check("hud: from an hour the clock has hours", (HudText(me, "Clock") ?? "").StartsWith("1:01:"), HudText(me, "Clock"));
            Inside090("the longest texts", me);
            yield return Shot("hud-long");

            yield return HudOthers090(me);
            yield return HudGame090(me);

            // ---- wrong cards ----
            ModHud.Show(this, me, new ModHudCard { Text = "ST HUD stays" });
            yield return Frames(3);
            var wrong = new (string What, ModHudCard Card)[]
            {
                ("no card", null),
                ("both clocks", new ModHudCard { Text = "x", SecondsLeft = 1f, SecondsPassed = 1f }),
                ("not a number", new ModHudCard { Text = "x", SecondsLeft = float.NaN }),
                ("infinity", new ModHudCard { Text = "x", SecondsPassed = float.PositiveInfinity }),
                ("over a day", new ModHudCard { Text = "x", SecondsLeft = 90000f }),
                ("no text", new ModHudCard { Text = "  " }),
            };
            Info("hud: the next warnings are from wrong cards on purpose");
            var answers = wrong.Select(w => $"{w.What}: {ModHud.Show(this, me, w.Card)}").ToList();
            yield return Frames(3);
            Check("hud: a wrong card answers Failed and what was there stays", answers.All(a => a.EndsWith(ModSendResult.Failed.ToString())) && HudText(me, "Text") == "ST HUD stays",
                string.Join(", ", answers) + "; " + HudText(me, "Text"));
            ModHud.Show(this, me, new ModHudCard { Text = "<b>two\nlines</b>", SecondsLeft = -5f });
            yield return Frames(3);
            Check("hud: tags stay letters, a line break is a space, negative seconds are 0", HudText(me, "Text") == "<b>two lines</b>" && HudText(me, "Clock") == "0:00 left",
                $"'{HudText(me, "Text")}', {HudText(me, "Clock")}");

            // ---- two mods ----
            var other = (BaseUnityPlugin)PluginInstance("cwan.moddingtoolkit");
            ModHud.Show(this, me, new ModHudCard { Text = "ST HUD mine" });
            ModHud.Clear(other, me);
            yield return Frames(3);
            Check("hud: another mod's Clear leaves the card", HudText(me, "Text") == "ST HUD mine", HudText(me, "Text"));
            ModHud.Show(other, me, new ModHudCard { Text = "ST HUD theirs" });
            yield return Frames(3);
            Check("hud: the last call wins between mods", HudText(me, "Text") == "ST HUD theirs", HudText(me, "Text"));
            var cleared = ModHud.Clear(other, me);
            yield return Frames(3);
            Check("hud: Clear takes it away", cleared == ModSendResult.RanHere && HudText(me, "Text") == null, $"{cleared}, {HudText(me, "Text")}");

            yield return HudSplit090(me);

            // ---- a world change ----
            me = Net.LocalPlayers.FirstOrDefault();
            ModHud.Show(this, me, new ModHudCard { Text = "ST HUD before the reload", SecondsLeft = 600f });
            yield return Wait(0.5f);
            var again = new Outcome();
            yield return ReloadWorld(again);
            me = Net.LocalPlayers.FirstOrDefault();
            if (!again.Ok || me == null) { Check("hud: the world loads again", false); yield break; }
            yield return Wait(1f);
            Check("hud: a world change takes it away", HudText(me, "Text") == null, HudText(me, "Text"));
            ModHud.Show(this, me, Race090());
            yield return Wait(0.7f);
            Check("hud: it shows again in the new world", HudText(me, "Clock") == "1:23" || HudText(me, "Clock") == "1:24", HudText(me, "Clock"));
            ModHud.Clear(this, me);
        }

        private static long _hdFrom, _hdTotal;
        private static int _hdTicks;

        private static void HdTickFrom() => _hdFrom = System.Diagnostics.Stopwatch.GetTimestamp();

        private static void HdTickTo()
        {
            _hdTotal += System.Diagnostics.Stopwatch.GetTimestamp() - _hdFrom;
            _hdTicks++;
        }

        // The mean time of ModHud's Tick over 300 frames, in ms; -1 when it didn't run.
        private IEnumerator HdMeasure(double[] into, int at)
        {
            _hdTotal = 0;
            _hdTicks = 0;
            for (int i = 0; i < 300; i++) yield return null;
            into[at] = _hdTicks == 0 ? -1 : _hdTotal * 1000d / System.Diagnostics.Stopwatch.Frequency / _hdTicks;
        }

        // While the game hides its canvas and a card waits, the canvas is looked up every frame (0.10.0 review, H2). Logged, no limit.
        private IEnumerator HudHiddenCost0100(ModPlayer me)
        {
            var tick = HarmonyLib.AccessTools.Method("ModdingToolkit.HudFeature:Tick");
            var root = KitProbe.HudRoot(me);
            var parent = root && root.transform.parent ? root.transform.parent.gameObject : null;
            if (tick == null || !parent) { Check("hud hidden: its Tick and the canvas are found", false, $"tick {tick != null}, canvas {(bool)parent}"); yield break; }
            var harmony = new HarmonyLib.Harmony("cwan.toolkitselftest.hud");
            var ms = new double[3];
            int look = KitProbe.HudLook;
            var card = new ModHudCard { Text = "ST HUD hidden", SecondsPassed = 0f };
            try
            {
                harmony.Patch(tick, new HarmonyLib.HarmonyMethod(typeof(SelfTest), nameof(HdTickFrom)), new HarmonyLib.HarmonyMethod(typeof(SelfTest), nameof(HdTickTo)));
                ModHud.Clear(this, me);
                yield return Wait(1f);
                yield return HdMeasure(ms, 0);
                ModHud.Show(this, me, card);
                yield return Wait(1f);
                yield return HdMeasure(ms, 1);
                parent.SetActive(false);
                KitProbe.HudLook = look == 0 ? 1 : 0;   // the display is made again, and can't be while the canvas is hidden
                yield return Wait(1f);
                bool waiting = !KitProbe.HudRoot(me);
                yield return HdMeasure(ms, 2);
                Check("hud hidden: the card waits while the canvas is hidden", waiting && !KitProbe.HudRoot(me));
                parent.SetActive(true);
                yield return Wait(1f);
                Check("hud hidden: and shows when the canvas is back", HudText(me, "Text") == "ST HUD hidden", HudText(me, "Text"));
            }
            finally
            {
                if (parent) parent.SetActive(true);
                KitProbe.HudLook = look;
                harmony.Unpatch(tick, HarmonyLib.HarmonyPatchType.All, "cwan.toolkitselftest.hud");
                ModHud.Clear(this, me);
            }
            Info($"hud hidden cost: Tick {ms[0]:F4} ms with no card, {ms[1]:F4} ms with the clock up, {ms[2]:F4} ms with the canvas hidden and a card waiting");
        }

        // Beside the toolkit's own short messages and the game's banner.
        private IEnumerator HudOthers090(ModPlayer me)
        {
            const string Banner = "ST HUD banner";
            ModHud.Show(this, me, Race090());
            ModNotify.Banner(this, me, Banner);
            ModNotify.Show(this, me, ModNotifyPlace.UpperCenter, "ST HUD headline", new ModNotifyOptions { Seconds = 6f });
            yield return Wait(1.2f);
            var pc = LocalPc(0);
            var headline = UnityEngine.Object.FindObjectsOfType<TextMeshProUGUI>().FirstOrDefault(t => t.name == "Upper center" && t.text == "ST HUD headline");
            if (!headline) Check("hud: the headline shows beside it", false);
            else Clear090("full view", me, "the headline", KitProbe.ScreenRect(headline.rectTransform));
            var banner = UnityEngine.Object.FindObjectsOfType<TextMeshProUGUI>().FirstOrDefault(t => t.text != null && t.text.Contains(Banner));
            if (!banner) Skip("hud: nothing of it covers the game's banner", "the banner's text wasn't found; see the picture");
            else Clear090("full view", me, "the game's banner", KitProbe.ScreenRect(banner.rectTransform));
            yield return Shot("hud-banner-headline");
            ModNotify.Clear(this, me, ModNotifyPlace.UpperCenter);
            ModHud.Clear(this, me);
        }

        // The game's job timers and money, made visible here.
        private IEnumerator HudGame090(ModPlayer me)
        {
            var ui = LocalPc(0).GetPlayerBasedUI();
            var parts = new List<(string Name, Component Part)>();
            foreach (var c in ui.GetComponentsInChildren<UIJobComponentJobTimer>(true)) parts.Add(("the job timer", c));
            foreach (var c in ui.GetComponentsInChildren<UIJobComponentJobStopwatch>(true)) parts.Add(("the job stopwatch", c));
            foreach (var c in ui.GetComponentsInChildren<UIPlayerBasedGameplayMoney>(true)) parts.Add(("the money", c));
            ModHud.Show(this, me, Race090());
            if (parts.Count == 0) Skip("hud: the game's timers and money", "none found under this player's UI");
            foreach (var (name, part) in parts)
            {
                var off = new List<GameObject>();
                for (var t = part.transform; t && t != ui.transform; t = t.parent)
                    if (!t.gameObject.activeSelf) off.Add(t.gameObject);
                foreach (var g in off) g.SetActive(true);
                yield return Wait(1.3f);
                var rect = part ? part.transform as RectTransform : null;
                var canvas = rect ? rect.GetComponentInParent<Canvas>() : null;
                if (!canvas || !canvas.enabled || rect.rect.width <= 0f) Skip($"hud: beside {name}", "it can't be made visible here");
                else
                {
                    Clear090("made visible by the test", me, name, KitProbe.ScreenRect(rect));
                    yield return Shot("hud-beside-" + name.Replace("the ", "").Replace(' ', '-'));
                }
                foreach (var g in off) if (g) g.SetActive(false);
                yield return Wait(1.8f);   // it goes back up
            }
            ModHud.Clear(this, me);
        }

        private IEnumerator HudSplit090(ModPlayer first)
        {
            for (int views = 2; views <= 4; views++)
            {
                var joined = new Outcome();
                yield return JoinLocalPlayer(joined);
                if (!joined.Ok) { Skip($"hud: split screen with {views}", "the join didn't work here"); break; }
                yield return Wait(2f);
                if (views == 3) continue;
                var players = Net.LocalPlayers.ToList();
                for (int i = 0; i < players.Count; i++) ModHud.Show(this, players[i], i % 2 == 0 ? Race090() : Tag090(60f));
                yield return Wait(1.3f);
                foreach (var p in players) Inside090($"{views} views, P{p.LocalPlayerId + 1}", p);
                foreach (var p in players) Copies090($"{views} views, P{p.LocalPlayerId + 1}", p);
                var one = players.FirstOrDefault(p => p.LocalPlayerId == 0);
                var left = HudRects(one);
                Check($"hud: {views} views, the top left view starts beside the banner", left.Count > 0 && left.Min(r => r.xMin) >= 464f * Screen.height / 1080f - 2f,
                    string.Join(" ", left.Select(Show090)));
                yield return Shot("hud-split-" + views);
                if (views == 4)
                {
                    // The longest text and details in a quarter.
                    ModHud.Show(this, one, new ModHudCard { Text = string.Join(" ", Enumerable.Repeat("Wobbly", 40)).Substring(0, 200), Details = new string('m', 80), SecondsLeft = 3700f });
                    yield return Wait(0.8f);
                    var root = KitProbe.HudRoot(one);
                    var high = HudRects(one);
                    float view = root ? KitProbe.ScreenRect((RectTransform)root.transform).height : 0f;
                    float used = high.Count > 0 ? high.Max(r => r.yMax) - high.Min(r => r.yMin) : 0f;
                    Check("hud: at its longest it stays under 30 % of a quarter's height", high.Count == 3 && used < 0.3f * view, $"{used:F0} of {view:F0}");
                    yield return Shot("hud-split-4-long");
                }
                foreach (var p in players) ModHud.Clear(this, p);
            }
            yield return DropJoinedPlayers();
            yield return Wait(2f);
        }

        // ================================================================== the pictures to pick from

        // The owner's brightness and contrast come with the copy; pictures are judged without them.
        private static void Neutral090()
        {
            var manager = SaveGameManager.InstanceRaw;
            var data = manager.GetGraphicsData();
            var was = new List<string>();
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            bool Named(string n) => n.IndexOf("bright", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("contrast", StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (var f in data.GetType().GetFields(F).Where(f => f.FieldType == typeof(float) && Named(f.Name)))
            {
                was.Add($"{f.Name} {f.GetValue(data)}");
                f.SetValue(data, 0f);
            }
            foreach (var p in data.GetType().GetProperties(F).Where(p => p.PropertyType == typeof(float) && p.CanWrite && Named(p.Name)))
            {
                was.Add($"{p.Name} {p.GetValue(data)}");
                p.SetValue(data, 0f);
            }
            manager.ApplyAllSettings();
            Info("hud look: set to 0 for the pictures (were: " + string.Join(", ", was) + ")");
        }

        // A white wall right before the camera: harder to read on than snow.
        private static GameObject Wall090()
        {
            var camera = Camera.main;
            foreach (var c in LocalCameras()) { var own = c ? c.GetComponentInChildren<Camera>() : null; if (own) { camera = own; break; } }
            if (!camera) return null;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var collider = wall.GetComponent<Collider>();
            if (collider) UnityEngine.Object.Destroy(collider);
            var shader = Shader.Find("Unlit/Color") ?? Shader.Find("UI/Default") ?? Shader.Find("Sprites/Default");
            if (!shader) { UnityEngine.Object.Destroy(wall); return null; }
            var material = new Material(shader) { color = Color.white };
            wall.GetComponent<Renderer>().material = material;
            wall.transform.SetParent(camera.transform, false);
            wall.transform.localPosition = new Vector3(0f, 0f, camera.nearClipPlane + 1f);
            wall.transform.localScale = new Vector3(30f, 30f, 1f);
            Info($"hud look: wall on {camera.name}, shader {shader.name}");
            return wall;
        }

        private IEnumerator HudLooks090()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null || !ModHud.Available) { Check("hud look: a player and ModHud", false, $"{ModHud.Available}"); yield break; }
            Neutral090();
            var cycle = DayNightCycle.InstanceExists ? DayNightCycle.Instance : null;
            float was = cycle ? ModTime.TimeOfDay : 0f;
            int look = KitProbe.HudLook;
            GameObject wall = null;
            try
            {
                foreach (var (scene, time) in new[] { ("day", 90f), ("snow", 90f), ("night", 270f) })
                {
                    if (cycle) cycle.SetTimeOfDay(time);
                    if (scene == "snow") Check("hud look: a white wall before the camera", wall = Wall090());
                    yield return Wait(3f);
                    for (int strength = 0; strength <= 2; strength++)
                    {
                        KitProbe.HudLook = strength;
                        ModHud.Show(this, me, Race090());
                        yield return Wait(0.8f);
                        Check($"hud look: {scene}, strength {strength}, race", HudText(me, "Clock") != null);
                        yield return Shot($"hud-{scene}-race-s{strength}");
                        ModHud.Show(this, me, Tag090());
                        yield return Wait(0.8f);
                        Check($"hud look: {scene}, strength {strength}, last seconds", HudText(me, "Clock") != null);
                        yield return Shot($"hud-{scene}-tag-s{strength}");
                    }
                    if (wall) { UnityEngine.Object.Destroy(wall); wall = null; }
                }
                if (cycle) cycle.SetTimeOfDay(90f);
                for (int views = 2; views <= 4; views++)
                {
                    var joined = new Outcome();
                    yield return JoinLocalPlayer(joined);
                    if (!joined.Ok) { Skip($"hud look: split screen with {views}", "the join didn't work here"); break; }
                    yield return Wait(3f);
                    if (views == 3) continue;
                    var players = Net.LocalPlayers.OrderBy(p => p.LocalPlayerId).ToList();
                    for (int strength = 0; strength <= 2; strength++)
                    {
                        KitProbe.HudLook = strength;
                        for (int i = 0; i < players.Count; i++) ModHud.Show(this, players[i], i % 2 == 0 ? Race090() : Tag090());
                        yield return Wait(0.8f);
                        yield return Shot($"hud-split{views}-s{strength}");
                    }
                    foreach (var p in players) ModHud.Clear(this, p);
                }
            }
            finally
            {
                KitProbe.HudLook = look;
                if (wall) UnityEngine.Object.Destroy(wall);
                if (cycle) cycle.SetTimeOfDay(was);
                ModHud.Clear(this, Net.LocalPlayers.FirstOrDefault());
            }
            yield return DropJoinedPlayers();
            yield return Wait(2f);
            yield return HudMenus090();
        }

        // With the Mods window and the pause menu open.
        private IEnumerator HudMenus090()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("hud look: a player for the menus", false); yield break; }
            var pc = (PlayerController)me.GameController;
            ModHud.Show(this, me, Race090());
            ModMenu.Open(me);
            yield return WaitFor(() => ModMenu.IsOpen(me), 8f);
            yield return Wait(1.3f);
            Check("hud look: the Mods window is open", ModMenu.IsOpen(me));
            yield return Shot("hud-mods-window");
            ModMenu.Close(me);
            yield return Wait(1.5f);
            var pm = UnitySingleton<UIPauseMenuCanvas>.Instance;
            if (!pm) Skip("hud look: the pause menu", "no pause canvas");
            else
            {
                pm.TogglePauseMenu(pc);
                yield return WaitFor(() => pm.IsShowingPauseMenu(), 5f);
                yield return Wait(1.3f);
                Check("hud look: the pause menu is open", pm.IsShowingPauseMenu());
                yield return Shot("hud-pause-menu");
                if (pm.IsShowingPauseMenu()) pm.HidePauseMenu(pm.playerController);
                yield return Wait(1f);
            }
            ModHud.Clear(this, me);
        }
    }
}
