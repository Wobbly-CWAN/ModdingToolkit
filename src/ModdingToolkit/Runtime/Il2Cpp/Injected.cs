// Game Pass build: the toolkit's own Unity components, injected into IL2CPP with ClassInjector. Each gets the (IntPtr)
// constructor Il2CppInterop needs. Register() injects them once, from the toolkit's Awake, before any is added. The UI
// interfaces they implement on Steam (Runtime/Mono/Interfaces.Mono.cs) are generated classes here, so they're named at
// registration instead, with IEventSystemHandler (ExecuteEvents finds handlers through it).
// The injector registers every instance method with IL2CPP. One whose signature has a managed-only class is skipped with a
// warning, and a managed value type (an enum of ours) gets an IL2CPP signature it can't have. IL2CPP only ever calls the
// Unity messages and interface methods; the toolkit calls the rest from managed code. So every method of an injected type
// whose signature isn't IL2CPP's is [HideFromIl2Cpp] (review-fable/injscan finds them; none left).
global using HideFromIl2CppAttribute = Il2CppInterop.Runtime.Attributes.HideFromIl2CppAttribute;
using System;
using Il2CppInterop.Runtime.Injection;
using UnityEngine.EventSystems;

namespace ModdingToolkit
{
    internal sealed partial class ButtonRowFit { public ButtonRowFit(IntPtr p) : base(p) { } }
    internal sealed partial class ConsoleBehaviour { public ConsoleBehaviour(IntPtr p) : base(p) { } }
    internal sealed partial class DebugBehaviour { public DebugBehaviour(IntPtr p) : base(p) { } }
    internal sealed partial class InteractComponent
    {
        public InteractComponent(IntPtr p) : base(p) { }

        // ActionInteract's own prompt. base.GetInteractString would call the generated proxy, which goes through
        // il2cpp_runtime_invoke: that dispatches virtually, back into this override, until the stack overflows (the
        // first Game Pass world run, 2026-12-19). GameCalls runs ActionInteract's native code directly instead.
        [HideFromIl2Cpp]
        private string BaseInteractString(PlayerController playerController) => GameCalls.ActionInteractString(this, playerController);

        // The use. ActionInteract.RequestEnter calls OnInteract through the vtable right after raising onInteract, so this
        // override runs at the same point as Steam's onInteract handler. A handler on onInteract never ran here: RequestEnter
        // reached the component (the interactor stamped its request time), the event held one handler, and invoking the event
        // directly didn't reach it either, while the same converted Action<PlayerController> invoked on its own did (EasyButtons'
        // Game Pass runs, 2026-12-19). Most likely cause: injected classes lacked IL2CPP's has_references flag, so the delegate
        // only the inherited field held was freed; Reg now sets it. The override stays: it's simpler. The interop makes
        // OnInteract public.
        public override void OnInteract(PlayerController playerController) => Used(playerController);

        [HideFromIl2Cpp]
        internal void HookUse() { }
    }
    internal sealed partial class KitRowHover { public KitRowHover(IntPtr p) : base(p) { } }
    internal sealed partial class KitRowPress { public KitRowPress(IntPtr p) : base(p) { } }
    internal sealed partial class KitScroll { public KitScroll(IntPtr p) : base(p) { } }
    internal sealed partial class MenuRunner { public MenuRunner(IntPtr p) : base(p) { } }
    internal sealed partial class ModButtonHook { public ModButtonHook(IntPtr p) : base(p) { } }
    internal sealed partial class ModsWindowGuard { public ModsWindowGuard(IntPtr p) : base(p) { } }
    internal sealed partial class ModsWindowView { public ModsWindowView(IntPtr p) : base(p) { } }
    internal sealed partial class NotifyInputBehaviour { public NotifyInputBehaviour(IntPtr p) : base(p) { } }
    internal sealed partial class NotifyView { public NotifyView(IntPtr p) : base(p) { } }

    internal static class Injected
    {
        private static bool done;

        internal static void Register()
        {
#if SAVEGATE_FAULT_REGISTER
            throw new InvalidOperationException("SaveGate fault build: register");
#else
            if (done) return;
            done = true;
            Reg<ButtonRowFit>();
            Reg<ConsoleBehaviour>();
            Reg<DebugBehaviour>();
            Reg<InteractComponent>();
            Reg<KitRowHover>(typeof(IPointerEnterHandler), typeof(IPointerExitHandler));
            Reg<KitRowPress>(typeof(ISubmitHandler), typeof(IPointerClickHandler));
            Reg<KitScroll>(typeof(IUIRightMove));
            Reg<MenuRunner>();
            Reg<ModButtonHook>(typeof(ISelectHandler), typeof(IUIMove));
            Reg<ModsWindowGuard>();
            Reg<ModsWindowView>();
            Reg<NotifyInputBehaviour>();
            Reg<NotifyView>();
#endif
        }

        // One type at a time: a type that fails is logged, and its feature reports itself off when it can't add the component.
        // Each gets the has-references repair (GameClasses.MarkReferences): ModsWindowView and InteractComponent inherit game
        // fields (UIElement's onShow and hideCoroutine, ActionInteract's onInteract) that would otherwise point at freed objects.
        private static void Reg<T>(params Type[] interfaces) where T : class
        {
            try
            {
                if (!ClassInjector.IsTypeRegisteredInIl2Cpp<T>())
                {
                    if (interfaces.Length == 0) ClassInjector.RegisterTypeInIl2Cpp<T>();
                    else
                    {
                        var all = new Type[interfaces.Length + 1];
                        all[0] = typeof(IEventSystemHandler);
                        Array.Copy(interfaces, 0, all, 1, interfaces.Length);
                        ClassInjector.RegisterTypeInIl2Cpp<T>(new RegisterTypeOptions { Interfaces = all });
                    }
                }
                GameClasses.MarkReferences(typeof(T));
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("Registering " + typeof(T).Name + " with IL2CPP failed: " + e); }
        }
    }
}
