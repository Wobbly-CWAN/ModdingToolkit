using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// The "Custom Multiplayer Game" window on the main menu's World page (0.4.7): mods add sections of host settings, and a
    /// small "Custom Game" button shows under Host Online's options once one has. Start runs the game's own save-slot picker, then
    /// <see cref="BeforeHost"/>, then hosts as Host does. Backing out of the window or the picker applies nothing. The
    /// vanilla Host button is untouched, so a plain Host stays vanilla: check <see cref="IsCustomSession"/> before applying
    /// custom rules. Keep the settings themselves in BepInEx <c>ConfigEntry</c>s (bind the rows to them), so the console's
    /// <c>config</c> command and a live in-world window share one store. Main thread.
    /// </summary>
    public static class ModHostSetup
    {
        /// <summary>
        /// Adds a section to the window: a header with <paramref name="title"/>, then the rows <paramref name="build"/> adds
        /// (the same rows as the Tab menu; the page's Player is null on the main menu). <paramref name="validate"/> returns
        /// null when the settings are fine, or a reason: it shows on the window and Start stays off until it's null.
        /// A mod adding a second section with the same title replaces its first.
        /// </summary>
        public static void AddSection(BaseUnityPlugin mod, string title, Action<MenuPage> build, Func<string> validate = null)
        {
            if (mod == null || build == null) return;
            HostSetupFeature.AddSection(mod, title ?? "", build, validate);
        }

        /// <summary>
        /// Runs after the player picked a save slot from the window's Start, just before the game hosts. Apply the session's
        /// settings here; <see cref="ModHostContext.Cancel"/> stops the hosting (the window shows again with the reason).
        /// An exception is logged with your mod's name and doesn't stop the others.
        /// </summary>
        public static event Action<ModHostContext> BeforeHost
        {
            add => HostSetupFeature.Handlers.Add(value);
            remove => HostSetupFeature.Handlers.Remove(value);
        }

        /// <summary>
        /// The custom session's context: set from <see cref="BeforeHost"/> (already while it runs) until that session ends: back
        /// on the main menu, any other hosting or play, the World page showing again before the main menu was left (the game
        /// didn't host), or this machine connected as a client. Null otherwise.
        /// </summary>
        public static ModHostContext Current => HostSetupFeature.Current;

        /// <summary>True while the session was started from the custom window (<see cref="Current"/> is set).</summary>
        public static bool IsCustomSession => HostSetupFeature.Current != null;

        /// <summary>False when this game version lacks a piece the window needs (logged once); sections are then never shown.</summary>
        public static bool Available => HostSetupFeature.Available;
    }

    /// <summary>A custom hosting about to start (<see cref="ModHostSetup.BeforeHost"/>), and the session while it lasts (<see cref="ModHostSetup.Current"/>).</summary>
    public sealed class ModHostContext
    {
        internal ModHostContext(int slot, int playerSlot) { Slot = slot; PlayerSlot = playerSlot; }

        /// <summary>The save slot the player picked (1 to 5), or 0 when unknown.</summary>
        public int Slot { get; }
        /// <summary>The character slot in that save, or -1 when unknown.</summary>
        public int PlayerSlot { get; }
        /// <summary>True once a handler cancelled.</summary>
        public bool Cancelled { get; private set; }
        /// <summary>The first cancel's reason.</summary>
        public string CancelReason { get; private set; }

        /// <summary>Stops this hosting: the game doesn't host, and the window shows again with <paramref name="reason"/>.</summary>
        public void Cancel(string reason)
        {
            if (Cancelled) return;
            Cancelled = true;
            CancelReason = string.IsNullOrEmpty(reason) ? "Cancelled." : reason;
        }
    }

    /// <summary>The window's game side: the button on the World page, the window, Start, the slot picker, the session's lifetime.</summary>
    internal static class HostSetupFeature
    {
        internal sealed class Section
        {
            internal BaseUnityPlugin Mod;
            internal string Title;
            internal Action<MenuPage> Build;
            internal Func<string> Validate;
        }

        internal const string WindowTitle = "Custom Multiplayer Game";
        internal const string ButtonLabel = "Custom Game";
        internal static readonly List<Section> Sections = new List<Section>();
        internal static readonly List<Action<ModHostContext>> Handlers = new List<Action<ModHostContext>>();
        internal static ModHostContext Current;
        internal static bool Available;
        private static readonly HashSet<string> logged = new HashSet<string>();

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            KitWindows.Install(plugin);
            HostSetupGame.Install(plugin);
            Available = true;
        }

        internal static void AddSection(BaseUnityPlugin mod, string title, Action<MenuPage> build, Func<string> validate)
        {
            Sections.RemoveAll(s => s.Mod == mod && s.Title == title);
            Sections.Add(new Section { Mod = mod, Title = title, Build = build, Validate = validate });
            if (Available)
            {
                try { RefreshButtonGame(); } catch { }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)] private static void RefreshButtonGame() => HostSetupGame.RefreshButton();

        /// <summary>The first section's reason Start is off, or null.</summary>
        internal static string Reason()
        {
            foreach (var s in Sections)
            {
                if (s.Validate == null) continue;
                var sec = s;
                string r = Callbacks.Guard(sec.Mod, $"host section '{sec.Title}' validate", () => sec.Validate(), (string)null);
                if (!string.IsNullOrEmpty(r)) return r;
            }
            return null;
        }

        /// <summary>Runs BeforeHost: each handler in turn, guarded. True when no one cancelled.</summary>
        internal static bool RunBeforeHost(ModHostContext ctx)
        {
            foreach (var h in Handlers.ToArray())
            {
                if (h == null) continue;
                var owner = h.Target as BaseUnityPlugin;
                string from = owner == null ? " (" + (h.Method.DeclaringType?.Assembly.GetName().Name ?? "?") + ")" : "";
                Callbacks.Guard(owner, "ModHostSetup.BeforeHost" + from, () => h(ctx));
            }
            return !ctx.Cancelled;
        }

        internal static void Log(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogInfo(message);
        }
    }
}
