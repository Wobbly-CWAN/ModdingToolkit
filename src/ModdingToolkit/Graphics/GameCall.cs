using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ModdingToolkit
{
    internal static class GameCall
    {
        /// <summary>The game lacks what the call uses (a game update renamed or removed it): it fails every time, so stop trying.</summary>
        internal static bool Missing(Exception e) =>
            e is MissingMemberException || e is TypeLoadException || e is TypeInitializationException || e is BadImageFormatException;
    }

    /// <summary>Keys game objects by reference: a destroyed UnityEngine.Object stays findable (and removable).</summary>
    internal sealed class ReferenceComparer : IEqualityComparer<object>
    {
        internal static readonly ReferenceComparer Instance = new ReferenceComparer();
        public new bool Equals(object a, object b) => ReferenceEquals(a, b);
        public int GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
    }
}
