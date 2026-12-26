// Game Pass build: the ID a connection carries (EOS only: Game Pass has no Steam or direct-IP connections), and this PC's own
// account. Net/Mono/PlatformIdGame.Mono.cs has the same members.
using System;
using System.Linq;
using System.Reflection;
using HawkNetworking;

namespace ModdingToolkit
{
    internal static class PlatformIdGame
    {
        private static bool epicMissing;

        /// <summary><paramref name="none"/>: this kind of connection carries no platform ID.</summary>
        internal static ModPlatformId Read(object connection, out bool none)
        {
            none = false;
            var e = ModInterop.As<EOSConnection>(connection);
            if (e == null)
            {
                // The host's own stand-in. The wrapper's CLR type doesn't tell; the game's type does.
                none = (connection as Il2CppSystem.Object)?.GetIl2CppType().FullName == "HawkNetworking.HawkConnection";
                return default;
            }
            var remote = GameMembers.Field(typeof(EOSConnection), "remoteUserId");
            // an interop object's ToString through `object` is the CLR type name; Il2CppSystem.Object's is the game's
            return IdentityRules.From(ModPlatform.Epic, (remote?.GetValue(e) as Il2CppSystem.Object)?.ToString());
        }

        internal static ModPlatformId OwnSteam() => default;

        internal static ModPlatformId OwnEpic()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            var eos = assemblies.FirstOrDefault(a => a.GetName().Name == "EOS");
            var users = eos?.GetType("EOSUserInterface");
            var local = users?.GetProperty("LocalUser", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (local == null)
            {
                if (!epicMissing)
                {
                    epicMissing = true;
                    ModdingToolkitPlugin.LogSource?.LogInfo("[players] no EOS user interface here, so this PC's Epic ID reads unknown. Assemblies with EOS in the name: "
                        + string.Join(", ", assemblies.Select(a => a.GetName().Name).Where(n => n.IndexOf("EOS", StringComparison.OrdinalIgnoreCase) >= 0).ToArray()));
                }
                return default;
            }
            var user = local.GetValue(null, null);
            var product = user?.GetType().GetProperty("ProductId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(user, null);
            // an interop object's ToString through `object` is the CLR type name; Il2CppSystem.Object's is the game's
            return IdentityRules.From(ModPlatform.Epic, (product as Il2CppSystem.Object)?.ToString());
        }
    }
}
