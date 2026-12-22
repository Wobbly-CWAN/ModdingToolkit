// ToolkitSelfTest: the 0.5.0 interop additions (ModInterop.Hook, AddComponent/Register, Method/Call, Keep, As, Items,
// Components; PatchGroup.Patch/Check). One source for both editions, as a mod would write it: the checks expect the same
// result on Steam and Game Pass except where the edition difference is the point (the has-references repair, a game base
// class's constructor, shared native code, the asset unload), and those say which edition expects what.
// Sections ([SelfTest] Only words): hooks, components, calls, patchcheck, keep. The world parts carry the same words.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    /// <summary>A mod component with no (IntPtr) constructor: Game Pass registers it through ModInterop on first use.</summary>
    internal sealed class St5Ticker : MonoBehaviour
    {
        internal int Init = 42;
        internal int Updates;
        internal static int Destroyed;
        private void Update() => Updates++;
        private void OnDestroy() => Destroyed++;
    }

    /// <summary>A mod component on a game class: on Game Pass the game class's own constructor doesn't run on it.</summary>
    internal sealed class St5Action : ActionInteractBasic
    {
        public override bool IsAvaliableToEnter(PlayerController playerController) => enabled;
    }

    /// <summary>Registered on Game Pass with ClassInjector directly, without the has-references repair (Hook must refuse it).</summary>
    internal sealed class St5RawSeat : ActionInteractBasic
    {
        public override bool IsAvaliableToEnter(PlayerController playerController) => enabled;
    }

    /// <summary>A UI handler: ISubmitHandler in Mono/StTypes050.Mono.cs, ModInterop.Register's interfaces on Game Pass.</summary>
    internal sealed partial class St5Submit : MonoBehaviour
    {
        internal int Submits;
        public void OnSubmit(BaseEventData eventData) => Submits++;
    }

    /// <summary>A generic component: IL2CPP can't register it, so ModInterop.Register fails (Game Pass).</summary>
    internal sealed class St5Generic<T> : MonoBehaviour { }

    public partial class SelfTest
    {
        private ModHook _st5Assigned;
        private int _st5AssignedCount;
        private Sprite _st5Kept, _st5Unkept;
        private static Component _st5Instance;

        private void Awake050()
        {
            // Raised when the world loads and the player gets a character; WorldChecks reads the count.
            Reg("ModInterop.Hook(GameInstance.onAssignedPlayerCharacter)", () =>
                _st5Assigned = ModInterop.Hook(this, typeof(GameInstance), nameof(GameInstance.onAssignedPlayerCharacter), (Action<PlayerCharacter>)(c => _st5AssignedCount++)));
        }

        private static GameObject St5Object(string name, bool active)
        {
            var go = new GameObject("st5-" + name);
            go.SetActive(active);
            return go;
        }

        // ================================================================== hooks (main menu)

        private IEnumerator HookChecks050()
        {
            var made = new List<GameObject>();
            try
            {
                // ---- an instance C# event on a game component: ActionInteract.onInteract ----
                var go = St5Object("hook-action", false); made.Add(go);
                var basic = go.AddComponent<ActionInteractBasic>();
                int n1 = 0, n2 = 0;
                var h1 = ModInterop.Hook(this, basic, nameof(ActionInteract.onInteract), (Action<PlayerController>)(p => n1++));
                var h2 = ModInterop.Hook(this, basic, nameof(ActionInteract.onInteract), (Action<object>)(p => n2++));
                Check("hooks: an instance game event hooks (typed and object handlers)", h1.Active && h2.Active && h1.Error == null, $"{h1}; {h2}");
                Check("hooks: Member names the class and the event", h1.Member == "ActionInteractBasic.onInteract", h1.Member);
                StGame.RaiseOnInteract(basic, null);
                Check("hooks: raising the event runs both handlers once", n1 == 1 && n2 == 1, $"{n1}, {n2}");
                h1.Dispose();
                StGame.RaiseOnInteract(basic, null);
                Check("hooks: after Dispose the handler isn't called, the other still is", n1 == 1 && n2 == 2 && !h1.Active, $"{n1}, {n2}, active {h1.Active}");
                bool twice = true;
                try { h1.Dispose(); } catch (Exception) { twice = false; }
                Check("hooks: Dispose twice is harmless", twice && !h1.Active);
                h2.Dispose();

                // ---- an instance delegate field on a game component: UIElement.onShow ----
                var ui = St5Object("hook-ui", false); made.Add(ui);
                var el = ui.AddComponent<UIElement>();
                int shows = 0, funcs = 0, after = 0;
                var hs = ModInterop.Hook(this, el, nameof(UIElement.onShow), (Action)(() => shows++));
                var hf = ModInterop.Hook(this, el, nameof(UIElement.onShow), (Func<int>)(() => ++funcs));
                Check("hooks: a game delegate field hooks, and a Func<int> handler fits a void delegate", hs.Active && hf.Active, $"{hs}; {hf}");
                el.onShow?.Invoke();
                Check("hooks: invoking the field runs both handlers", shows == 1 && funcs == 1, $"{shows}, {funcs}");

                // ---- a handler that throws: the next one still runs, the raise returns, one log line ----
                var thrower = ModInterop.Hook(this, el, nameof(UIElement.onShow), (Action)(() => throw new InvalidOperationException("st5: a hook handler that throws (expected)")));
                var next = ModInterop.Hook(this, el, nameof(UIElement.onShow), (Action)(() => after++));
                int fails0 = ModSafe.FailureCount(this, thrower.Member);
                bool raised = true;
                Info("hooks: the next handler throws on purpose; its error line in the log is expected");
                try { el.onShow?.Invoke(); } catch (Exception) { raised = false; }
                Check("hooks: a throwing handler doesn't stop the next one or the raise", raised && after == 1 && shows == 2, $"returned {raised}, after {after}, shows {shows}");
                Check("hooks: the throw is reported once through ModSafe", ModSafe.FailureCount(this, thrower.Member) == fails0 + 1, $"{fails0} -> {ModSafe.FailureCount(this, thrower.Member)}");
                foreach (var h in new[] { hs, hf, thrower, next }) h.Dispose();
                el.onShow?.Invoke();
                Check("hooks: after every Dispose the field runs none of them", shows == 2 && funcs == 2 && after == 1, $"{shows}, {funcs}, {after}");

                // ---- the hook that can't be made: off, with the reason, no throw ----
                var wrongCount = ModInterop.Hook(this, el, nameof(UIElement.onShow), (Action<int, int>)((a, b) => { }));
                var missing = ModInterop.Hook(this, el, "st5NoSuchEvent", (Action)(() => { }));
                var nullOwner = ModInterop.Hook(this, (object)null, nameof(UIElement.onShow), (Action)(() => { }));
                var nullType = ModInterop.Hook(this, (Type)null, nameof(UIElement.onShow), (Action)(() => { }));
                var nullHandler = ModInterop.Hook(this, el, nameof(UIElement.onShow), null);
                Check("hooks: a handler with the wrong parameter count is off, with the reason", !wrongCount.Active && (wrongCount.Error ?? "").Contains("parameter"), wrongCount.Error);
                Check("hooks: a missing member is off and names it", !missing.Active && (missing.Error ?? "").Contains("st5NoSuchEvent"), missing.Error);
                Check("hooks: a null owner, type or handler is off", !nullOwner.Active && !nullType.Active && !nullHandler.Active && nullOwner.Error != null && nullHandler.Error != null,
                    $"{nullOwner.Error}; {nullType.Error}; {nullHandler.Error}");

                // ---- a static delegate field: SaveGameManager.onPreSave (raised by a save in the world part) ----
                var pre = ModInterop.Hook(this, typeof(SaveGameManager), nameof(SaveGameManager.onPreSave), (Action)(() => { }));
                Check("hooks: a static game delegate field hooks", pre.Active, pre.ToString());
                pre.Dispose();
                Check("hooks: GameInstance.onAssignedPlayerCharacter (static event, from Awake) is on", _st5Assigned != null && _st5Assigned.Active, _st5Assigned?.ToString());

                // ---- UnityEvents: a button's onClick and a slider's UnityEvent<float> ----
                var bgo = St5Object("hook-button", false); made.Add(bgo);
                var button = bgo.AddComponent<Button>();
                int clicks = 0;
                var hc = ModInterop.Hook(this, button.onClick, (Action)(() => clicks++));
                button.onClick.Invoke();
                hc.Dispose();
                button.onClick.Invoke();
                Check("hooks: a UnityEvent listener runs, and not after Dispose", clicks == 1 && !hc.Active, $"clicks {clicks}, {hc}");
                var sgo = St5Object("hook-slider", false); made.Add(sgo);
                var slider = sgo.AddComponent<Slider>();
                float got = -1f;
                var hv = ModInterop.Hook(this, slider.onValueChanged, (Action<float>)(v => got = v));
                slider.onValueChanged.Invoke(0.25f);
                hv.Dispose();
                Check("hooks: a UnityEvent<float> listener gets the value", hv.Error == null && Mathf.Approximately(got, 0.25f), $"got {got}, {hv}");
                var nullEvent = ModInterop.Hook(this, (UnityEngine.Events.UnityEventBase)null, (Action)(() => { }));
                Check("hooks: a null UnityEvent is off", !nullEvent.Active && nullEvent.Error != null, nullEvent.Error);

                // ---- the onInteract case: two handlers on an injected subclass's inherited event, collections, then a raise ----
                var refs = StGame.HasReferences(typeof(SelfTestSeat));
                if (refs.HasValue) Check("hooks: SelfTestSeat (registered through ModInterop.Register) has IL2CPP's has_references", refs.Value);
                var sgo2 = St5Object("hook-seat", false); made.Add(sgo2);
                var seat = sgo2.AddComponent<SelfTestSeat>();
                yield return SeatHookCheck("hooks: injected subclass", seat, null);

                // ---- the owner check: a class registered without the repair (Game Pass) ----
                var rgo = St5Object("hook-raw", false); made.Add(rgo);
                var raw = StGame.AddRawSeat(rgo);
                if (raw == null) Skip("hooks: the owner check (a class registered without the repair)", "couldn't make one");
                else
                {
                    var rh = ModInterop.Hook(this, raw, nameof(ActionInteract.onInteract), (Action<PlayerController>)(p => { }));
                    if (StGame.GamePass)
                    {
                        var rawRefs = StGame.HasReferences(typeof(St5RawSeat));
                        // The fixed loader (fork-d96) marks every injected class, so Hook has nothing to refuse there.
                        if (rawRefs == true) Check("hooks: Game Pass, fixed loader: the class is marked, so Hook takes it", rh.Active, rh.ToString());
                        else Check("hooks: Game Pass, released loader: Hook refuses an owner IL2CPP doesn't scan, with the reason", !rh.Active && (rh.Error ?? "").Contains("doesn't scan"), rh.Error);
                    }
                    else Check("hooks: Steam: no owner check, the hook is on", rh.Active, rh.ToString());
                    rh.Dispose();
                }
            }
            finally { foreach (var g in made) if (g) UnityEngine.Object.Destroy(g); }
        }

        /// <summary>
        /// Two hooks on the seat's onInteract (so the event holds a multicast delegate only its field references), .NET and
        /// IL2CPP collections with allocation pressure, then a raise: by RequestEnter when a player is given, else directly.
        /// Game Pass only raises once a weak handle shows the field's delegate survived (a freed one would crash).
        /// </summary>
        private IEnumerator SeatHookCheck(string what, ActionInteract seat, PlayerController pc)
        {
            int a = 0, b = 0;
            var ha = ModInterop.Hook(this, seat, nameof(ActionInteract.onInteract), (Action<PlayerController>)(p => a++));
            var hb = ModInterop.Hook(this, seat, nameof(ActionInteract.onInteract), (Action<PlayerController>)(p => b++));
            Check(what + ": two hooks on the inherited onInteract are on", ha.Active && hb.Active, $"{ha}; {hb}");
            if (!ha.Active || !hb.Active) { ha.Dispose(); hb.Dispose(); yield break; }
            var weak = StGame.WeakOnInteract(seat);
            StGame.CollectWithPressure();
            yield return null;
            StGame.CollectWithPressure();
            bool alive = StGame.OnInteractAlive(weak, seat);
            Check(what + ": the event's delegate survives forced collections", alive);
            if (alive)
            {
                if (pc != null) seat.RequestEnter(pc);
                else StGame.RaiseOnInteract(seat, null);
                Check(what + ": after the collections both handlers run" + (pc != null ? " (RequestEnter)" : ""), a == 1 && b == 1, $"{a}, {b}");
            }
            ha.Dispose(); hb.Dispose();
        }

        // ================================================================== the has-references probe (main menu, Game Pass)

        /// <summary>
        /// The design's probe (toolkit-additions section 2) as a section: one handler written straight into onInteract (no
        /// Hook, so nothing but the field holds it) on three classes: a mod class registered without the repair, the game's
        /// own ActionInteractBasic, and a mod class registered with it. After forced collections the unrepaired one's delegate
        /// is expected gone (reported, not checked: a conservative collector may keep it by luck); the other two must survive
        /// and fire. A delegate whose weak handle cleared is never invoked.
        /// </summary>
        private IEnumerator HasRefsProbe050()
        {
            if (!StGame.GamePass) { Skip("hasrefs probe", "Game Pass only: Mono's collector sees every field"); yield break; }
            var made = new List<GameObject>();
            try
            {
                var rawGo = St5Object("probe-raw", false); made.Add(rawGo);
                var gameGo = St5Object("probe-game", false); made.Add(gameGo);
                var fixedGo = St5Object("probe-fixed", false); made.Add(fixedGo);
                var raw = StGame.AddRawSeat(rawGo) as ActionInteract;
                var game = gameGo.AddComponent<ActionInteractBasic>();
                var repaired = ModInterop.AddComponent<SelfTestSeat>(fixedGo);
                Info($"hasrefs probe: has_references: St5RawSeat {StGame.HasReferences(typeof(St5RawSeat))}, ActionInteractBasic {StGame.HasReferences(typeof(ActionInteractBasic))}, SelfTestSeat {StGame.HasReferences(typeof(SelfTestSeat))}");
                // A loader with the D96 fix (fork-d96) sets the flag on every injected class, the unrepaired one included;
                // the released loader doesn't. Either is right; the delegate checks below show what it means.
                bool rawRefs = StGame.HasReferences(typeof(St5RawSeat)) == true;
                Info("hasrefs probe: " + (rawRefs ? "the loader marks injected classes itself (fixed loader)" : "the loader leaves injected classes unmarked (released loader)"));
                Check("hasrefs probe: the game's class and the repaired one have has_references",
                    StGame.HasReferences(typeof(ActionInteractBasic)) == true && StGame.HasReferences(typeof(SelfTestSeat)) == true);
                if (raw == null || !repaired) { Check("hasrefs probe: the three components were made", false, $"raw {raw != null}, repaired {(bool)repaired}"); yield break; }
                var hits = new int[3];
                var owners = new ActionInteract[] { raw, game, repaired };
                var names = new[] { "unrepaired mod class", "game class", "repaired mod class" };
                var weak = new object[3];
                for (int i = 0; i < 3; i++)
                {
                    int k = i;
                    StGame.AddRawHandler(owners[i], p => hits[k]++);
                    weak[i] = StGame.WeakOnInteract(owners[i]);
                }
                StGame.CollectWithPressure();
                yield return null;
                StGame.CollectWithPressure();
                var alive = new bool[3];
                for (int i = 0; i < 3; i++)
                {
                    alive[i] = StGame.OnInteractAlive(weak[i], owners[i]);
                    if (alive[i]) StGame.RaiseOnInteract(owners[i], null);
                }
                Info($"hasrefs probe: unrepaired mod class: delegate {(alive[0] ? "survived" : "freed")}, {hits[0]} hit(s) (the fault, if freed)");
                if (rawRefs) Check("hasrefs probe: with the fixed loader the unrepaired mod class's delegate survives and fires once", alive[0] && hits[0] == 1, $"alive {alive[0]}, hits {hits[0]}");
                for (int i = 1; i < 3; i++)
                    Check($"hasrefs probe: the {names[i]}'s delegate survives the collections and fires once", alive[i] && hits[i] == 1, $"alive {alive[i]}, hits {hits[i]}");
                int alone = 0;
                StGame.InvokeConverted(p => alone++);
                Check("hasrefs probe: a converted delegate kept by its wrapper fires when invoked on its own", alone == 1, alone + " hits");
            }
            finally { foreach (var g in made) if (g) UnityEngine.Object.Destroy(g); }
        }

        // ================================================================== hooks (world)

        private IEnumerator HookWorldChecks050()
        {
            Check("hooks: GameInstance.onAssignedPlayerCharacter ran for the world load", _st5AssignedCount >= 1, _st5AssignedCount + "x");

            // ---- the static delegate field, raised by the game's own save ----
            int pre = 0; bool saved = false;
            var hp = ModInterop.Hook(this, typeof(SaveGameManager), nameof(SaveGameManager.onPreSave), (Action)(() => pre++));
            ModSaves.SaveNow(this, ok => saved = true);
            yield return WaitFor(() => saved, 40f);
            hp.Dispose();
            Check("hooks: SaveGameManager.onPreSave's hook ran for a save", hp.Error == null && pre >= 1, $"saved {saved}, {pre}x");

            // ---- the seat's inherited event, raised by the game's own RequestEnter ----
            var pc = LocalPcs().FirstOrDefault();
            if (pc == null) { Skip("hooks: RequestEnter on an injected subclass", "no local player"); yield break; }
            var go = St5Object("hook-seat-world", false);
            try
            {
                var seat = go.AddComponent<SelfTestSeat>();
                yield return SeatHookCheck("hooks, world: injected subclass", seat, pc);
            }
            finally { UnityEngine.Object.Destroy(go); }
        }

        // ================================================================== components, casts and collections (main menu)

        private static void St5Postfix(Component __instance) => _st5Instance = __instance;

        private IEnumerator ComponentChecks050()
        {
            var made = new List<GameObject>();
            try
            {
                // ---- a component with no (IntPtr) constructor, added twice ----
                var a = St5Object("ticker-a", true); made.Add(a);
                var b = St5Object("ticker-b", true); made.Add(b);
                var ta = ModInterop.AddComponent<St5Ticker>(a);
                var tb = ModInterop.AddComponent<St5Ticker>(b);
                Check("components: AddComponent<T> adds the mod's component twice (registered once)", ta != null && tb != null && !ReferenceEquals(ta, tb), $"{ta != null}, {tb != null}");
                if (ta == null) yield break;
                Check("components: its field initialiser ran", ta.Init == 42 && tb.Init == 42, $"{ta.Init}, {tb?.Init}");
                Check("components: GetComponent<T> returns the same managed object", ReferenceEquals(a.GetComponent<St5Ticker>(), ta));
                var refs = StGame.HasReferences(typeof(St5Ticker));
                if (refs.HasValue) Check("components: Game Pass: its class has IL2CPP's has_references", refs.Value);
                foreach (var name in new[] { "ModdingToolkit.InteractComponent", "ModdingToolkit.ModsWindowView" })
                {
                    var t = typeof(ModInterop).Assembly.GetType(name);
                    var r = t == null ? null : StGame.HasReferences(t);
                    if (r.HasValue) Check("components: Game Pass: the toolkit's own " + t.Name + " has has_references", r.Value);
                }
                yield return Frames(3);
                Check("components: Update runs on it", ta.Updates > 0 && tb.Updates > 0, $"{ta.Updates}, {tb.Updates}");

                // ---- Instantiate makes a working copy with its own state ----
                var clone = UnityEngine.Object.Instantiate(a); made.Add(clone);
                var tc = clone.GetComponent<St5Ticker>();
                yield return Frames(2);
                Check("components: Instantiate's copy has its own working T", tc != null && !ReferenceEquals(tc, ta) && tc.Init == 42 && tc.Updates > 0, tc == null ? "none" : $"init {tc.Init}, updates {tc.Updates}");
                int destroyed = St5Ticker.Destroyed;
                UnityEngine.Object.Destroy(b);
                yield return Frames(2);
                Check("components: OnDestroy runs", St5Ticker.Destroyed == destroyed + 1, $"{destroyed} -> {St5Ticker.Destroyed}");

                // ---- a mod component on a game class: the game class's own construction (Game Pass doesn't run it) ----
                var ago = St5Object("action", false); made.Add(ago);
                var act = ModInterop.AddComponent<St5Action>(ago);
                Check("components: a component on a game class is added", act != null);
                if (act != null)
                {
                    var allowed = StFields.TryRef(() => StFields.AllowedToInteract(act));
                    Check("components: the game base class's field initialiser ran (isAllowedToInteract is set)", allowed != null);
                }

                // ---- AddComponent(go, type): a game type found by name, and the mod's own ----
                var byName = typeof(PlayerController).Assembly.GetType("ActionInteractBasic");
                var ngo = St5Object("by-type", false); made.Add(ngo);
                var c1 = ModInterop.AddComponent(ngo, byName);
                var c2 = ModInterop.AddComponent(ngo, typeof(St5Ticker));
                Check("components: AddComponent(go, type) adds a game type found by name, as that type", c1 is ActionInteractBasic, c1?.GetType().Name ?? "null");
                Check("components: AddComponent(go, type) adds the mod's own type, as its managed object", c2 is St5Ticker t2 && t2.Init == 42, c2?.GetType().Name ?? "null");
                Check("components: AddComponent with a null object or type, or a non-component type, returns null",
                    ModInterop.AddComponent(null, typeof(St5Ticker)) == null && ModInterop.AddComponent(ngo, null) == null && ModInterop.AddComponent(ngo, typeof(string)) == null);

                // ---- Register with a UI interface: ExecuteEvents reaches it ----
                bool regd = ModInterop.Register<St5Submit>(typeof(ISubmitHandler));
                var ugo = St5Object("submit", true); made.Add(ugo);
                var sub = ModInterop.AddComponent<St5Submit>(ugo);
                if (sub != null && EventSystem.current) ExecuteEvents.Execute(ugo, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                Check("components: Register<T>(typeof(ISubmitHandler)) is true and ExecuteEvents' submit reaches the component", regd && sub != null && sub.Submits == 1,
                    $"registered {regd}, added {sub != null}, submits {sub?.Submits}, event system {(bool)EventSystem.current}");

                // ---- a registration that fails (Game Pass: a generic class) ----
                if (StGame.GamePass)
                {
                    bool genReg = ModInterop.Register<St5Generic<int>>();
                    var ggo = St5Object("generic", false); made.Add(ggo);
                    var gen = ModInterop.AddComponent<St5Generic<int>>(ggo);
                    Check("components: Game Pass: a class IL2CPP can't register gives false, and AddComponent null", !genReg && gen == null, $"{genReg}, {gen != null}");
                }
                else Check("components: Steam: Register is always true", ModInterop.Register<St5Ticker>() && ModInterop.Register<St5Submit>(typeof(ISubmitHandler)));

                // ---- As<T> ----
                var rgo = StGame.NewObject("st5-rect", typeof(RectTransform)); made.Add(rgo);
                Transform plain = rgo.transform;
                var rt = ModInterop.As<RectTransform>(plain);
                Check("As: a Transform that is a RectTransform comes back as one", rt != null && rt == rgo.GetComponent<RectTransform>());
                Check("As: a cast to the wrong class is null", ModInterop.As<Canvas>(plain) == null && ModInterop.As<Camera>(rgo) == null);
                Check("As: null and a non-game value are null", ModInterop.As<Transform>(null) == null && ModInterop.As<string>(5) == null);
                var sgo = St5Object("as-seat", false); made.Add(sgo);
                var seat = sgo.AddComponent<SelfTestSeat>();
                var iface = ModInterop.As<IActionEnterExitInteract>(seat);
                Check("As: a component as the game interface it implements", iface != null);
                Check("As: the interface back to Component and to the mod's own class gives the component itself",
                    iface != null && ReferenceEquals(ModInterop.As<SelfTestSeat>(iface), seat) && ModInterop.As<Component>(iface) == seat,
                    iface == null ? "" : $"{ModInterop.As<Component>(iface)?.GetType().Name}");

                // ---- a patch's Component __instance: a plain C# cast to the real type (settles game-pass.md's open point) ----
                var pgo = St5Object("instance", false); made.Add(pgo);
                var gameAction = (ActionInteractBasic)ModInterop.AddComponent(pgo, byName);
                MethodInfo target = null;
                var pg = ModPatches.Group(this, "ST5 instance", g =>
                {
                    target = g.Method(typeof(ActionInteractBasic), nameof(ActionInteractBasic.IsAvaliableToEnter), typeof(PlayerController));
                    g.Patch(target, postfix: new HarmonyMethod(typeof(SelfTest).GetMethod(nameof(St5Postfix), BindingFlags.Static | BindingFlags.NonPublic)));
                });
                if (!pg.Active) Skip("As: a patch's Component __instance", "the patch group is off: " + pg.Error);
                else
                {
                    _st5Instance = null;
                    try { gameAction.IsAvaliableToEnter(null); } catch (Exception e) { Info("As: IsAvaliableToEnter(null) threw " + e.GetType().Name); }
                    pg.Harmony.UnpatchSelf();
                    Check("As: a patch's Component __instance is the real class (a plain C# cast works)", _st5Instance is ActionInteractBasic, _st5Instance?.GetType().FullName ?? "postfix didn't run");
                    Check("As: and As<T> on it works too", ModInterop.As<ActionInteractBasic>(_st5Instance) != null);
                }

                // ---- Items<T> on the game's collections ----
                var kids = new[] { St5Object("k1", false).transform, St5Object("k2", false).transform };
                foreach (var k in kids) made.Add(k.gameObject);
                var fromList = ModInterop.Items<Transform>(StGame.GameList(kids));
                var fromArray = ModInterop.Items<Transform>(StGame.GameArray(kids));
                Check("Items: a game List<Transform> as a plain list", fromList.Count == 2 && fromList[0] == kids[0] && fromList[1] == kids[1], fromList.Count + " items");
                Check("Items: a game Transform array as a plain list", fromArray.Count == 2 && fromArray[0] == kids[0] && fromArray[1] == kids[1], fromArray.Count + " items");
                Check("Items: null gives an empty list", ModInterop.Items<Transform>(null).Count == 0);
                var guids = new[] { new System.Guid("eccad1f5-dcf1-445f-8432-2a177628e547"), System.Guid.Empty };
                var fromGuids = ModInterop.Items<System.Guid>(StGame.GameGuidList(guids));
                Check("Items<Guid>: a game list of the game's Guids as System.Guid", fromGuids.SequenceEqual(guids), string.Join(", ", fromGuids));
                var fromSet = ModInterop.Items<int>(StGame.GameInts(new[] { 3, 5 }));
                Check("Items<int>: a game int collection (Game Pass: a struct array)", fromSet.OrderBy(x => x).SequenceEqual(new[] { 3, 5 }), string.Join(", ", fromSet));

                // ---- Components by game interface ----
                var root = St5Object("iface-root", true); made.Add(root);
                var k1 = St5Object("iface-seat", true); k1.transform.SetParent(root.transform, false);
                var k2 = St5Object("iface-basic", true); k2.transform.SetParent(root.transform, false);
                var k3 = St5Object("iface-off", false); k3.transform.SetParent(root.transform, false);
                var s1 = k1.AddComponent<SelfTestSeat>();
                ModInterop.AddComponent(k2, byName);
                ModInterop.AddComponent(k3, byName);
                k2.AddComponent<BoxCollider>();
                var active = ModInterop.Components(root, typeof(IActionEnterExitInteract));
                var all = ModInterop.Components(root, typeof(IActionEnterExitInteract), true);
                Check("Components: by game interface, active children only", active.Count == 2 && active.Any(c => ReferenceEquals(c, s1)), string.Join(", ", active.Select(c => c.GetType().Name)));
                Check("Components: with includeInactive", all.Count == 3, string.Join(", ", all.Select(c => c.GetType().Name)));
                Check("Components: a null object or type gives an empty list", ModInterop.Components(null, typeof(Collider)).Count == 0 && ModInterop.Components(root, null).Count == 0);
            }
            finally { foreach (var g in made) if (g) UnityEngine.Object.Destroy(g); }
        }

        // ================================================================== calls (main menu)

        private IEnumerator CallChecks050()
        {
            // ---- Method with Steam-style types ----
            var spawn = ModInterop.Method(typeof(NetworkPrefab), nameof(NetworkPrefab.SpawnNetworkPrefab),
                typeof(AssetReference), typeof(Action<HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
            if (spawn == null) Skip("calls: Method finds SpawnNetworkPrefab(AssetReference, Action, Vector3?, Quaternion?)", "not on this game version");
            else Check("calls: Method finds SpawnNetworkPrefab(AssetReference, Action, Vector3?, Quaternion?) by Steam-style types",
                spawn.GetParameters().Length >= 4 && spawn.GetParameters()[0].ParameterType == typeof(AssetReference), GameMethodsText(spawn));
            var setWeather = ModInterop.Method(typeof(WeatherSystem), nameof(WeatherSystem.ServerSetWeatherByIndex), typeof(int));
            if (setWeather == null) Skip("calls: a prefix of types picks the overload with defaults after them", "no ServerSetWeatherByIndex on this game version");
            else Check("calls: a prefix of types picks the overload with defaults after them (ServerSetWeatherByIndex(int) has bool and float? after)",
                setWeather.GetParameters().Length == 3 && setWeather.GetParameters().Skip(1).All(p => p.IsOptional), GameMethodsText(setWeather));
            var clamp = ModInterop.Method(typeof(Mathf), nameof(Mathf.Clamp), typeof(float), typeof(float), typeof(float));
            var raycast = ModInterop.Method(typeof(Physics), nameof(Physics.Raycast), typeof(Vector3), typeof(Vector3));
            var max = ModInterop.Method(typeof(Mathf), nameof(Mathf.Max), typeof(float[]));
            var hash = ModInterop.Method(typeof(Animator), nameof(Animator.StringToHash), typeof(string));
            var find = ModInterop.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.FindObjectOfType), typeof(Type));
            var child = ModInterop.Method(typeof(Transform), nameof(Transform.Find), typeof(string));
            var parse = ModInterop.Method(typeof(GameGuid), "Parse", typeof(string));
            var equal = ModInterop.Method(typeof(GameGuid), "op_Equality", typeof(System.Guid), typeof(System.Guid));
            Check("calls: Method finds each by Steam-style types (float, Vector3, float[], string, Type, Guid)",
                clamp != null && raycast != null && max != null && hash != null && find != null && child != null && parse != null && equal != null,
                string.Join("; ", new[] { clamp, raycast, max, hash, find, child, parse, equal }.Select(m => m == null ? "null" : GameMethodsText(m))));
            Check("calls: Method on a missing name is null, and Call(null) returns null", ModInterop.Method(typeof(Mathf), "St5NoSuchMethod") == null && ModInterop.Call(null, null) == null);

            // ---- Call: values, widening, defaults, arrays, strings, types, instances, Guids ----
            object r;
            if (clamp != null)
            {
                r = ModInterop.Call(clamp, null, 5f, 0f, 1f);
                Check("calls: Mathf.Clamp(5, 0, 1) is 1", r is float f1 && f1 == 1f, r?.ToString());
                r = ModInterop.Call(clamp, null, 5, 0, 1);
                Check("calls: ints widen to the float parameters", r is float f2 && f2 == 1f, r?.ToString());
                Check("calls: a wrong argument type throws ArgumentException", Throws<ArgumentException>(() => ModInterop.Call(clamp, null, "x", 0f, 1f)));
                Check("calls: a missing required argument throws ArgumentException", Throws<ArgumentException>(() => ModInterop.Call(clamp, null, 5f)));
                Check("calls: too many arguments throw ArgumentException", Throws<ArgumentException>(() => ModInterop.Call(clamp, null, 5f, 0f, 1f, 2f)));
            }
            if (raycast != null)
            {
                r = ModInterop.Call(raycast, null, new Vector3(0f, 50000f, 0f), Vector3.up);
                Check("calls: Physics.Raycast(Vector3, Vector3) up from far above is false", r is bool hit && !hit, r?.ToString());
            }
            if (max != null)
            {
                r = ModInterop.Call(max, null, new[] { 1f, 3f, 2f });
                Check("calls: a float[] argument (Mathf.Max) is 3", r is float f3 && f3 == 3f, r?.ToString());
            }
            if (hash != null)
            {
                r = ModInterop.Call(hash, null, "Base Layer");
                Check("calls: a string argument (Animator.StringToHash) matches a direct call", r is int h && h == Animator.StringToHash("Base Layer"), r?.ToString());
            }
            if (find != null && EventSystem.current)
            {
                r = ModInterop.Call(find, null, typeof(EventSystem));
                Check("calls: a System.Type argument (FindObjectOfType) returns the game object, castable with As", ModInterop.As<EventSystem>(r) != null, r?.GetType().Name ?? "null");
            }
            if (child != null)
            {
                var p = St5Object("call-parent", false);
                var c = St5Object("call-child", false); c.transform.SetParent(p.transform, false);
                try
                {
                    r = ModInterop.Call(child, p.transform, "st5-call-child");
                    Check("calls: an instance method (Transform.Find) on the given instance", ModInterop.As<Transform>(r) == c.transform, r?.ToString());
                    Check("calls: an instance method with a null instance throws ArgumentException", Throws<ArgumentException>(() => ModInterop.Call(child, null, "x")));
                }
                finally { UnityEngine.Object.Destroy(p); }
            }
            var g = new System.Guid("dfc882ff-731d-45e9-9095-bfcb8b343ea3");
            if (parse != null)
            {
                r = ModInterop.Call(parse, null, g.ToString());
                Check("calls: the game's Guid comes back as System.Guid (Guid.Parse)", r is System.Guid pg && pg == g, r?.GetType().Name + " " + r);
            }
            if (equal != null)
            {
                var same = ModInterop.Call(equal, null, g, g);
                var diff = ModInterop.Call(equal, null, g, System.Guid.Empty);
                Check("calls: System.Guid arguments for the game's Guid (op_Equality)", same is bool s && s && diff is bool d && !d, $"{same}, {diff}");
            }
            yield break;
        }

        private static string GameMethodsText(MethodInfo m) =>
            m.DeclaringType?.Name + "." + m.Name + "(" + string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + (p.IsOptional ? "=" : ""))) + ")";

        private static bool Throws<T>(Action a) where T : Exception
        {
            try { a(); return false; }
            catch (T) { return true; }
            catch (Exception) { return false; }
        }

        // ================================================================== calls (world, host)

        private IEnumerator CallWorldChecks050()
        {
            // ---- weather: ServerSetWeatherByIndex(int, bool, float?) ----
            var ws = UnityEngine.Object.FindObjectOfType<WeatherSystem>();
            var set = ModInterop.Method(typeof(WeatherSystem), nameof(WeatherSystem.ServerSetWeatherByIndex), typeof(int), typeof(bool), typeof(float?));
            if (!ws || set == null) Skip("calls: weather (ServerSetWeatherByIndex)", ws ? "no such method on this game version" : "no WeatherSystem");
            else
            {
                var all = ModInterop.Items<WeatherData>(ws.GetAllWeatherData());
                var now = ws.GetCurrentWeatherData();
                int orig = Enumerable.Range(0, all.Count).FirstOrDefault(i => StGame.Same(all[i], now));
                float origExpire = StFields.Try(() => StFields.WeatherExpire(ws)) ?? 0f;
                if (all.Count < 2) Skip("calls: weather", "fewer than two weathers");
                else
                {
                    int i1 = (orig + 1) % all.Count, i2 = (orig + 2) % all.Count, i3 = orig;
                    ModInterop.Call(set, ws, i1, true, 600f);
                    float? e1 = StFields.Try(() => StFields.WeatherExpire(ws));
                    Check("calls: ServerSetWeatherByIndex(i, true, 600f) sets that weather and its expiry", StGame.Same(ws.GetCurrentWeatherData(), all[i1]) && e1 == 600f, $"index {i1}, expiry {e1}");
                    ModInterop.Call(set, ws, i2, true, null);
                    float? e2 = StFields.Try(() => StFields.WeatherExpire(ws));
                    Check("calls: ServerSetWeatherByIndex(i, true, null) sets the weather with a random expiry", StGame.Same(ws.GetCurrentWeatherData(), all[i2]) && e2 != 600f, $"index {i2}, expiry {e2}");
                    ModInterop.Call(set, ws, i3);
                    Check("calls: ServerSetWeatherByIndex(i) with the defaults", StGame.Same(ws.GetCurrentWeatherData(), all[i3]));
                    ModInterop.Call(set, ws, orig, true, origExpire);
                }
            }

            // ---- spawning a car: SpawnNetworkPrefab(AssetReference, Action<HawkNetworkBehaviour>, Vector3?, Quaternion?, ...) ----
            var spawn = ModInterop.Method(typeof(NetworkPrefab), nameof(NetworkPrefab.SpawnNetworkPrefab),
                typeof(AssetReference), typeof(Action<HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
            object prefab = null;
            try { prefab = St5CarPrefab(); } catch (Exception e) { Info("calls: the car list: " + e.Message); }
            var pc = LocalPcs().FirstOrDefault();
            var chr = pc ? pc.GetPlayerCharacter() : null;
            if (spawn == null || prefab == null || !chr)
            {
                Skip("calls: spawning a car (SpawnNetworkPrefab with Vector3? and Quaternion?)", spawn == null ? "no such method" : prefab == null ? "no car prefab" : "no local player");
                yield break;
            }
            var at = chr.GetPlayerPosition() + new Vector3(0f, 3f, 12f);
            var rot = Quaternion.Euler(0f, 90f, 0f);
            HawkNetworkBehaviour car = null, car2 = null; Vector3 got = default; Quaternion gotRot = default; bool done = false, done2 = false;
            try
            {
                ModInterop.Call(spawn, null, prefab, (Action<HawkNetworkBehaviour>)(nb => { car = nb; done = true; if (nb) { got = nb.transform.position; gotRot = nb.transform.rotation; } }), at, rot, null, false);
                yield return WaitFor(() => done, 20f);
                Check("calls: SpawnNetworkPrefab with a position and rotation calls back with the car", done && car, done ? "" : "no callback in 20 s");
                if (car) Check("calls: the car is where and how it was asked", (got - at).magnitude < 0.5f && Quaternion.Angle(gotRot, rot) < 1f, $"{(got - at).magnitude:F2} m, {Quaternion.Angle(gotRot, rot):F1} deg");
                ModInterop.Call(spawn, null, prefab, (Action<HawkNetworkBehaviour>)(nb => { car2 = nb; done2 = true; }), null, null, null, false);
                yield return WaitFor(() => done2, 20f);
                Check("calls: SpawnNetworkPrefab with a null position and rotation spawns too", done2 && car2, done2 ? "" : "no callback in 20 s");
            }
            finally
            {
                foreach (var nb in new[] { car, car2 })
                {
                    if (!nb) continue;
                    var veh = nb.GetComponentInChildren<PlayerVehicle>(true);
                    try { if (veh) veh.DestroyGameObject(); else UnityEngine.Object.Destroy(nb.gameObject); }
                    catch (Exception) { UnityEngine.Object.Destroy(nb.gameObject); }
                }
            }
        }

        private static readonly string[] St5Cars = { "eccad1f5-dcf1-445f-8432-2a177628e547", "dfc882ff-731d-45e9-9095-bfcb8b343ea3" };

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object St5CarPrefab()
        {
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            if (!vm) return null;
            var refs = ModInterop.Items<AllVehiclesAssetReferences>(vm.allVehiclesAssetReferences).Where(x => x)
                .SelectMany(x => ModInterop.Items<VehicleAssetReference>(x.vehicleAssetReferences)).Where(x => x != null && x.prefab != null).ToList();
            foreach (var g in St5Cars)
            {
                var r = refs.FirstOrDefault(x => x.guidStr == g);
                if (r != null) return r.prefab;
            }
            return null;
        }

        // ================================================================== patch checks (main menu, then the world)

        private IEnumerator PatchCheckChecks050()
        {
            var asm = typeof(PlayerController).Assembly;
            var targets = new List<(string what, MethodBase m, bool sharedOnGamePass)>();
            void Add(string what, Type t, string name, bool shared)
            {
                var m = t?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).FirstOrDefault(x => x.Name == name);
                if (m == null) Skip("patchcheck: " + what, "not on this game version");
                else targets.Add((what, m, shared));
            }
            Add("LiteAchievementManager.UpdateAchievementToken (an empty body)", asm.GetType("LiteAchievementManager"), "UpdateAchievementToken", true);
            Add("Dropdown.OptionData.get_image (a one-field getter IL2CPP folds)", typeof(Dropdown.OptionData), "get_image", true);
            Add("WorldDynamicObject.UpdateChunkPosition (its own code)", asm.GetType("WorldDynamicObject"), "UpdateChunkPosition", false);
            Add("BuyableHouse.Buy (its own code)", asm.GetType("BuyableHouse"), "Buy", false);
            var results = new Dictionary<string, string>();
            var g = ModPatches.Group(this, "ST5 checks", grp =>
            {
                foreach (var (what, m, _) in targets)
                {
                    try { grp.Check(m); results[what] = null; }
                    catch (NotSupportedException e) { results[what] = e.Message; }
                }
            });
            Check("patchcheck: Check never throws anything but NotSupportedException for these", g.Active, g.ToString());
            foreach (var (what, m, shared) in targets)
            {
                results.TryGetValue(what, out var why);
                if (StGame.GamePass && shared) Check("patchcheck: Game Pass: Check refuses " + what, why != null && why.Contains("Game Pass"), why ?? "allowed");
                else Check("patchcheck: " + (StGame.GamePass ? "Game Pass" : "Steam") + ": Check allows " + what, why == null, why);
            }
            bool nullThrows = false;
            try { g.Check(null); } catch (ArgumentNullException) { nullThrows = true; }
            Check("patchcheck: Check(null) throws ArgumentNullException", nullThrows);
            yield break;
        }

        private static bool St5Prefix() => true;

        private IEnumerator PatchCheckWorldChecks050()
        {
            var t = typeof(PlayerController).Assembly.GetType("LiteAchievementManager");
            var m = t?.GetMethod("UpdateAchievementToken", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (m == null) { Skip("patchcheck: a group patching an empty method with Patch", "LiteAchievementManager isn't on this game version"); yield break; }
            var g = ModPatches.Group(this, "ST5 shared", grp => grp.Patch(m, prefix: new HarmonyMethod(typeof(SelfTest).GetMethod(nameof(St5Prefix), BindingFlags.Static | BindingFlags.NonPublic))));
            bool ours = Harmony.GetPatchInfo(m)?.Owners.Contains(g.Harmony.Id) == true;
            if (StGame.GamePass)
                Check("patchcheck: Game Pass: a group that Patches an empty method is off, with the reason, and no patch was made",
                    !g.Active && (g.Error ?? "").Contains("NotSupportedException") && !ours, $"{g}; patched {ours}");
            else
            {
                Check("patchcheck: Steam: a group that Patches the same method is on and patched it", g.Active && ours, $"{g}; patched {ours}");
                g.Harmony.UnpatchSelf();
            }
        }

        // ================================================================== Keep (main menu, then the world)

        // ---- A deleted world's slot folder is gone, mod settings included. Game Pass: the toolkit replaces the game's delete (of
        // an Xbox container) with a local one, after a backup; Steam: the game's own delete. Slot 9 is one the game's menu never
        // offers, so the test world is untouched; its folder holds only the test's own two files. ----
        private IEnumerator DeleteHookChecks050()
        {
            const int slot = 9;
            var root = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\') + "/";
            var dir = root + "GameSaves/SaveSlot_" + slot;
            var marker = dir + "/Mods/cwan.toolkitselftest/delete-hook-marker.txt";
            var slotInfo = dir + "/SlotInfo.sav";
            var backups = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root.TrimEnd('/', '\\')), "CWAN-backups");
            // Only the test's files may be there already (a run that stopped half way); anything else and the slot isn't the test's.
            if (System.IO.Directory.Exists(dir) && System.IO.Directory.GetFiles(dir, "*", System.IO.SearchOption.AllDirectories)
                    .Any(f => !f.Replace('\\', '/').EndsWith("/delete-hook-marker.txt") && !f.Replace('\\', '/').EndsWith("/SaveSlot_" + slot + "/SlotInfo.sav")))
            { Skip("deleted world: the slot's whole folder is gone", "slot 9 holds files the test didn't write"); yield break; }
            string[] Ours() => System.IO.Directory.Exists(backups) ? System.IO.Directory.GetDirectories(backups, "SaveSlot_" + slot + "-*") : new string[0];
            var before = new HashSet<string>(Ours());
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(marker));
            System.IO.File.WriteAllText(marker, "ToolkitSelfTest: the delete hook's marker");
            System.IO.File.WriteAllText(slotInfo, "ToolkitSelfTest: not a real SlotInfo.sav");

            var delete = ModInterop.Method(typeof(SaveGameManager), "DeleteSlot", typeof(int), typeof(Action));
            Check("deleted world: the game's DeleteSlot(int, Action) is found", delete != null);
            if (delete == null) yield break;
            bool done = false;
            Exception err = null;
            try { ModInterop.Call(delete, SaveGameManager.Instance, slot, (Action)(() => done = true)); }
            catch (Exception e) { err = e; }
            Check("deleted world: the game's DeleteSlot runs", err == null, err?.GetType().Name + ": " + err?.Message);
            yield return WaitFor(() => done, 2f);
            Check("deleted world: the game's delete reports done within 2 s", done);

            var made = Ours().Where(d => !before.Contains(d)).ToList();
            Check("deleted world: the slot's whole folder is gone", !System.IO.Directory.Exists(dir), dir);
            if (StGame.GamePass)
                Check("deleted world: a backup with the slot's files (the marker and SlotInfo.sav) was made first in CWAN-backups",
                    made.Count == 1 && System.IO.File.Exists(made[0] + "/Mods/cwan.toolkitselftest/delete-hook-marker.txt") && System.IO.File.Exists(made[0] + "/SlotInfo.sav"),
                    string.Join(", ", made));
            else Check("deleted world: Steam's own delete, no toolkit backup", made.Count == 0, string.Join(", ", made));
            // The test's own files: the backup it caused, and the slot folder if the delete left it.
            foreach (var d in made) try { System.IO.Directory.Delete(d, true); } catch (Exception e) { Info("deleted world: cleaning up " + d + ": " + e.Message); }
            try { if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true); }
            catch (Exception e) { Info("deleted world: cleaning up " + dir + ": " + e.Message); }
        }

        private IEnumerator KeepChecks050()
        {
            Check("keep: Keep(null) returns null", ModInterop.Keep<Sprite>(null) == null);
            Sprite Make(string name)
            {
                var tex = new Texture2D(4, 4) { name = "st5-" + name };
                var s = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
                s.name = "st5-" + name;
                return s;
            }
            _st5Kept = ModInterop.Keep(Make("kept"));
            _st5Unkept = Make("unkept");
            Check("keep: Keep returns the asset", _st5Kept != null && _st5Kept.name == "st5-kept");
            yield break;
        }

        private IEnumerator KeepWorldChecks050()
        {
            if ((object)_st5Kept == null) { Skip("keep: after a scene load", "the main-menu part didn't run"); yield break; }
            Check("keep: a kept sprite survives the world's scene load", _st5Kept != null);
            if (StGame.GamePass) Check("keep: Game Pass: a sprite held only in C# and not kept was unloaded (the test sees the problem)", _st5Unkept == null);
            else Check("keep: Steam: a sprite held only in C# survives too (Unity sees the reference)", _st5Unkept != null);
        }
    }
}
