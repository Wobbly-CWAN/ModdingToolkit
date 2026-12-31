using System.Reflection;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// An image for menu rows and root entries. Make each icon once, in a static field, not in a build callback: an icon
    /// loads its picture the first time it's drawn and keeps it. No implicit conversions. A picture that can't load draws an
    /// empty slot and logs one line; <see cref="Error"/> says why.
    /// </summary>
    public sealed class ModIcon
    {
        internal enum Source { Game, Png, Resource, File, Sprite }

        internal readonly Source From;
        internal readonly string Name;          // sprite name, resource name or relative path
        internal readonly Assembly Assembly;
        internal byte[] Png;
        internal Sprite Loaded;
        internal bool Tried;
        internal string Why;

        internal ModIcon(Source from, string name, Assembly assembly, byte[] png, Sprite sprite)
        {
            From = from; Name = name; Assembly = assembly; Png = png; Loaded = sprite;
            KitIcons.Made(this);
        }

        /// <summary>An icon that uses one of the game's own sprites, found by name.</summary>
        /// <remarks>
        /// <para>
        /// Make it once, in a field. The sprite is looked up when the icon is first drawn or <see cref="Sprite"/> is first read, so this call works in <c>Awake</c> too.
        /// Names are case-sensitive and can differ between game versions. To see the names the game has loaded, log them from inside a world, as in the example.
        /// </para>
        /// <para>
        /// While no loaded sprite has the name, the icon's slot stays empty and <see cref="Error"/> says why. For a menu row, the log also gets one line.
        /// The game loads more sprites with each world, and the toolkit looks again after a scene change.
        /// </para>
        /// </remarks>
        /// <param name="spriteName">The sprite's name. Null or empty never matches.</param>
        /// <returns>The icon. Never null.</returns>
        /// <example><code>
        /// foreach (var sprite in UnityEngine.Resources.FindObjectsOfTypeAll&lt;UnityEngine.Sprite&gt;())
        ///     Logger.LogInfo(sprite.name);
        /// </code></example>
        /// <example><code>
        /// private static readonly ModIcon Star = ModIcon.Game("name from your log");
        /// </code></example>
        public static ModIcon Game(string spriteName) => new ModIcon(Source.Game, spriteName ?? "", null, null, null);

        /// <summary>A PNG (or JPG) file's bytes.</summary>
        public static ModIcon FromPng(byte[] png) => new ModIcon(Source.Png, "png", null, png, null);

        /// <summary>A PNG embedded in <paramref name="assembly"/> (<c>typeof(MyPlugin).Assembly</c>), by its manifest resource name.</summary>
        public static ModIcon FromResource(Assembly assembly, string resourceName) => new ModIcon(Source.Resource, resourceName ?? "", assembly, null, null);

        /// <summary>A PNG file next to <paramref name="assembly"/>'s DLL (<c>typeof(MyPlugin).Assembly</c>), by its path relative to that folder.</summary>
        public static ModIcon FromFile(Assembly assembly, string relativePath) => new ModIcon(Source.File, relativePath ?? "", assembly, null, null);

        /// <summary>A sprite you made or found yourself.</summary>
        public static ModIcon FromSprite(Sprite sprite) => new ModIcon(Source.Sprite, sprite ? sprite.name : "sprite", null, null, sprite);

        /// <summary>The picture, loaded now if it wasn't (main thread only); null when it can't load.</summary>
        public Sprite Sprite => KitIcons.Load(this);

        /// <summary>Why the picture couldn't load; null when it loaded or hasn't been tried.</summary>
        public string Error => Why;

        public override string ToString() => $"icon {From} '{Name}'{(Why != null ? " (" + Why + ")" : "")}";
    }
}
