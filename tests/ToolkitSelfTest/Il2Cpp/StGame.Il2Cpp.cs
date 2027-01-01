// Game Pass build of the self-test's edition-specific game calls (IL2CPP: the game's lists, delegates and System.Type
// arguments are Il2CppSystem types, and game interfaces are generated classes). Mono/StGame.Mono.cs has the same names for
// Steam.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Runtime;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;

namespace ToolkitSelfTest
{
    internal static partial class StGame
    {
        internal static int[] ReadInts(UnityEngine.ComputeBuffer buffer, int count)
        {
            var values = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(count);
            buffer.GetData(values.Cast<Il2CppSystem.Array>());
            var copy = new int[count];
            for (int i = 0; i < count; i++) copy[i] = values[i];
            return copy;
        }

        /// <summary>This build is the Game Pass one.</summary>
        internal static bool GamePass => true;

        /// <summary>Game Pass has no Steam.</summary>
        internal static bool SteamSignedIn() => false;
        internal static string SteamOwnId() => "";

        /// <summary>A new object the game takes as a handle.</summary>
        internal static Il2CppSystem.Object NewHandle() => new Il2CppSystem.Object();

        /// <summary>The game's user folder under the save root.</summary>
        internal static string UserPath() => SaveGameManager.Instance.GetUserPath();

        /// <summary>The entry names of a zip.</summary>
        internal static List<string> ZipEntries(string path)
        {
            using (var z = System.IO.Compression.ZipFile.OpenRead(path)) return z.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        }

        /// <summary>Runs <paramref name="a"/> on a .NET worker thread attached to IL2CPP first: an unattached thread that calls
        /// game or Unity code (Debug.Log included) crashes the game with an access violation.</summary>
        internal static void OnWorkerThread(Action a)
        {
            var t = new System.Threading.Thread(() =>
            {
                var th = IL2CPP.il2cpp_thread_attach(IL2CPP.il2cpp_domain_get());
                try { a(); } finally { IL2CPP.il2cpp_thread_detach(th); }
            });
            t.Start(); t.Join();
        }

        /// <summary>
        /// Registers the self-test's own components with IL2CPP, before anything adds one: through ModInterop.Register, so the
        /// class also gets the has-references repair (0.5.0 hooks rely on it).
        /// </summary>
        internal static void RegisterTypes()
        {
            if (!ModdingToolkit.ModInterop.Register<SelfTestSeat>()) throw new InvalidOperationException("ModInterop.Register<SelfTestSeat> returned false (see the log)");
        }

        /// <summary>A managed copy of the game's list (empty for null).</summary>
        internal static List<T> Items<T>(Il2CppSystem.Collections.Generic.List<T> list)
        {
            var r = new List<T>();
            if (list == null) return r;
            for (int i = 0; i < list.Count; i++) r.Add(list[i]);
            return r;
        }

        internal static List<T> Items<T>(Il2CppSystem.Collections.Generic.IList<T> list)
        {
            var r = new List<T>();
            if (list == null) return r;
            int n = list.Cast<Il2CppSystem.Collections.Generic.ICollection<T>>().Count;
            for (int i = 0; i < n; i++) r.Add(list[i]);
            return r;
        }

        internal static List<T> Items<T>(Il2CppSystem.Collections.Generic.IEnumerable<T> items)
        {
            var r = new List<T>();
            if (items == null) return r;
            var e = items.GetEnumerator();
            var walk = e.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (walk.MoveNext()) r.Add(e.Current);
            return r;
        }

        /// <summary>A transform's children, in order (a Transform isn't enumerable through the interop).</summary>
        internal static IEnumerable<Transform> Children(Transform t)
        {
            for (int i = 0; i < t.childCount; i++) yield return t.GetChild(i);
        }

        /// <summary>A rect's four world corners. GetWorldCorners fills the array it's given, and a managed array passed to it is
        /// a temporary IL2CPP copy, so the corners come through an IL2CPP array here.</summary>
        internal static Vector3[] Corners(RectTransform rt)
        {
            var a = new Il2CppStructArray<Vector3>(4);
            rt.GetWorldCorners(a);
            return new[] { a[0], a[1], a[2], a[3] };
        }

        /// <summary>The game's Xbox sign-in prompt ("Press any key to continue") is up.</summary>
        internal static bool SignInPromptUp()
        {
            var c = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
            return c && c.IsShowingSignInPrompt();
        }

        internal static GameObject NewObject(string name, params Type[] components)
            => new GameObject(name, new Il2CppReferenceArray<Il2CppSystem.Type>(components.Select(Il2CppType.From).ToArray()));

        /// <summary>A managed callback as a UnityAction (a button's onClick).</summary>
        internal static UnityAction Ui(Action a) => DelegateSupport.ConvertDelegate<UnityAction>(a);

        internal static Component GetComponent(Component on, Type t) => on.GetComponent(Il2CppType.From(t));

        // One IL2CPP object per managed owner, alive as long as the owner: the game compares its keys by reference.
        private static readonly ConditionalWeakTable<object, Il2CppSystem.Object> keys = new ConditionalWeakTable<object, Il2CppSystem.Object>();

        /// <summary>A managed object as a key the game stores.</summary>
        internal static Il2CppSystem.Object Key(object o)
            => o == null ? null : o as Il2CppSystem.Object ?? keys.GetValue(o, _ => new Il2CppSystem.Object());

        /// <summary>
        /// A value read from a game field of an interface type, as the object itself: the pooled wrapper of its real class (or
        /// an injected type's own object). The interface-typed getter returns a separate wrapper of the interface class.
        /// </summary>
        internal static object Real(object o)
            => o is Il2CppObjectBase b && b.Pointer != IntPtr.Zero ? Il2CppObjectPool.Get<Il2CppSystem.Object>(b.Pointer) : o;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetActiveSlot(Action<SaveSlotInfoData> then, int slot)
            => SaveGameManager.Instance.SetActiveSlot(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<SaveSlotInfoData>>(then), slot);

        internal static List<RaycastResult> RaycastAll(EventSystem es, PointerEventData data)
        {
            var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
            es.RaycastAll(data, hits);
            return Items(hits);
        }

        /// <summary>A managed exception's text (Unity's own formatter takes IL2CPP exceptions only).</summary>
        internal static string ExceptionText(Exception e) => e?.ToString() ?? "";

        /// <summary>Listens to Unity's log; pass the result to <see cref="UnhookUnityLog"/>.</summary>
        internal static object HookUnityLog(Action<string, string, LogType> handler)
        {
            var cb = DelegateSupport.ConvertDelegate<Application.LogCallback>(handler);
            Application.add_logMessageReceived(cb);
            return cb;
        }

        internal static void UnhookUnityLog(object token) => Application.remove_logMessageReceived((Application.LogCallback)token);

        /// <summary>The interactor's RequestEnter with the action it holds, as the game interface's wrapper.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RequestEnter(PlayerControllerInteractor it, object action)
            => it.RequestEnter(action is Il2CppObjectBase b && b.Pointer != IntPtr.Zero ? b.TryCast<IActionEnterExitInteract>() : null);
    }
}
