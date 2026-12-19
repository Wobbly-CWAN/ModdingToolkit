namespace ModdingToolkit
{
    /// <summary>
    /// The game's interact action, for a <see cref="ModInteractable"/>. It derives from the game's own ActionInteractBasic
    /// (the same on 0.9.6.5 to 1.2), because ActionInteract's OnInteract is protected: overriding it would need the
    /// publicized access, which the real DLLs refuse. The use runs from the public onInteract event instead, which
    /// ActionInteract.RequestEnter raises first, then OnInteract (empty here; on Game Pass the use, see HookUse), then
    /// ServerFailedRequest, which clears the interactor's pending request: so the use must never throw (InteractFeature.Use
    /// catches everything).
    /// Only NoInlining methods in <see cref="InteractFeature"/> name this type, and its Init makes one first, so a game
    /// update that changes these classes switches only ModInteract off.
    /// </summary>
    internal sealed partial class InteractComponent : ActionInteractBasic
    {
        internal ModInteractable Handle;

        internal void Used(PlayerController playerController) => InteractFeature.Use(Handle, playerController);

        // A Unity message: runs when the target (or this component) is destroyed, if it was ever active.
        private void OnDestroy() => InteractFeature.ComponentDestroyed(Handle);

        public override bool IsAvaliableToEnter(PlayerController playerController) => enabled && InteractFeature.Offered(Handle, playerController);

        public override string GetInteractString(PlayerController playerController) =>
            InteractFeature.PromptFor(Handle, playerController) ?? BaseInteractString(playerController);
    }
}
