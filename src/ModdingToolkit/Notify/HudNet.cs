using System;
using System.Runtime.CompilerServices;

namespace ModdingToolkit
{
    /// <summary>
    /// <see cref="ModHud"/> for another PC's player, on the toolkit's own channel. The rules are <see cref="HudBook"/>'s.
    /// <list type="bullet">
    /// <item>1 State, host to player: uint seq, byte flags (1 card, 2 left, 4 passed), string text, string details, float seconds.</item>
    /// <item>2 Answer, to the host: uint seq, byte (1 taken, 2 can't draw).</item>
    /// <item>3 Ask, to the host: nothing. "I've just loaded a world."</item>
    /// </list>
    /// Readers ignore bytes they don't know. Delivery isn't ordered or sure: State is the whole picture, and it's repeated.
    /// The channel is opened only where the display works, so a game where it can't looks like a toolkit without it.
    /// </summary>
    internal static class HudNet
    {
        internal const string ChannelName = "cwan.moddingtoolkit.hud";
        private const byte TState = 1, TAnswer = 2, TAsk = 3;
        private const string HostGuid = "";

        private static ModChannel chan;
        private static HudBook.Host host;
        private static HudBook.Guest guest;

        /// <summary>For the two-PC test: this PC neither takes nor answers the host's messages.</summary>
        internal static bool Deaf;

        internal static bool Ready => chan != null;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            host = new HudBook.Host(() => HudFeature.Now, SendState, player => ((ModPlayer)player).IsValid);
            guest = new HudBook.Guest(() => HudFeature.Now,
                (player, card) =>
                {
                    var p = (ModPlayer)player;
                    if (card == null) HudFeature.Drop(p.GameController, HudFeature.FromHost);
                    else HudFeature.Put(p.GameController, HudFeature.FromHost, card, HostGuid);
                },
                (player, moment) => HudFeature.Retime(((ModPlayer)player).GameController, HudFeature.FromHost, moment));
            var c = NetFeature.Channel(plugin, ChannelName);
            c.On(TState, OnState);
            c.On(TAnswer, OnAnswer);
            c.On(TAsk, OnAsk);
            NetFeature.SessionChanged += OnSession;
            WorldEvents.LoadedHandlers += _ => Ask();
            chan = c;
        }

        // ---- host ----

        internal static ModHudReach CanShow(ModPlayer player)
        {
            if (!Ready) return ModHudReach.No;
            var reach = NetFeature.Reach(chan, player);
            return reach == ModHudReach.Yes && host.Blocked(player.NetworkId) ? ModHudReach.No : reach;
        }

        internal static ModSendResult Show(ModPlayer player, HudBook.Card card, string guid)
        {
            if (!Ready) return ModSendResult.Failed;
            var why = Why(player);
            if (why != ModSendResult.Queued) return why;
            return host.Show(player.NetworkId, player, guid, card) ? ModSendResult.Queued : ModSendResult.Failed;
        }

        internal static ModSendResult Clear(ModPlayer player, string guid)
        {
            if (!Ready) return ModSendResult.Failed;
            var why = Why(player);
            if (why == ModSendResult.Queued) host.Clear(player.NetworkId, guid);
            return why;
        }

        // Why nothing can go to this player's PC, with the answers ModChannel.ToPlayer gives; Queued when it can.
        private static ModSendResult Why(ModPlayer player)
        {
            if (!NetFeature.Ready || !NetFeature.InSession()) return ModSendResult.NoSession;
            if (!NetFeature.IsAuthority()) return ModSendResult.NotAuthority;
            if (!player.IsValid) return ModSendResult.NoPeer;
            switch (NetFeature.Seen(chan, player))
            {
                case HudBook.Peer.Ready: return ModSendResult.Queued;
                case HudBook.Peer.Pending: return ModSendResult.NotReadyYet;
                case HudBook.Peer.NoToolkit: return ModSendResult.NoToolkit;
                case HudBook.Peer.NoChannel: return ModSendResult.NoChannel;
                default: return ModSendResult.NoPeer;
            }
        }

        private static void SendState(object player, HudBook.State s) => chan.ToPlayer((ModPlayer)player, TState, w =>
        {
            w.Write(s.Seq); w.Write(s.Flags); w.Write(s.Text); w.Write(s.Details); w.Write(s.Seconds);
        });

        // Only that player's PC answers for them.
        private static Func<object, bool> From(ModMessage m)
        {
            uint connection = m.From.ConnectionId;
            return player => Net.PeerOf((ModPlayer)player)?.ConnectionId == connection;
        }

        private static void OnAnswer(ModMessage m)
        {
            if (m.From == null || !Net.IsAuthority) return;
            var r = m.Reader;
            uint seq = r.ReadUInt32();
            host.Answer(seq, r.ReadByte(), From(m));
        }

        private static void OnAsk(ModMessage m)
        {
            if (m.From == null || !Net.IsAuthority) return;
            host.Ask(From(m));
        }

        // ---- the joined PC ----

        private static void OnState(ModMessage m)
        {
            if (Deaf || m.From == null || !m.IsFromHost) return;
            var target = m.Target;
            if (target == null || !target.IsLocal || !target.IsValid) return;   // no character yet: the host repeats
            var r = m.Reader;
            var s = new HudBook.State { Seq = r.ReadUInt32(), Flags = r.ReadByte() };
            s.Text = HudFeature.Arrived(r.ReadString(), HudBook.MaxText);
            s.Details = HudFeature.Arrived(r.ReadString(), HudBook.MaxDetails);
            s.Seconds = r.ReadSingle();
            byte answer = guest.Receive(target.NetworkId, target, s, WorldEvents.Loading || WorldEvents.Unloading,
                !HudFeature.Broken(target.GameController));
            if (answer != 0) Answer(s.Seq, answer);
        }

        private static void Answer(uint seq, byte result) => chan.ToHost(TAnswer, w => { w.Write(seq); w.Write(result); });

        private static void Ask()
        {
            if (!Deaf && NetFeature.IsOnlineClient()) chan.ToHost(TAsk, w => { });
        }

        /// <summary>Drawing failed for a player of this PC: the host hears of it.</summary>
        internal static void CantDraw(object controller)
        {
            if (!Ready || !NetFeature.IsOnlineClient()) return;
            var key = GameRef.Key(controller);
            if (guest.Last(player => ReferenceEquals(GameRef.Key(((ModPlayer)player).GameController), key), out uint seq))
                Answer(seq, HudBook.CantDraw);
        }

        // ---- upkeep ----

        internal static void Tick()
        {
            if (Ready && host.Count > 0) host.Tick();
        }

        internal static void Unloading()
        {
            if (!Ready) return;
            host.Unload();
            guest.Unload();
        }

        private static void OnSession()
        {
            host.Reset();
            guest.Reset();
            HudFeature.DropAll(HudFeature.FromHost);   // also what covers the host leaving
        }
    }
}
