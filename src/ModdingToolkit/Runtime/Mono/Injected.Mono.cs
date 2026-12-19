// Steam build: nothing to inject. Same name as Runtime/Il2Cpp/Injected.cs, so shared code calls it on both editions.
namespace ModdingToolkit
{
    internal static class Injected { internal static void Register() { } }

    internal sealed partial class InteractComponent
    {
        // ActionInteract's own prompt. Game Pass can't call base here (Runtime/Il2Cpp/Injected.cs).
        private string BaseInteractString(PlayerController playerController) => base.GetInteractString(playerController);
    }

    /// <summary>Marks a method of an injected component that IL2CPP never calls (Runtime/Il2Cpp/Injected.cs). No effect on Mono.</summary>
    [System.AttributeUsage(System.AttributeTargets.Method | System.AttributeTargets.Property)]
    internal sealed class HideFromIl2CppAttribute : System.Attribute { }
}
