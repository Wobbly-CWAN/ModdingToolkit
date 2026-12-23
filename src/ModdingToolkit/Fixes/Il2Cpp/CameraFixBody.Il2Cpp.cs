// Game Pass: the game's code is native, so there is no IL to check. The fields are checked by GameField, the behaviour by the probe.
using System.Reflection;

namespace ModdingToolkit
{
    internal static class CameraFixBody
    {
        internal static bool Check(MethodBase m, out string why)
        {
            why = null;
            ModdingToolkitPlugin.LogSource?.LogInfo("[game fixes] vehicle camera: no IL on Game Pass, the behaviour check decides");
            return true;
        }
    }
}
