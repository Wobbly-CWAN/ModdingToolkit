using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModdingToolkit
{
    /// <summary>Which of a mod's embedded files holds the shaders for a Unity version. No Unity types: the offline tests
    /// compile it.</summary>
    internal static class BundlePick
    {
        /// <summary>"2022.3" of "2022.3.62f2".</summary>
        internal static string Short(string unityVersion) => string.Join(".", (unityVersion ?? "").Split('.').Take(2).ToArray());

        /// <summary>The resource to load: one for this exact version, else for its major.minor, else the plain one; null: none.
        /// Names are matched on their end.</summary>
        internal static string Pick(IList<string> resources, string unityVersion)
        {
            foreach (var file in new[] { "shaders." + unityVersion + ".bundle", "shaders." + Short(unityVersion) + ".bundle", "shaders.bundle" })
                foreach (var name in resources)
                    if (name.EndsWith(file, StringComparison.Ordinal)) return name;
            return null;
        }

        /// <summary>Whether there is a shader file at all, for whichever version.</summary>
        internal static bool Any(IList<string> resources) => resources.Any(n => Regex.IsMatch(n, @"shaders(\.[0-9][0-9a-z.]*)?\.bundle$"));
    }
}
