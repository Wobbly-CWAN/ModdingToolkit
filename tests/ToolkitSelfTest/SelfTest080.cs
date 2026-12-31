// 0.8.0 (--only 0.8.0): key squares in the hint line, shaders from the DLL, the pattern window's side panel, and what a
// world setting takes. The short click has no game check: fed presses last whole frames.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator Checks080()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("0.8.0: a local player", false); yield break; }
            yield return HintKeys080(me);
            yield return Shaders080();
            yield return Pattern080(me);
            ConfigTypes080();
        }

        // ---- the pattern window: a grid with a panel beside it, or a page of its own in split screen ----

        private const int Cells080 = 96;   // twelve lines of eight: the last one is out of view at first

        private static void Panel080(MenuPage p)
        {
            p.AddHeader("Its colours");
            p.AddButton("Mix them", () => { });
            p.AddButton("Start over", () => { });
            p.AddSwatches("cols", Enumerable.Range(0, 24).Select(i => (Color32)Color.HSVToRGB(i / 24f, 0.7f, 0.9f)).ToList(), _ => { },
                new MenuSwatchOptions { Columns = 6 });
            p.AddNote("A colour here changes the chosen pattern.");
        }

        private ModWindow Open080(ModPlayer p)
        {
            var items = Enumerable.Range(0, Cells080).Select(i => new MenuListItem("p" + i)).ToList();
            var tabs = new List<ModWindowTab>
            {
                new ModWindowTab("Patterns", page =>
                {
                    page.AddIconGrid(items, _ => { }, new MenuIconGridOptions { MostColumns = 8, RestText = "Pick a pattern" });
                    page.AddSide(new MenuSideOptions { Label = "Its colours", Name = "Stripes" }, Panel080);
                }),
                new ModWindowTab("Other", page => page.AddButton("Elsewhere", () => { })),
            };
            return ModUI.OpenWindow(this, p, "ST Pattern", tabs, null,
                new ModWindowOptions { Size = ModWindowSize.ExtraWide, FreeBottom = 0.2f, FocusLine = true });
        }

        private static bool Beside080(ModPlayer p)
        {
            var go = KitProbe.Selected(p);
            for (var t = go ? go.transform : null; t; t = t.parent)
                if (t.name.StartsWith("Kit side panel", StringComparison.Ordinal)) return true;
            return false;
        }

        private static string On080(ModPlayer p) =>
            KitProbe.Rows(p).FirstOrDefault(r => r.Focused)?.Label ?? (KitProbe.Selected(p) ? KitProbe.Selected(p).name : "nothing");

        // Right from each cell into the panel, and left back to the same one.
        private IEnumerator Cross080(ModPlayer p, string when, params string[] cells)
        {
            foreach (var cell in cells)
            {
                KitProbe.Focus(p, cell);
                yield return Frames(4);
                yield return IgKey(KeyCode.RightArrow);
                bool beside = Beside080(p);
                var there = On080(p);
                yield return IgKey(KeyCode.LeftArrow);
                // From a line of swatches, left goes along the line first.
                for (int i = 0; i < 6 && Beside080(p); i++) yield return IgKey(KeyCode.LeftArrow);
                Check($"0.8.0 pattern{when}: right from {cell} goes into the panel and left goes back to it", beside && !Beside080(p) && On080(p) == cell,
                    $"right: {(beside ? "panel" : "not the panel")} '{there}', back on '{On080(p)}'");
            }
        }

        // Each pictured row of the window lies over the free strip.
        private static string Strip080(ModPlayer p)
        {
            var frame = (KitProbe.Frame(p) ?? "").Split(' ');
            if (frame.Length != 4 || !float.TryParse(frame[1], out float bottom)) return "no frame";
            return bottom >= Screen.height * 0.2f - 2f ? "" : $"the window reaches {bottom:0} of {Screen.height}";
        }

        private IEnumerator Pattern080(ModPlayer me)
        {
            var w = Open080(me);
            yield return Wait(1f);
            var list = KitProbe.List(me);
            Check("0.8.0 pattern: eight columns beside the panel", w.Active && list != null && list.Columns == 8, list?.ToString() ?? "no grid");
            Check("0.8.0 pattern: the panel's rows are there, without a row that opens them",
                KitProbe.CustomBlock(me, "cols") && !KitProbe.Labels(me).Contains("Its colours"), string.Join(", ", KitProbe.Labels(me).Take(12)));
            var strip = Strip080(me);
            Check("0.8.0 pattern: the bottom fifth stays free", strip.Length == 0, strip);
            yield return Shot("080-pattern-whole");

            yield return Cross080(me, "", "p7", "p15", "p23", "p31");
            w.Refresh();
            yield return Frames(5);
            yield return Cross080(me, ", after a rebuild", "p15");
            yield return Cross080(me, ", after the grid scrolled", "p95");

            KitProbe.Focus(me, "p7");
            yield return Frames(4);
            yield return IgKey(KeyCode.RightArrow);
            yield return IgKey(KeyCode.DownArrow);
            var used = KitProbe.Selected(me);
            yield return IgKey(KeyCode.LeftArrow);
            for (int i = 0; i < 6 && Beside080(me); i++) yield return IgKey(KeyCode.LeftArrow);
            KitProbe.Focus(me, "p15");
            yield return Frames(4);
            yield return IgKey(KeyCode.RightArrow);
            Check("0.8.0 pattern: right goes to the panel's control used last", used && KitProbe.Selected(me) == used,
                $"on '{On080(me)}', used {(used ? used.name : "nothing")}");
            yield return Shot("080-pattern-panel");

            KitProbe.SwitchTab(me, 1);
            yield return Frames(5);
            Check("0.8.0 pattern: the other tab from the panel has no panel", !Beside080(me) && On080(me) == "Elsewhere" && !KitProbe.CustomBlock(me, "cols"), On080(me));
            yield return Shot("080-pattern-other-tab");
            w.Close();
            yield return Frames(3);

            // Two players, then four: the panel is a page of its own, opened from a row above the grid.
            foreach (int count in new[] { 2, 4 })
            {
                bool joined = true;
                while (LocalPcs().Count < count && joined)
                {
                    var r = new Outcome();
                    yield return JoinLocalPlayer(r);
                    joined = r.Ok;
                }
                if (!joined) { Check($"0.8.0 pattern split: {count} local players join ({LocalPcs().Count})", false); break; }
                var split = Open080(me);
                yield return Wait(1f);
                string view = count + " players";
                Check($"0.8.0 pattern, {view}: a row above the grid opens the colours",
                    KitProbe.Labels(me).Contains("Its colours") && !KitProbe.CustomBlock(me, "cols"), string.Join(", ", KitProbe.Labels(me).Take(6)));
                strip = Strip080(me);
                Info($"0.8.0 pattern, {view}: {(strip.Length == 0 ? "the window stays over the bottom fifth of the screen" : strip)}");
                yield return Shot("080-pattern-split-" + count);
                KitProbe.Focus(me, "p9");
                yield return Frames(4);
                KitProbe.Press(me, "Its colours");
                yield return Frames(5);
                Check($"0.8.0 pattern, {view}: the row opens the panel's rows", KitProbe.Depth(me) == 2 && KitProbe.CustomBlock(me, "cols"), "depth " + KitProbe.Depth(me));
                yield return Shot("080-pattern-split-" + count + "-page");
                KitProbe.Back(me);
                yield return Frames(5);
                Check($"0.8.0 pattern, {view}: Back returns to the same cell", KitProbe.Depth(me) == 1 && On080(me) == "p9", "on " + On080(me));
                split.Close();
                yield return Frames(3);
            }
            yield return DropJoinedPlayers();
        }

        private static int Count080(string probe, string what) =>
            probe != null && Regex.Match(probe, what + " (\\d+)") is Match m && m.Success ? int.Parse(m.Groups[1].Value) : -1;

        private static RectTransform Hints080() =>
            UnityEngine.Object.FindObjectsOfType<RectTransform>().FirstOrDefault(r => r.name.StartsWith("ModHints P1", StringComparison.Ordinal));

        private static Rect World080(RectTransform r)
        {
            Vector3 a = r.TransformPoint(new Vector3(r.rect.xMin, r.rect.yMin)), b = r.TransformPoint(new Vector3(r.rect.xMax, r.rect.yMax));
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }

        // Every picture, key square and text that shows lies on one of the dark plates.
        private static string Outside080()
        {
            var root = Hints080();
            if (!root) return "no hint line";
            var parts = Enumerable.Range(0, root.childCount).Select(i => (RectTransform)root.GetChild(i)).Where(r => r.gameObject.activeSelf).ToList();
            var plates = parts.Where(r => r.name == "Back").Select(World080).ToList();
            var outside = parts.Where(r => r.name == "Picture" || r.name == "Cap" || r.name == "Hint").Where(r =>
            {
                var w = World080(r);
                return !plates.Any(p => w.xMin >= p.xMin - 1f && w.yMin >= p.yMin - 1f && w.xMax <= p.xMax + 1f && w.yMax <= p.yMax + 1f);
            }).Select(r => r.name + " " + World080(r)).ToArray();
            return plates.Count == 0 ? "no plate" : string.Join("; ", outside);
        }

        private IEnumerator HintKeys080(ModPlayer me)
        {
            var hints = new[]
            {
                new ModHint(ModFlyButton.Use, "Paint"), new ModHint(KeyCode.Z, "Undo"), new ModHint(KeyCode.C, "Copy"),
                new ModHint(KeyCode.Keypad1, "Top view"), new ModHint(KeyCode.Q, ""), new ModHint(KeyCode.E, "Turn"),
                new ModHint(KeyCode.R, ModFlyButton.Extra2, "Rotate"),
            };
            try
            {
                KitProbe.ForcePad(false);
                ModHints.Set(this, me, "0.8.0 keys", hints, false);
                yield return Frames(3);
                yield return WaitFor(() => (KitProbe.FlyHints(me) ?? "").Contains("words False"), 8f);
                yield return Wait(1.5f);   // a key square gives way to the game's picture once that's loaded
                var said = KitProbe.FlyHints(me);
                Check("0.8.0 hints: seven keys show as pictures or squares, no words", said != null && said.Contains("words False")
                    && Count080(said, "pictures") + Count080(said, "caps") == 7 && Count080(said, "caps") >= 1, said ?? "(no line)");
                var outside = Outside080();
                Check("0.8.0 hints: every piece is on a plate", outside.Length == 0, outside);
                yield return Shot("080-hints-keys");

                KitProbe.ForcePad(true);
                yield return Frames(5);
                said = KitProbe.FlyHints(me);
                Check("0.8.0 hints: on a pad the keys without a pad button are gone", said != null && said.Contains("words False")
                    && Count080(said, "pictures") == 2 && Count080(said, "caps") == 0, said ?? "(no line)");
                yield return Shot("080-hints-pad");

                ModHints.Set(this, me, "", new[] { new ModHint(KeyCode.Z, "Undo"), new ModHint(KeyCode.C, "Copy") }, false);
                yield return Frames(5);
                said = KitProbe.FlyHints(me);
                Check("0.8.0 hints: a line of keys alone leaves no plate on a pad", Count080(said, "rows") == 0, said ?? "(no line)");
                KitProbe.ForcePad(false);
                yield return Frames(5);
                said = KitProbe.FlyHints(me);
                Check("0.8.0 hints: and is back on the keyboard", Count080(said, "rows") == 1, said ?? "(no line)");
            }
            finally
            {
                ModHints.Clear(this, me);
                KitProbe.ForcePad(null);
            }
        }

        private IEnumerator Shaders080()
        {
            const string Name = "CwanSelfTest/Flat";
            L.LogInfo($"{Prefix}0.8.0 shaders: Unity {Application.unityVersion}, {SystemInfo.graphicsDeviceName}");
            var first = ModAssets.LoadShader(this, Name);
            Check("0.8.0 shaders: Flat loads, and is the same object on a second call", first && ReferenceEquals(first, ModAssets.LoadShader(this, Name)));
            var compute = ModAssets.LoadComputeShader(this, "CwanFill");
            Check("0.8.0 shaders: the compute shader loads", compute);
            if (!first || !compute) yield break;

            var log = new LogCapture(true);
            try
            {
                var none = ModAssets.LoadShader(this, "CwanSelfTest/NoSuch");
                var again = ModAssets.LoadShader(this, "CwanSelfTest/NoSuch");
                var said = log.Lines.Where(l => l.Contains("CwanSelfTest/NoSuch")).ToArray();
                Check("0.8.0 shaders: a wrong name gives null and one log line for two calls", !none && !again && said.Length == 1, string.Join(" | ", said));
            }
            finally { log.Dispose(); }

            var result = new Outcome();
            yield return ReloadWorld(result);
            Check("0.8.0 shaders: the world loads again", result.Ok);
            yield return SkipDialogs();
            var after = ModAssets.LoadShader(this, Name);
            Check("0.8.0 shaders: after a world reload the same shader is still there", first && ReferenceEquals(first, after));
            if (!first) yield break;

            var asked = new Color(0.2f, 0.6f, 0.8f, 1f);
            var material = new Material(first);
            material.SetColor("_Color", asked);
            var target = RenderTexture.GetTemporary(16, 16, 0, RenderTextureFormat.ARGB32);
            var read = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            var before = RenderTexture.active;
            try
            {
                Graphics.Blit(Texture2D.whiteTexture, target, material);
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0f, 0f, 16f, 16f), 0, 0);
                var got = read.GetPixel(8, 8);
                Check("0.8.0 shaders: a quad drawn with it has the asked colour",
                    Mathf.Abs(got.r - asked.r) < 0.02f && Mathf.Abs(got.g - asked.g) < 0.02f && Mathf.Abs(got.b - asked.b) < 0.02f, $"{got}, asked {asked}");
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(material);
                UnityEngine.Object.Destroy(read);
            }

            var same = ModAssets.LoadComputeShader(this, "CwanFill");
            var buffer = new ComputeBuffer(64, 4);
            try
            {
                int kernel = same.FindKernel("Fill");
                same.SetBuffer(kernel, "Result", buffer);
                same.Dispatch(kernel, 4, 1, 1);
                var values = StGame.ReadInts(buffer, 64);
                int wrong = Enumerable.Range(0, 64).Count(i => values[i] != i * 3 + 1);
                Check("0.8.0 shaders: the compute shader fills its buffer", wrong == 0, $"{wrong} of 64 wrong, the last {values[63]}");
            }
            finally { buffer.Release(); }
        }

        // Which types a world setting takes: only logged, it settles what the doc comments may say.
        private void ConfigTypes080()
        {
            var file = WorldConfig.For(this);
            Takes080("Vector3", () => file.Bind("0.8.0 types", "vector", new Vector3(1f, 2f, 3f), "").Value.ToString());
            Takes080("Color", () => file.Bind("0.8.0 types", "colour", Color.red, "").Value.ToString());
        }

        private static void Takes080(string type, Func<string> bind)
        {
            string said;
            try { said = "works, value " + bind(); }
            catch (Exception e) { said = "throws " + e.GetType().Name + ": " + e.Message; }
            Check("0.8.0 world setting of " + type + " (logged: " + said + ")", true);
        }
    }
}
