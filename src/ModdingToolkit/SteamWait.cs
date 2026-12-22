using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// When the Steam client isn't running at start, the game tries <c>SteamClient.Init</c> once, never retries, and its
    /// save loader then refuses to run, so the save list waits forever. This says so on screen, keeps trying to connect,
    /// and loads the saves once Steam is there. Steamworks and the game's types are reached by reflection only; without
    /// <c>Steamworks.SteamClient</c> (Game Pass) it does nothing.
    /// </summary>
    internal static class SteamWait
    {
        internal enum State { Idle, Waiting, Done }

        private const uint AppId = 1211020u;
        private const float Interval = 2f;
        private const int TriesBeforeRestartHint = 10;

        private static bool armed, looked;
        private static State state;
        private static float nextTick;
        private static int failedTries;
        private static string lastError;
        private static MethodInfo isValid, init, instanceExists, instanceRaw, getSaveInfo, loadAll;
        private static GUIStyle style, shadow;
        private static bool guiBroken;

        /// <summary>The state after one look. Exposed for tests.</summary>
        internal static State Next(State s, bool steamValid, bool saveInfoLoaded, bool initSucceeded)
        {
            switch (s)
            {
                case State.Idle:
                    if (steamValid) return State.Done;
                    return saveInfoLoaded ? State.Idle : State.Waiting;
                case State.Waiting:
                    return initSucceeded ? State.Done : State.Waiting;
                default:
                    return State.Done;
            }
        }

        /// <summary>Whether a late connect must load the saves: never a second time. Exposed for tests.</summary>
        internal static bool ShouldLoad(State s, bool saveInfoLoaded, bool initSucceeded) =>
            s == State.Waiting && initSucceeded && !saveInfoLoaded;

        /// <summary>Called once the plugin knows the game will go on (not when the save redirect made it quit).</summary>
        internal static void Enable() => armed = true;

        internal static void Tick()
        {
            if (!armed || state == State.Done || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + Interval;
            try { Step(); }
            catch (Exception e)
            {
                state = State.Done;
                ModdingToolkitPlugin.LogSource.LogWarning("Waiting for Steam turned off after an error: " + e);
            }
        }

        private static void Step()
        {
            if (!looked)
            {
                looked = true;
                if (!Lookup())
                {
                    state = State.Done;
                    ModdingToolkitPlugin.LogSource.LogInfo("This game build has no Steam save loading to wait for");
                    return;
                }
            }
            if (!(bool)instanceExists.Invoke(null, null)) return;
            var manager = instanceRaw.Invoke(null, null);
            bool valid = (bool)isValid.Invoke(null, null);
            bool loaded = getSaveInfo.Invoke(manager, null) != null;

            if (state == State.Idle)
            {
                state = Next(state, valid, loaded, false);
                if (state != State.Waiting) return;
                ModdingToolkitPlugin.LogSource.LogWarning("Steam isn't running, so the game can't load its saves. Start Steam (offline mode is fine); the toolkit will connect and load them.");
            }

            // Success is IsValid after the attempt: Init can return and leave it false, or throw after it's already true.
            if (!valid)
            {
                string message = null;
                try { init.Invoke(null, new object[] { AppId, true }); }
                catch (TargetInvocationException e) { message = "Steam isn't there yet: " + (e.InnerException != null ? e.InnerException.Message : e.Message); }
                valid = (bool)isValid.Invoke(null, null);
                if (!valid)
                {
                    failedTries++;
                    if (message == null) message = "Steam answered but isn't connected yet";
                    if (message != lastError) ModdingToolkitPlugin.LogSource.LogInfo(message);
                    lastError = message;
                    return;
                }
            }

            ModdingToolkitPlugin.LogSource.LogInfo("Steam is running now; loading the saves");
            bool load = ShouldLoad(state, loaded, true);
            state = Next(state, true, loaded, true);
            if (GameInfo.IsEos)
                ModdingToolkitPlugin.LogSource.LogInfo("The Crossplay sign-in needed Steam at start: restart the game to play online.");
            if (load) loadAll.Invoke(manager, null);
        }

        private static bool Lookup()
        {
            var client = AccessTools.TypeByName("Steamworks.SteamClient");
            if (client == null || AccessTools.TypeByName("ComputerSaveGameManager") == null) return false;
            var saves = AccessTools.TypeByName("SaveGameManager");
            if (saves == null) return false;
            isValid = AccessTools.PropertyGetter(client, "IsValid");
            init = AccessTools.Method(client, "Init", new[] { typeof(uint), typeof(bool) });
            instanceExists = AccessTools.PropertyGetter(saves, "InstanceExists");
            instanceRaw = AccessTools.PropertyGetter(saves, "InstanceRaw");
            getSaveInfo = AccessTools.Method(saves, "GetSaveInfoData");
            loadAll = AccessTools.Method(saves, "LoadAll");   // virtual: reaches ComputerSaveGameManager.LoadAll
            return isValid != null && init != null && instanceExists != null && instanceRaw != null && getSaveInfo != null && loadAll != null;
        }

        internal static void OnGUI()
        {
            if (state != State.Waiting || guiBroken) return;
            try
            {
                if (style == null)
                {
                    style = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter, wordWrap = false };
                    style.normal.textColor = Color.white;
                    shadow = new GUIStyle(style);
                    shadow.normal.textColor = new Color(0f, 0f, 0f, 0.9f);
                }
                var message = "Steam isn't running. Start Steam (offline mode is fine) and your saves will load.";
                if (failedTries >= TriesBeforeRestartHint) message += "\nIf they don't load, restart the game after Steam is up.";
                var content = new GUIContent(message);
                var size = style.CalcSize(content);
                var box = new Rect((Screen.width - size.x - 24f) / 2f, 24f, size.x + 24f, size.y + 12f);
                var old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.5f);
                GUI.DrawTexture(box, Texture2D.whiteTexture);
                GUI.color = old;
                var text = new Rect(box.x + 12f, box.y + 6f, size.x, size.y);
                GUI.Label(new Rect(text.x + 1f, text.y + 1f, text.width, text.height), content, shadow);
                GUI.Label(text, content, style);
            }
            catch (Exception e)
            {
                guiBroken = true;
                ModdingToolkitPlugin.LogSource.LogWarning("The Steam message is off after an error: " + e);
            }
        }
    }
}
