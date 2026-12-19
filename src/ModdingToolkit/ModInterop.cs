using System;

namespace ModdingToolkit
{
    /// <summary>
    /// Conversions between the game's types and .NET's, so one mod source builds for Steam and Game Pass. On Steam (Mono) the
    /// game uses .NET's own types and every conversion here returns its argument. On Game Pass (IL2CPP) the game's types are
    /// the interop copies (<c>Il2CppSystem.Guid</c>), and these convert. <c>GameGuid</c> is WobblyCWAN.Sdk's alias for the
    /// game's Guid type in the edition being built.
    /// </summary>
    public static class ModInterop
    {
        /// <summary>The game's Guid as a <see cref="Guid"/>. The same value on Steam.</summary>
        public static Guid ToGuid(this GameGuid guid) => GameGuids.ToGuid(guid);

        /// <summary>A <see cref="Guid"/> as the game's Guid, for a game method, field or event. The same value on Steam.</summary>
        public static GameGuid ToGame(this Guid guid) => GameGuids.ToGame(guid);
    }
}
