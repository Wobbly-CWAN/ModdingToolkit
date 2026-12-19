// Steam build: game fields by name, through Harmony and reflection as before. Runtime/Il2Cpp/GameMembers.Il2Cpp.cs reads the
// interop properties Il2CppInterop makes of every game field, behind the same names.
using System;
using System.Reflection;
using HarmonyLib;

namespace ModdingToolkit
{
    /// <summary>Field lookups on game types (a FieldInfo, or null when the game has no such field).</summary>
    internal static class GameMembers
    {
        /// <summary>AccessTools.Field: the type and its bases, any visibility.</summary>
        internal static FieldInfo Field(Type type, string name) => AccessTools.Field(type, name);
        /// <summary>AccessTools.DeclaredField: the type itself, any visibility.</summary>
        internal static FieldInfo DeclaredField(Type type, string name) => AccessTools.DeclaredField(type, name);
        /// <summary>Type.GetField with these flags; null for a null type.</summary>
        internal static FieldInfo Field(Type type, string name, BindingFlags flags) => type?.GetField(name, flags);
    }

    /// <summary>
    /// A game field read and written as <c>field[owner]</c>. Mono: Harmony's FieldRefAccess. Throws MissingFieldException
    /// when the type doesn't declare the field, so a feature's start fails before it patches anything (D50).
    /// </summary>
    internal sealed class GameField<TOwner, T> where TOwner : class
    {
        private readonly AccessTools.FieldRef<TOwner, T> r;

        internal GameField(string name)
        {
            if (AccessTools.DeclaredField(typeof(TOwner), name) == null) throw new MissingFieldException(typeof(TOwner).Name, name);
            r = AccessTools.FieldRefAccess<TOwner, T>(name);
        }

        internal T this[TOwner owner] { get => r(owner); set => r(owner) = value; }
    }
}
