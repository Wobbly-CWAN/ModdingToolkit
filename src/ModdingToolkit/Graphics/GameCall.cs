using System;

namespace ModdingToolkit
{
    internal static class GameCall
    {
        /// <summary>The game lacks what the call uses (a game update renamed or removed it): it fails every time, so stop trying.</summary>
        internal static bool Missing(Exception e) =>
            e is MissingMemberException || e is TypeLoadException || e is TypeInitializationException || e is BadImageFormatException;
    }
}
