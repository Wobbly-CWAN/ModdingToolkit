namespace ModdingToolkit
{
    /// <summary>
    /// The cwan.moddingtoolkit.players channel: the host tells the mover's PC to load the new area at once. The message is one
    /// version byte; readers ignore trailing bytes. A PC without the channel just shows the area popping in.
    /// </summary>
    internal static class MoveNet
    {
        internal const string ChannelName = "cwan.moddingtoolkit.players";
        private const byte TypePrep = 1;

        private static ModChannel channel;
        private static bool wrongSenderWarned, told;

        // Read by KitProbe.
        internal static int PrepsReceived, PrepsFailed;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            channel = NetFeature.Channel(plugin, ChannelName);
            channel.MaxMessageSize = 64;
            channel.On(TypePrep, OnPrep);
            NetFeature.SessionChanged += () => { wrongSenderWarned = false; told = false; };
        }

        internal static void SendPrep(ModPlayer player)
        {
            if (channel.ToPlayer(player, TypePrep, w => w.Write((byte)1)) != ModSendResult.Queued) PrepsFailed++;
        }

        private static void OnPrep(ModMessage msg)
        {
            if (!msg.IsFromHost)
            {
                if (!wrongSenderWarned) { wrongSenderWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[players] a move note that isn't from the host is ignored (logged once a session)"); }
                return;
            }
            var target = msg.Target;
            if (target == null || !target.IsLocal) return;
            PlayerMovesGame.NoLoadingDelay();
            PrepsReceived++;
            if (!told) { told = true; ModdingToolkitPlugin.LogSource?.LogInfo("[players] the host moved a player of this PC; loading the new area at once"); }
        }
    }
}
