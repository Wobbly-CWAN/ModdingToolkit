using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Hotkeys, the 4 Hz refresh of the cached text, and the IMGUI drawing. Nothing here may throw into the game's frame.</summary>
    internal sealed partial class DebugBehaviour : MonoBehaviour
    {
        private sealed class Block
        {
            internal string Text = "";
            internal int Version;
            internal int SizedVersion = -1;
            internal Vector2 Size;
        }

        private sealed class Slot
        {
            internal object Controller;
            internal Camera Cam;
            internal readonly Block Panel = new Block();
        }

        private const float Refresh = 0.25f;

        private readonly Block header = new Block();
        private readonly List<Slot> slots = new List<Slot>();
        private float nextRefresh;
        private bool wasPressed, usedChord;
        private GUIStyle style;
        private int drawErrors, updateErrors;
        private bool wasVisible;

        private void Update()
        {
            try
            {
                HotKeys();
                if (!DebugFeature.Visible) { wasVisible = false; return; }
                if (!wasVisible) { wasVisible = true; nextRefresh = 0f; }
                if (Time.unscaledTime < nextRefresh) return;
                nextRefresh = Time.unscaledTime + Refresh;
                Rebuild();
            }
            catch (Exception e)
            {
                if (updateErrors++ < 3) ModdingToolkitPlugin.LogSource?.LogWarning("Debug screen refresh failed: " + e);
            }
        }

        private void HotKeys()
        {
            if (ConsoleFeature.InputCaptured) { wasPressed = false; return; }
            var shortcut = DebugFeature.Toggle.Value;
            bool pressed = shortcut.IsPressed();
            if (pressed && !wasPressed) usedChord = false;
            if (pressed && Input.GetKeyDown(KeyCode.C))
            {
                usedChord = true;
                CopyTp();
            }
            if (pressed && Input.GetKeyDown(KeyCode.P))
            {
                usedChord = true;
                DebugFeature.Page = DebugFeature.Page == DebugPage.Pipelines ? DebugPage.Main : DebugPage.Pipelines;
                DebugFeature.Visible = true;
                nextRefresh = 0f;
            }
            // Toggle on release, so F3+C does not flip the screen (like Minecraft).
            if (!pressed && wasPressed && !usedChord) DebugFeature.Visible = !DebugFeature.Visible;
            wasPressed = pressed;
        }

        private static void CopyTp()
        {
            string line = DebugInfo.Safe("tp-line", () => DebugInfo.TpLine(DebugInfo.FirstController()));
            if (line == null) { Debug.Log("F3+C: no player to copy"); return; }
            GUIUtility.systemCopyBuffer = line;
            Debug.Log("F3+C copied: " + line);
        }

        private void Rebuild()
        {
            var sections = DebugFeature.SnapshotSections();

            var lines = DebugInfo.HeaderLines();
            if (DebugFeature.Page == DebugPage.Pipelines)
            {
                lines.AddRange(PipelinePage.Lines());
                slots.Clear();
                Set(header, lines);
                return;
            }
            foreach (var s in sections)
            {
                if (s.Lines == null) continue;
                lines.Add("-- " + s.Title + " --");
                lines.AddRange(DebugFeature.Run(s, null));
            }
            Set(header, lines);

            var controllers = SafeControllers();
            while (slots.Count > controllers.Count) slots.RemoveAt(slots.Count - 1);
            for (int i = 0; i < controllers.Count; i++)
            {
                if (i >= slots.Count) slots.Add(new Slot());
                var slot = slots[i];
                slot.Controller = controllers[i];
                slot.Cam = SafeCamera(controllers[i]);
                var mp = Players.For(controllers[i]);
                var pl = DebugInfo.PlayerLines(controllers[i], i, mp);
                if (mp != null)
                    foreach (var s in sections)
                    {
                        if (s.PlayerLines == null) continue;
                        pl.Add("-- " + s.Title + " --");
                        pl.AddRange(DebugFeature.Run(s, mp));
                    }
                Set(slot.Panel, pl);
            }
        }

        private static List<object> SafeControllers()
        {
            try { return DebugInfo.LocalControllers(); }
            catch (Exception) { return new List<object>(); }
        }

        private static Camera SafeCamera(object c)
        {
            try { return DebugInfo.CameraOf(c); } catch (Exception) { return null; }
        }

        private static void Set(Block b, List<string> lines)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++) { if (i > 0) sb.Append('\n'); sb.Append(lines[i]); }
            var text = sb.ToString();
            if (text == b.Text) return;
            b.Text = text; b.Version++;
        }

        private void OnGUI()
        {
            if (!DebugFeature.Visible) return;
            var e = Event.current;
            if (e == null || e.type != EventType.Repaint) return;
            var savedMatrix = GUI.matrix;
            var savedColor = GUI.color;
            try
            {
                if (style == null)
                {
                    style = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = false, wordWrap = false };
                    style.normal.textColor = Color.white;
                }
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(Screen.width / 1920f, Screen.height / 1080f, 1f));
                var first = slots.Count > 0 ? ViewRect(slots[0], 0, slots.Count) : new Rect(0, 0, 1920, 1080);
                DrawBlock(header, new Rect(first.x + 4, first.y + 4, first.width * (DebugFeature.Page == DebugPage.Pipelines ? 1f : 0.5f) - 8, first.height - 8), false);
                for (int i = 0; i < slots.Count; i++)
                {
                    var r = ViewRect(slots[i], i, slots.Count);
                    DrawBlock(slots[i].Panel, new Rect(r.x + 4, r.y + 4, r.width - 8, r.height - 8), true);
                }
            }
            catch (Exception ex)
            {
                if (drawErrors++ < 3) ModdingToolkitPlugin.LogSource?.LogWarning("Debug screen draw failed: " + ex);
            }
            finally
            {
                GUI.matrix = savedMatrix;
                GUI.color = savedColor;
            }
        }

        [HideFromIl2Cpp]
        private void DrawBlock(Block b, Rect area, bool alignRight)
        {
            if (string.IsNullOrEmpty(b.Text)) return;
            if (b.SizedVersion != b.Version)
            {
                b.Size = style.CalcSize(new GUIContent(b.Text));
                b.SizedVersion = b.Version;
            }
            float w = Mathf.Min(b.Size.x + 12f, area.width);
            float h = Mathf.Min(b.Size.y + 8f, area.height);
            float x = alignRight ? area.xMax - w : area.x;
            var box = new Rect(x, area.y, w, h);
            GUI.color = new Color(0, 0, 0, 0.55f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 6, box.y + 4, box.width - 6, box.height - 4), b.Text, style);
        }

        private bool noteLogged;

        // The player's viewport in the 1920x1080 virtual GUI space (y down).
        [HideFromIl2Cpp]
        private Rect ViewRect(Slot slot, int index, int count)
        {
            Rect px;
            var cam = slot.Cam;
            if (cam != null && cam.targetTexture == null) px = cam.pixelRect;
            else
            {
                if (!noteLogged) { noteLogged = true; ModdingToolkitPlugin.LogSource?.LogInfo("Debug screen: no usable gameplay camera rect; panels use an even vertical split"); }
                float h = Screen.height / (float)Mathf.Max(1, count);
                px = new Rect(0, Screen.height - h * (index + 1), Screen.width, h);
            }
            float sx = 1920f / Screen.width, sy = 1080f / Screen.height;
            return new Rect(px.x * sx, (Screen.height - px.yMax) * sy, px.width * sx, px.height * sy);
        }
    }
}
