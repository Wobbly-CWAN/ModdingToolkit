// Game Pass stand-in for Mono/SelfTest048r.cs: its probe handler is a managed (HawkNetReader, HawkRPCInfo) delegate, which
// Il2CppInterop can't convert (HawkRPCInfo is an 8-byte struct with a reference field). SelfTest048g.cs makes the same
// checks on a game handler on both editions.
using System.Collections;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator RpcChecks048()
        {
            Skip("rpc: the managed probe handler's checks (SelfTest048g covers them with a game handler)", "Game Pass: a managed RPC handler can't be registered");
            yield break;
        }
    }
}
