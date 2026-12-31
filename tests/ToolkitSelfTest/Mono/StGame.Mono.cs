// Steam build of the self-test's edition-specific game calls: the plain Mono calls the checks made before, so Steam runs
// them as it always did. Il2Cpp/StGame.Il2Cpp.cs has the same names for Game Pass, where the game's lists, delegates and
// System.Type arguments are Il2CppSystem types and game interfaces are generated classes.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;

namespace ToolkitSelfTest
{
    internal static partial class StGame
    {
        internal static int[] ReadInts(UnityEngine.ComputeBuffer buffer, int count)
        {
            var values = new int[count];
            buffer.GetData(values);
            return values;
        }

        /// <summary>This build is the Game Pass one.</summary>
        internal static bool GamePass => false;

        private static object SteamStatic(string name) =>
            HarmonyLib.AccessTools.TypeByName("Steamworks.SteamClient")?.GetProperty(name)?.GetValue(null, null);

        /// <summary>The Steam client is logged on (Steam exe).</summary>
        internal static bool SteamSignedIn() => SteamStatic("IsValid") is bool b && b;

        /// <summary>This machine's Steam ID in decimal, or "".</summary>
        internal static string SteamOwnId()
        {
            var id = SteamSignedIn() ? SteamStatic("SteamId") : null;
            return id == null ? "" : Convert.ToString(id.GetType().GetField("Value").GetValue(id), System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>A new object the game takes as a handle.</summary>
        internal static object NewHandle() => new object();

        /// <summary>The game's user folder under the save root.</summary>
        internal static string UserPath() => SaveGameManager.Instance.GetUserPath();

        /// <summary>The entry names of a zip (the rolling backups' check is Game Pass only).</summary>
        internal static System.Collections.Generic.List<string> ZipEntries(string path) => null;

        /// <summary>Runs <paramref name="a"/> on a .NET worker thread.</summary>
        internal static void OnWorkerThread(Action a) { var t = new System.Threading.Thread(() => a()); t.Start(); t.Join(); }

        /// <summary>Registers the self-test's own components with the game (Mono: nothing to do).</summary>
        internal static void RegisterTypes() { }

        /// <summary>The game's list (Mono: the list itself, or an empty one for null).</summary>
        internal static List<T> Items<T>(List<T> list) => list ?? new List<T>();
        internal static IList<T> Items<T>(IList<T> list) => list ?? new List<T>();
        internal static IEnumerable<T> Items<T>(IEnumerable<T> items) => items ?? Enumerable.Empty<T>();

        /// <summary>A transform's children, in order.</summary>
        internal static IEnumerable<Transform> Children(Transform t) => t.Cast<Transform>();

        /// <summary>Game Pass only: the game's Xbox sign-in prompt is up.</summary>
        internal static bool SignInPromptUp() => false;

        /// <summary>A rect's four world corners (Game Pass reads them through an IL2CPP array).</summary>
        internal static Vector3[] Corners(RectTransform rt) { var a = new Vector3[4]; rt.GetWorldCorners(a); return a; }

        internal static GameObject NewObject(string name, params Type[] components) => new GameObject(name, components);

        /// <summary>A managed callback as a UnityAction (a button's onClick).</summary>
        internal static UnityAction Ui(Action a) => new UnityAction(a);

        internal static Component GetComponent(Component on, Type t) => on.GetComponent(t);

        /// <summary>A managed object as a key the game stores (Mono: the object itself).</summary>
        internal static object Key(object o) => o;

        /// <summary>A value read from a game field of an interface type, as the object itself (Mono: as it is).</summary>
        internal static object Real(object o) => o;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetActiveSlot(Action<SaveSlotInfoData> then, int slot) => SaveGameManager.Instance.SetActiveSlot(then, slot);

        internal static List<RaycastResult> RaycastAll(EventSystem es, PointerEventData data)
        {
            var hits = new List<RaycastResult>();
            es.RaycastAll(data, hits);
            return hits;
        }

        /// <summary>Unity's text for an exception, as its log shows it.</summary>
        internal static string ExceptionText(Exception e) => StackTraceUtility.ExtractStringFromException(e);

        /// <summary>Listens to Unity's log; pass the result to <see cref="UnhookUnityLog"/>.</summary>
        internal static object HookUnityLog(Action<string, string, LogType> handler)
        {
            Application.LogCallback cb = (msg, st, type) => handler(msg, st, type);
            Application.logMessageReceived += cb;
            return cb;
        }

        internal static void UnhookUnityLog(object token) => Application.logMessageReceived -= (Application.LogCallback)token;

        /// <summary>The interactor's private RequestEnter with the action it holds (a game interface).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RequestEnter(PlayerControllerInteractor it, object action)
        {
#pragma warning disable CWAN005 // Steam-only file: the C# interface here (Il2Cpp/StGame.Il2Cpp.cs wraps the pointer)
            it.RequestEnter((IActionEnterExitInteract)action);
#pragma warning restore CWAN005
        }
    }
}
