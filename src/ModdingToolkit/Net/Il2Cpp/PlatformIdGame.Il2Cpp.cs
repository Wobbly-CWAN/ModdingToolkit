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

        internal static ModPlatformId Read(object connection)
        {
            var e = ModInterop.As<EOSConnection>(connection);
            if (e == null) return default;
            var remote = GameMembers.Field(typeof(EOSConnection), "remoteUserId");
            return IdentityRules.From(ModPlatform.Epic, remote?.GetValue(e)?.ToString());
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
            return IdentityRules.From(ModPlatform.Epic, product?.ToString());
        }
    }
}
