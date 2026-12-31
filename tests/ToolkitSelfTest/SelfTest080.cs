// 0.8.0 (--only 0.8.0): key squares in the hint line, shaders from the DLL, and what a world setting takes. The short
// click has no game check: fed presses last whole frames.
using System;
using System.Collections;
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
            ConfigTypes080();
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
