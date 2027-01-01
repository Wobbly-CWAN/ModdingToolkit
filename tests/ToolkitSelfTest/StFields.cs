// The game's private fields the checks read, as plain C#: Game Pass's interop makes them public properties, and the Steam
// build compiles against publicized game assemblies with IgnoresAccessChecksTo (WobblyCWAN.Sdk). A name lookup would find
// nothing on Game Pass (analyzer CWAN006). Each read is its own NoInlining method, called through Try: a field missing on an
// older game throws MissingFieldException at that call, and Try turns it into null, as the reflection lookups did.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    internal static class StFields
    {
        internal static T? Try<T>(Func<T> read) where T : struct
        {
            try { return read(); }
            catch (MissingMemberException) { return null; }
        }

        internal static T TryRef<T>(Func<T> read) where T : class
        {
            try { return read(); }
            catch (MissingMemberException) { return null; }
        }

        // ---- graphics and cameras ----
        [MethodImpl(MethodImplOptions.NoInlining)] internal static bool Reflections(SaveGraphicsData d) => d.bReflections;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static Vector3 ShakeOffset(GameplayCamera c) => c.shakeOffset;

        // ---- the ragdoll (no state lock on 0.9.6.5) ----
        [MethodImpl(MethodImplOptions.NoInlining)] internal static bool RagdollLocked(RagdollController r) => r.IsRagdollStateLocked();

        // ---- vehicles ----
        [MethodImpl(MethodImplOptions.NoInlining)] internal static bool KnockoutAtSpeed(ActionEnterExitInteract a) => a.bKnockoutPlayerIfGoingFast;

        // ---- the interactor ----
        /// <summary>The action the interactor holds (a game interface), as the object itself.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] internal static object Nearby(PlayerControllerInteractor it) => StGame.Real(it.nearbyAction);
        [MethodImpl(MethodImplOptions.NoInlining)] internal static bool Requesting(PlayerControllerInteractor it) => it.bRequestEnterExit;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static float ScanTime(PlayerControllerInteractor it) => it.updateActionsTime;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static bool HasRewiredPlayer(PlayerControllerInteractor it) => it.player != null;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static bool HasUi(PlayerControllerInteractor it) => it.playerBasedUI;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static bool InputEnabled(PlayerControllerInteractor it) => it.bInteratorInputEnabled;

        // ---- the map ----
        [MethodImpl(MethodImplOptions.NoInlining)] internal static List<MinimapIcon> Icons(MinimapIconRenderer r) => StGame.Items(r.icons);
        [MethodImpl(MethodImplOptions.NoInlining)] internal static string Title(MinimapIconMapInfo info) => info.title;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static UnityEngine.Object InfoData(MinimapIcon i) => i.infoData;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static int Area(MinimapIcon i) => i.areaHashCode;

        // ---- the local player's RPCs (their indexes on its network object) ----
        [MethodImpl(MethodImplOptions.NoInlining)] internal static byte RpcClientSetPlatformId(PlayerController pc) => pc.RPC_CLIENT_SET_PLATFORM_ID;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static byte RpcServerSetPlatformId(PlayerController pc) => pc.RPC_SERVER_SET_PLATFORM_ID;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static string PlatformUserId(PlayerController pc) => pc.PlatformUserId;

        // ---- prompts ----
        [MethodImpl(MethodImplOptions.NoInlining)] internal static UIPlayerBasedPromptBasicPrompt BasicPrompt(UIPlayerBasedPromptCanvas c) => c.basicPrompt;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static HorizontalOrVerticalLayoutGroup ButtonRow(UIPlayerBasedPromptBasicPrompt b) => b.buttonLayout;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static TMP_Text PromptTitle(UIPlayerBasedPromptBasicPrompt b) => b.titleText;

        // ---- 0.5.0: a game base class's field initialiser, and the weather's expiry ----
        [MethodImpl(MethodImplOptions.NoInlining)] internal static object AllowedToInteract(ActionInteractBasic a) => a.isAllowedToInteract;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static float WeatherExpire(WeatherSystem w) => w.weatherExpire;
    }
}
