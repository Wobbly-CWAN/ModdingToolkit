using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BepInEx.Logging;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The console's lines: Unity's log (any thread), BepInEx's log (mods' Logger, any thread) and the typed commands.
    /// Producers only queue under a lock; the main thread moves the queue into <see cref="Lines"/> in <see cref="Drain"/>.
    /// Rich-text tags are stripped on the way in, so the window shows plain text that can be selected and copied as shown.
    /// </summary>
    internal static class ConsoleLog
    {
        internal enum Kind : byte { Info, Warning, Error, Input }

        internal sealed class Line
        {
            internal long Seq;
            internal string Text;
            internal Kind Kind;
            // Main thread only: the window's wrap of this line, cached for one width and font size.
            internal float WrapWidth = -1f; internal int WrapFont; internal int[] Breaks;
        }

        internal const int Max = 2000;
        private const int StackLines = 8;

        private static readonly object Gate = new object();
        private static List<Line> queue = new List<Line>();
        private static List<Line> spare = new List<Line>();

        /// <summary>Main thread only. Oldest first; at most <see cref="Max"/> (plus one batch).</summary>
        internal static readonly List<Line> Lines = new List<Line>();
        /// <summary>Changes whenever <see cref="Lines"/> does.</summary>
        internal static int Version { get; private set; }
        private static long nextSeq = 1;

        [ThreadStatic] private static bool inside;
        private static bool started;
        private static Listener bepinex;

        // Unity's and TextMeshPro's tags. Anything else in angle brackets ("<path>") is kept as typed.
        private static readonly Regex Tags = new Regex(
            @"</?(?:b|i|u|s|color|size|material|quad|mark|sup|sub|noparse|font|link|align|alpha|nobr|sprite|style|voffset|indent|cspace|mspace|margin|lowercase|uppercase|smallcaps|width|line-height|pos|space|br)(?:=[^>]*)?\s*/?>|<#[0-9a-fA-F]{3,8}>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static void Start()
        {
            if (started) return;
            started = true;
            GameCalls.AddUnityLog(OnUnityLog);
            try { bepinex = new Listener(); BepInEx.Logging.Logger.Listeners.Add(bepinex); }
            catch (Exception e) { bepinex = null; ModdingToolkitPlugin.LogSource?.LogWarning("Console: mods' log lines won't show: " + e.Message); }
        }

        internal static void Stop()
        {
            if (!started) return;
            started = false;
            GameCalls.RemoveUnityLog(OnUnityLog);
            try { if (bepinex != null) BepInEx.Logging.Logger.Listeners.Remove(bepinex); } catch (Exception) { }
            bepinex = null;
        }

        /// <summary>The typed command, queued like a log line so it lands before the command's own output.</summary>
        internal static void AddInput(string line) => Add("> " + line, Kind.Input, null);

        internal static void Clear()
        {
            lock (Gate) queue.Clear();
            Lines.Clear();
            Version++;
        }

        /// <summary>Main thread: moves queued lines into <see cref="Lines"/>.</summary>
        internal static void Drain()
        {
            List<Line> taken;
            lock (Gate)
            {
                if (queue.Count == 0) return;
                taken = queue;
                queue = spare;
                spare = taken;
            }
            foreach (var l in taken) { l.Seq = nextSeq++; Lines.Add(l); }
            taken.Clear();
            if (Lines.Count > Max + 200) Lines.RemoveRange(0, Lines.Count - Max);
            Version++;
        }

        // No Unity API in here: it runs on whatever thread logged.
        private static void OnUnityLog(string msg, string stack, LogType type)
        {
            if (inside) return;
            inside = true;
            try
            {
                var kind = type == LogType.Warning ? Kind.Warning : type == LogType.Log ? Kind.Info : Kind.Error;
                // The command parser reports its errors as warnings starting with "ERROR:".
                if (kind == Kind.Warning && msg != null && msg.StartsWith("ERROR:", StringComparison.Ordinal)) kind = Kind.Error;
                Add(msg, kind, type == LogType.Exception ? stack : null);
            }
            catch (Exception) { }
            finally { inside = false; }
        }

        private sealed class Listener : ILogListener
        {
            public LogLevel LogLevelFilter => LogLevel.All;   // BepInEx 6's member; unused on BepInEx 5

            public void LogEvent(object sender, LogEventArgs e)
            {
                // Unity's own lines come through OnUnityLog already; BepInEx re-sends them with a UnityLogSource.
                if (e == null || LogSources.IsUnity(e.Source) || inside) return;
                if ((e.Level & (LogLevel.Fatal | LogLevel.Error | LogLevel.Warning | LogLevel.Message | LogLevel.Info)) == 0) return;
                inside = true;
                try
                {
                    var kind = (e.Level & (LogLevel.Fatal | LogLevel.Error)) != 0 ? Kind.Error : (e.Level & LogLevel.Warning) != 0 ? Kind.Warning : Kind.Info;
                    Add("[" + (e.Source?.SourceName ?? "?") + "] " + (e.Data?.ToString() ?? ""), kind, null);
                }
                catch (Exception) { }
                finally { inside = false; }
            }

            public void Dispose() { }
        }

        private static void Add(string msg, Kind kind, string stack)
        {
            if (msg == null) return;
            var batch = new List<Line>();
            Split(Tags.Replace(msg, "").TrimEnd('\r', '\n'), kind, batch, int.MaxValue, "");
            if (!string.IsNullOrEmpty(stack)) Split(stack, kind, batch, StackLines, "    ");
            lock (Gate)
            {
                queue.AddRange(batch);
                // Nothing drains while the toolkit's object is gone: keep the newest only.
                if (queue.Count > Max) queue.RemoveRange(0, queue.Count - Max);
            }
        }

        private static void Split(string text, Kind kind, List<Line> into, int maxLines, string indent)
        {
            int n = 0;
            foreach (var raw in text.Split('\n'))
            {
                if (n++ >= maxLines) break;
                var t = raw.TrimEnd('\r').Replace("\t", "    ");
                if (indent.Length > 0 && t.Length == 0) continue;
                into.Add(new Line { Text = indent + t, Kind = kind });
            }
        }
    }
}
