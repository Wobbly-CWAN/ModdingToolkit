using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>A spawn point of our own, for the game's respawn. Whoever asks for it destroys it.</summary>
    internal static class SpawnPoints
    {
        /// <summary>Null when the component can't be added; nothing is left behind then.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static PlayerCharacterSpawnPoint Make(string name, Vector3 position, Quaternion rotation)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(position, rotation);
            var point = ModInterop.AddComponent<PlayerCharacterSpawnPoint>(go);
            if (point == null) UnityEngine.Object.Destroy(go);
            return point;
        }
    }
}
