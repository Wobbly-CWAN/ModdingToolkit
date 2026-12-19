using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The console's IMGUI drawing: a dark panel over the top of the screen, the log (wrapped, coloured by level, scrollable,
    /// selectable with the mouse), and the input line with history. Wrapping and hit-testing use the font's own glyph advances,
    /// so they match what IMGUI draws with any font. Called from <see cref="ConsoleBehaviour"/>'s OnGUI only.
    /// </summary>
    internal sealed class ConsoleWindow
    {
        private const string InputName = "toolkit_console_input";
        private const float HeightShare = 0.45f;
        private const int HistoryMax = 100;
        private static readonly string[] MonoFonts = { "Consolas", "Cascadia Mono", "DejaVu Sans Mono", "Liberation Mono", "Noto Sans Mono", "Lucida Console", "Courier New" };
        private static readonly int[] NoBreaks = new int[0];
        private static readonly Color Back = new Color(0.04f, 0.045f, 0.06f, 0.9f);
        private static readonly Color Selection = new Color(0.25f, 0.45f, 0.85f, 0.55f);

        private struct Pos { internal long Seq; internal int Ch; }
        private struct Row { internal int Line; internal long Seq; internal int Start, End; }

        private Font font;
        private bool fontTried;
        private int fontPx;
        private float rowH, pad, scale;
        private GUIStyle text, field, button, hint;
        private readonly Dictionary<char, float> adv = new Dictionary<char, float>();
        private float advFallback;

        private readonly List<Row> rows = new List<Row>();
        private int rowsVersion = -1, rowsFont;
        private float rowsWidth = -1f;

        private float scroll, viewH;
        private bool stick = true;
        private bool hasSel;
        private Pos anchor, caret;
        private float copiedUntil;

        private string input = "";
        private readonly List<string> history = new List<string>();
        private int histPos = -1;
        private string draft = "";
        private bool caretToEnd;
        private int ourId;

        /// <summary>
        /// For the self-test: the focused control at the last Layout and Repaint passes ("toolkit_console_input", or "other:"
        /// and the id). Key events are handled in a pass laid out like Layout, so both must name the input line, with one id.
        /// </summary>
        internal static string FocusAtLayout = "", FocusAtRepaint = "";

        /// <summary>The console key has been up since the window opened: until then a held key's repeats don't close it.</summary>
        internal bool KeyReleased;

        internal void OnOpen() { caretToEnd = true; stick = true; histPos = -1; FocusAtLayout = FocusAtRepaint = ""; KeyReleased = false; }

        /// <summary>On close: drop IMGUI's keyboard focus if the input line still has it, so the next open starts clean.</summary>
        internal void DropFocus()
        {
            if (ourId != 0 && GUIUtility.keyboardControl == ourId) GUIUtility.keyboardControl = 0;
            ourId = 0;
        }

        /// <summary>Draws the window and handles its keys. Returns false when Esc, the console key or the X asked to close it.</summary>
        internal bool Draw()
        {
            var e = Event.current;
            EnsureStyles();
            if (e.type == EventType.KeyDown && !Keys(e)) return false;

            float w = Screen.width, h = Mathf.Round(Screen.height * HeightShare);
            var panel = new Rect(0, 0, w, h);
            var oldColor = GUI.color;
            if (e.type == EventType.Repaint)
            {
                GUI.color = Back;
                GUI.DrawTexture(panel, Texture2D.whiteTexture);
                GUI.color = new Color(0.35f, 0.4f, 0.5f, 0.9f);
                GUI.DrawTexture(new Rect(0, h - Mathf.Max(1f, scale), w, Mathf.Max(1f, scale)), Texture2D.whiteTexture);
                GUI.color = oldColor;
            }

            // Header: hints and three buttons (Copy, Clear, a small X that closes).
            float bh = rowH + pad;
            var copyC = new GUIContent("Copy");
            var clearC = new GUIContent("Clear");
            var closeC = new GUIContent("X", "Close");
            float copyW = button.CalcSize(copyC).x + pad * 2, clearW = button.CalcSize(clearC).x + pad * 2;
            var closeR = new Rect(w - pad - bh, pad, bh, bh);
            var clearR = new Rect(closeR.x - pad * 2 - clearW, pad, clearW, bh);
            var copyR = new Rect(clearR.x - pad - copyW, pad, copyW, bh);
            string tip = Time.realtimeSinceStartup < copiedUntil ? "Copied to the clipboard."
                : $"Enter runs, Up/Down: history, drag to select, Ctrl+C or right-click copies, {ConsoleFeature.KeyName} or Esc closes. Try help or config.";
            GUI.Label(new Rect(pad, pad + (bh - rowH) / 2f, copyR.x - pad * 2, rowH), "Console   " + tip, hint);
            if (GUI.Button(copyR, copyC, button)) Copy(hasSel ? Selected() : All());
            if (GUI.Button(clearR, clearC, button)) { ConsoleLog.Clear(); hasSel = false; }
            bool closeAsked = GUI.Button(closeR, closeC, button);

            float inputH = rowH + pad * 2;
            var inputR = new Rect(pad, h - pad - inputH, w - pad * 2, inputH);
            float top = pad * 2 + bh;
            var outR = new Rect(pad, top, w - pad * 2, Mathf.Max(rowH, inputR.y - pad - top));
            Output(e, outR);
            InputLine(e, inputR);

            // Clicks and the wheel on the panel stop here, so nothing under it reacts.
            if ((e.type == EventType.MouseDown || e.type == EventType.MouseUp || e.type == EventType.MouseDrag || e.type == EventType.ScrollWheel)
                && panel.Contains(e.mousePosition)) e.Use();
            return !closeAsked;
        }

        // ---- keys (before the text field sees them) ----

        private bool Keys(Event e)
        {
            var k = e.keyCode;
            if (k == KeyCode.Escape) { e.Use(); return false; }
            if (ConsoleFeature.IsKey(e)) { e.Use(); return !KeyReleased; }
            if (k == KeyCode.Return || k == KeyCode.KeypadEnter)
            {
                var line = input;
                input = ""; histPos = -1; caretToEnd = true;
                e.Use();
                Submit(line);
            }
            else if (k == KeyCode.UpArrow) { Browse(-1); e.Use(); }
            else if (k == KeyCode.DownArrow) { Browse(1); e.Use(); }
            else if (k == KeyCode.PageUp) { ScrollBy(-PageHeight()); e.Use(); }
            else if (k == KeyCode.PageDown) { ScrollBy(PageHeight()); e.Use(); }
            else if (k == KeyCode.Tab) e.Use();   // IMGUI would move the focus away from the input line
            else if (k == KeyCode.C && (e.control || e.command) && hasSel && Compare(anchor, caret) != 0) { Copy(Selected()); e.Use(); }
            else if (k == KeyCode.None && (e.character == '\t' || e.character == '\n' || e.character == '\r' || e.character == (char)27)) e.Use();
            return true;
        }

        private void Submit(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            line = line.Trim();
            if (history.Count == 0 || history[history.Count - 1] != line) history.Add(line);
            if (history.Count > HistoryMax) history.RemoveAt(0);
            stick = true;
            ConsoleFeature.RunTyped(line);
        }

        private void Browse(int dir)
        {
            if (history.Count == 0) return;
            if (dir < 0)
            {
                if (histPos < 0) { draft = input; histPos = history.Count - 1; }
                else if (histPos > 0) histPos--;
                input = history[histPos];
            }
            else
            {
                if (histPos < 0) return;
                histPos++;
                if (histPos >= history.Count) { histPos = -1; input = draft; }
                else input = history[histPos];
            }
            caretToEnd = true;
        }

        // ---- output ----

        private void Output(Event e, Rect r)
        {
            float barW = Mathf.Round(14f * scale);
            var textR = new Rect(r.x, r.y, r.width - barW - pad, r.height);
            var barR = new Rect(r.xMax - barW, r.y, barW, r.height);
            Layout(textR.width);
            viewH = textR.height;
            float total = rows.Count * rowH, max = Mathf.Max(0f, total - textR.height);
            if (stick) scroll = max;
            scroll = Mathf.Clamp(scroll, 0f, max);

            if (e.type == EventType.ScrollWheel && r.Contains(e.mousePosition)) { ScrollBy(e.delta.y * rowH); e.Use(); }

            int id = GUIUtility.GetControlID(FocusType.Passive);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (!textR.Contains(e.mousePosition)) break;
                    if (e.button == 0)
                    {
                        var p = Hit(e.mousePosition, textR);
                        if (e.clickCount >= 2) { anchor = new Pos { Seq = p.Seq, Ch = 0 }; caret = new Pos { Seq = p.Seq, Ch = LineLength(p.Seq) }; }
                        else if (e.shift && hasSel) caret = p;
                        else anchor = caret = p;
                        hasSel = true;
                        GUIUtility.hotControl = id;
                    }
                    else if (e.button == 1 && hasSel) Copy(Selected());
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    if (e.mousePosition.y < textR.y) ScrollBy(-rowH);
                    else if (e.mousePosition.y > textR.yMax) ScrollBy(rowH);
                    caret = Hit(new Vector2(e.mousePosition.x, Mathf.Clamp(e.mousePosition.y, textR.y, textR.yMax - 1f)), textR);
                    e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id) break;
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
            }

            if (e.type == EventType.Repaint) DrawRows(textR);

            float size = Mathf.Min(textR.height, Mathf.Max(total, textR.height));
            float moved = GUI.VerticalScrollbar(barR, scroll, size, 0f, Mathf.Max(total, textR.height));
            if (Mathf.Abs(moved - scroll) > 0.01f) { scroll = moved; stick = scroll >= max - 1f; }
        }

        private void DrawRows(Rect textR)
        {
            var lines = ConsoleLog.Lines;
            if (rows.Count == 0) return;
            Order(out var a, out var b);
            GUI.BeginClip(textR);   // not BeginGroup: that takes a control id, and this runs on Repaint only (ids must match every pass)
            try
            {
                int first = Mathf.Max(0, (int)(scroll / rowH));
                int last = Mathf.Min(rows.Count - 1, (int)((scroll + textR.height) / rowH) + 1);
                var old = GUI.color;
                for (int i = first; i <= last; i++)
                {
                    var row = rows[i];
                    var line = lines[row.Line];
                    float y = i * rowH - scroll;
                    if (hasSel && row.Seq >= a.Seq && row.Seq <= b.Seq)
                    {
                        int from = row.Seq == a.Seq ? Math.Max(a.Ch, row.Start) : row.Start;
                        int to = row.Seq == b.Seq ? Math.Min(b.Ch, row.End) : row.End;
                        bool pastEnd = row.End == line.Text.Length && row.Seq < b.Seq;
                        if (to > from || (to == from && pastEnd && from >= row.Start))
                        {
                            float x0 = Width(line.Text, row.Start, from), x1 = x0 + Width(line.Text, from, to) + (pastEnd ? advFallback * 0.5f : 0f);
                            GUI.color = Selection;
                            GUI.DrawTexture(new Rect(x0, y, x1 - x0, rowH), Texture2D.whiteTexture);
                            GUI.color = old;
                        }
                    }
                    if (row.End <= row.Start) continue;
                    text.normal.textColor = Colour(line.Kind);
                    GUI.Label(new Rect(0, y, textR.width + advFallback * 4, rowH), line.Text.Substring(row.Start, row.End - row.Start), text);
                }
            }
            finally { GUI.EndClip(); }
        }

        private void Layout(float width)
        {
            var lines = ConsoleLog.Lines;
            if (rowsVersion == ConsoleLog.Version && rowsFont == fontPx && Mathf.Abs(rowsWidth - width) < 0.5f) return;
            // Lines dropped off the top while the user looks at older ones: keep the view on the same text.
            long first = lines.Count > 0 ? lines[0].Seq : long.MaxValue;
            if (!stick)
            {
                int gone = 0;
                foreach (var r in rows) { if (r.Seq < first) gone++; else break; }
                scroll = Mathf.Max(0f, scroll - gone * rowH);
            }
            rows.Clear();
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                if (l.Breaks == null || l.WrapFont != fontPx || Mathf.Abs(l.WrapWidth - width) >= 0.5f)
                {
                    l.Breaks = Wrap(l.Text, width);
                    l.WrapWidth = width; l.WrapFont = fontPx;
                }
                int start = 0;
                for (int b = 0; b <= l.Breaks.Length; b++)
                {
                    int end = b < l.Breaks.Length ? l.Breaks[b] : l.Text.Length;
                    rows.Add(new Row { Line = i, Seq = l.Seq, Start = start, End = end });
                    start = end;
                }
            }
            rowsVersion = ConsoleLog.Version; rowsWidth = width; rowsFont = fontPx;
        }

        /// <summary>Where each wrapped row after the first starts: at the last space that fits, else mid-word.</summary>
        private int[] Wrap(string s, float width)
        {
            if (string.IsNullOrEmpty(s)) return NoBreaks;
            List<int> breaks = null;
            float x = 0f;
            int rowStart = 0, lastSpace = -1;
            for (int i = 0; i < s.Length; i++)
            {
                float a = Adv(s[i]);
                if (x + a > width && i > rowStart)
                {
                    int at = lastSpace > rowStart ? lastSpace + 1 : i;
                    (breaks ?? (breaks = new List<int>())).Add(at);
                    rowStart = at; lastSpace = -1;
                    x = Width(s, at, i);
                }
                if (s[i] == ' ') lastSpace = i;
                x += a;
            }
            return breaks == null ? NoBreaks : breaks.ToArray();
        }

        private Pos Hit(Vector2 m, Rect textR)
        {
            if (rows.Count == 0) return default;
            int i = Mathf.FloorToInt((m.y - textR.y + scroll) / rowH);
            if (i < 0) return new Pos { Seq = rows[0].Seq, Ch = 0 };
            if (i >= rows.Count) { var last = rows[rows.Count - 1]; return new Pos { Seq = last.Seq, Ch = last.End }; }
            var r = rows[i];
            var s = ConsoleLog.Lines[r.Line].Text;
            float x = m.x - textR.x, acc = 0f;
            int ch = r.Start;
            for (; ch < r.End; ch++)
            {
                float a = Adv(s[ch]);
                if (acc + a * 0.5f > x) break;
                acc += a;
            }
            return new Pos { Seq = r.Seq, Ch = ch };
        }

        private void ScrollBy(float d)
        {
            float max = Mathf.Max(0f, rows.Count * rowH - viewH);
            scroll = Mathf.Clamp(scroll + d, 0f, max);
            stick = scroll >= max - 1f;
        }

        private float PageHeight() => Mathf.Max(rowH, viewH - rowH);

        // ---- selection and copy ----

        private static int Compare(Pos x, Pos y) => x.Seq != y.Seq ? x.Seq.CompareTo(y.Seq) : x.Ch.CompareTo(y.Ch);

        private void Order(out Pos a, out Pos b)
        {
            if (Compare(anchor, caret) <= 0) { a = anchor; b = caret; } else { a = caret; b = anchor; }
        }

        private static int LineLength(long seq)
        {
            var lines = ConsoleLog.Lines;
            if (lines.Count == 0) return 0;
            long i = seq - lines[0].Seq;
            return i >= 0 && i < lines.Count ? lines[(int)i].Text.Length : 0;
        }

        private string Selected()
        {
            var lines = ConsoleLog.Lines;
            if (!hasSel || lines.Count == 0) return "";
            Order(out var a, out var b);
            long first = lines[0].Seq;
            if (b.Seq < first) return "";
            if (a.Seq < first) a = new Pos { Seq = first, Ch = 0 };
            int ia = (int)(a.Seq - first), ib = (int)Math.Min(b.Seq - first, lines.Count - 1);
            var sb = new StringBuilder();
            for (int i = ia; i <= ib; i++)
            {
                var t = lines[i].Text;
                int s0 = i == ia ? Mathf.Clamp(a.Ch, 0, t.Length) : 0;
                int s1 = i == ib && b.Seq - first == ib ? Mathf.Clamp(b.Ch, s0, t.Length) : t.Length;
                sb.Append(t, s0, s1 - s0);
                if (i < ib) sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string All()
        {
            var sb = new StringBuilder();
            foreach (var l in ConsoleLog.Lines) sb.Append(l.Text).Append('\n');
            return sb.ToString();
        }

        private void Copy(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            GUIUtility.systemCopyBuffer = s;
            copiedUntil = Time.realtimeSinceStartup + 1.5f;
        }

        // ---- input line ----

        private void InputLine(Event e, Rect r)
        {
            float promptW = Width("> ", 0, 2);
            text.normal.textColor = Colour(ConsoleLog.Kind.Input);
            GUI.Label(new Rect(r.x, r.y + (r.height - rowH) / 2f, promptW, rowH), ">", text);
            var fr = new Rect(r.x + promptW, r.y, r.width - promptW, r.height);
            if (e.type == EventType.MouseDown && fr.Contains(e.mousePosition)) hasSel = false;
            GUI.SetNextControlName(InputName);
            input = GUI.TextField(fr, input ?? "", field);
            // The input line always has the keys while the window is open: nothing else in it takes typing (copy is Ctrl+C in
            // Keys, selecting the log is a mouse drag). It's focused again whenever it lost the focus, at Layout, which comes
            // before the frame's key events. That needs every pass to give the field the same control id: up to 0.4.4 the log
            // took one more id on Repaint only (BeginGroup), so focusing there picked an id no key event used, and typing
            // needed a click.
            bool ours = GUI.GetNameOfFocusedControl() == InputName;
            if (ours && e.type == EventType.Repaint) ourId = GUIUtility.keyboardControl;
            string seen = (ours ? InputName : "other") + ":" + GUIUtility.keyboardControl;
            if (e.type == EventType.Layout) FocusAtLayout = seen;
            else if (e.type == EventType.Repaint) FocusAtRepaint = seen;
            if (!ours && GUIUtility.hotControl == 0 && e.type == EventType.Layout)
            {
                GUI.FocusControl(InputName);
                caretToEnd = true;
            }
            else if (caretToEnd && ours)
            {
                if (GUIUtility.GetStateObject(GameTypes.Of(typeof(TextEditor)), GUIUtility.keyboardControl) is TextEditor te)
                {
                    te.text = input;
                    te.MoveTextEnd();
                }
                caretToEnd = false;
            }
        }

        // ---- font and styles ----

        private void EnsureStyles()
        {
            scale = Mathf.Max(0.5f, Screen.height / 1080f);
            int px = Mathf.Max(9, Mathf.RoundToInt(15f * scale));
            if (text != null && px == fontPx) return;
            fontPx = px;
            adv.Clear();
            if (!fontTried) { fontTried = true; font = GameAssets.Keep(LoadMono()); }
            var f = font != null ? font : GUI.skin.font;
            pad = Mathf.Max(2f, Mathf.Round(6f * scale));
            var zero = new RectOffset(0, 0, 0, 0);
            text = new GUIStyle(GUI.skin.label)
            {
                font = f, fontSize = px, richText = false, wordWrap = false, clipping = TextClipping.Clip,
                alignment = TextAnchor.UpperLeft, padding = zero, margin = new RectOffset(0, 0, 0, 0), border = new RectOffset(0, 0, 0, 0),
            };
            text.normal.textColor = Color.white;
            rowH = Mathf.Max(px + 2f, Mathf.Ceil(text.lineHeight));
            int p = (int)pad;
            field = new GUIStyle(GUI.skin.textField) { font = f, fontSize = px, richText = false, wordWrap = false, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(p, p, p / 2, p / 2) };
            field.normal.textColor = field.focused.textColor = field.hover.textColor = Color.white;
            button = new GUIStyle(GUI.skin.button) { font = f, fontSize = Mathf.Max(9, px - 1), richText = false, padding = new RectOffset(p, p, p / 2, p / 2) };
            hint = new GUIStyle(text) { fontSize = Mathf.Max(9, px - 2) };
            hint.normal.textColor = new Color(0.6f, 0.65f, 0.72f);
            advFallback = Mathf.Max(1f, text.CalcSize(new GUIContent("M")).x);
        }

        private static Font LoadMono()
        {
            try
            {
                var installed = new HashSet<string>(Font.GetOSInstalledFontNames() ?? new string[0], StringComparer.OrdinalIgnoreCase);
                var names = new List<string>();
                foreach (var n in MonoFonts) if (installed.Contains(n)) names.Add(n);
                if (names.Count == 0)
                {
                    ModdingToolkitPlugin.LogSource?.LogInfo("Console: none of " + string.Join(", ", MonoFonts) + " is installed; using Unity's default font");
                    return null;
                }
                var f = Font.CreateDynamicFontFromOSFont(names.ToArray(), 16);
                if (f == null) return null;
                f.hideFlags = HideFlags.HideAndDontSave;   // survives scene changes and asset unloads
                ModdingToolkitPlugin.LogSource?.LogInfo("Console font: " + names[0]);
                return f;
            }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogWarning("Console: could not load a monospace font: " + e.Message);
                return null;
            }
        }

        private float Adv(char c)
        {
            if (adv.TryGetValue(c, out var a)) return a;
            a = advFallback;
            var f = text.font;
            if (f != null)
            {
                f.RequestCharactersInTexture(c.ToString(), fontPx, FontStyle.Normal);
                if (f.GetCharacterInfo(c, out var ci, fontPx, FontStyle.Normal) && ci.advance > 0) a = ci.advance;
            }
            adv[c] = a;
            return a;
        }

        private float Width(string s, int from, int to)
        {
            float x = 0f;
            for (int i = from; i < to && i < s.Length; i++) x += Adv(s[i]);
            return x;
        }

        private static Color Colour(ConsoleLog.Kind k)
        {
            switch (k)
            {
                case ConsoleLog.Kind.Warning: return new Color(1f, 0.83f, 0.4f);
                case ConsoleLog.Kind.Error: return new Color(1f, 0.5f, 0.45f);
                case ConsoleLog.Kind.Input: return new Color(0.55f, 0.85f, 1f);
                default: return new Color(0.86f, 0.87f, 0.88f);
            }
        }
    }
}
