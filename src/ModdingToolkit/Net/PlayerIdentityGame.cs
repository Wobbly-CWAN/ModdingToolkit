using System;
using System.Runtime.CompilerServices;

namespace ModdingToolkit
{
    internal static class PlayerIdentityGame
    {
        // The only method that names CrossPlayPlatform: game 0.9.6.5 has no such type, so only this one fails to compile there.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string PlatformName(object controller)
        {
            var v = ((PlayerController)controller).GetCrossPlayPlatform();
            if (v == CrossPlayPlatform.None) return "";
            return Enum.IsDefined(typeof(CrossPlayPlatform), v) ? v.ToString() : "";
        }
    }
}
