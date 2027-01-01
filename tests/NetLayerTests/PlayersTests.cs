using System;
using System.Linq;
using System.Net;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    public class PlayersTests
    {
        private const string Steam = "76561197960265728";
        private const string Epic = "0002ABCDEF0123456789abcdef012345";

        [Fact]
        public void SteamIdShape()
        {
            Assert.True(IdentityRules.IsSteamId(Steam));
            foreach (var bad in new[] { "7656119796026572", "765611979602657280", "76561197960265727", "7656119796026572a", " 6561197960265728", null })
                Assert.False(IdentityRules.IsSteamId(bad), bad);
        }

        [Fact]
        public void EpicIdShape()
        {
            Assert.True(IdentityRules.IsEpicId(Epic));
            Assert.True(IdentityRules.IsEpicId(Epic.ToUpperInvariant()));
            Assert.False(IdentityRules.IsEpicId(Epic.Substring(1)));
            Assert.False(IdentityRules.IsEpicId(Epic + "0"));
            Assert.False(IdentityRules.IsEpicId("g" + Epic.Substring(1)));
            Assert.False(IdentityRules.IsEpicId(null));
        }

        [Theory]
        [InlineData("::ffff:10.0.0.177", "10.0.0.177")]
        [InlineData("10.0.0.177", "10.0.0.177")]
        [InlineData("fe80::1%3", "fe80::1")]
        public void AddressIsNormalised(string from, string to) => Assert.Equal(to, IdentityRules.Address(IPAddress.Parse(from)));

        [Fact]
        public void PinnedValues()
        {
            Assert.Equal(new[] { 0, 1, 2, 3 }, Enum.GetValues(typeof(ModPlatform)).Cast<int>().ToArray());
            Assert.Equal(new[] { "Unknown", "Steam", "Epic", "DirectIp" }, Enum.GetNames(typeof(ModPlatform)));
            Assert.Equal(Enumerable.Range(0, 18).ToArray(), Enum.GetValues(typeof(ModMoveStatus)).Cast<int>().ToArray());
            Assert.Equal(new[]
            {
                "Done", "NotAuthority", "NoCharacter", "Dead", "InCutscene", "RespawnNotAllowed", "StillSeated", "Busy",
                "TargetLeft", "NotInWorld", "Unavailable", "Failed", "NotArrived", "VehicleGone",
                "SeatTaken", "SeatRefused", "NotAVehicle", "StillLying"
            }, Enum.GetNames(typeof(ModMoveStatus)));
        }

        [Fact]
        public void SeatsKeepTheirNumbers()
        {
            Assert.Equal(new[] { 0, 1, 2 }, Enum.GetValues(typeof(ModVehicleSeat)).Cast<int>().ToArray());
            Assert.Equal(new[] { "Any", "Driver", "Passenger" }, Enum.GetNames(typeof(ModVehicleSeat)));
        }

        [Fact]
        public void FromSteamAndEpic()
        {
            Assert.Equal(Steam, ModPlatformId.From(ModPlatform.Steam, Steam).Id);
            Assert.Equal(Steam, ModPlatformId.From(ModPlatform.Steam, " " + Steam + " ").Id);
            Assert.False(ModPlatformId.From(ModPlatform.Steam, "76561197960265727").Known);
            var upper = ModPlatformId.From(ModPlatform.Epic, Epic.ToUpperInvariant());
            Assert.True(upper.Known);
            Assert.Equal(Epic.ToUpperInvariant(), upper.Id);
            Assert.True(upper.Equals(ModPlatformId.From(ModPlatform.Epic, Epic.ToLowerInvariant())));
        }

        [Theory]
        [InlineData("::ffff:10.0.0.5", "10.0.0.5")]
        [InlineData("fe80::1%3", "fe80::1")]
        [InlineData("::1", "::1")]
        [InlineData("203.0.113.7", "203.0.113.7")]
        [InlineData("0.0.0.0", "0.0.0.0")]
        public void FromDirectIp(string text, string id)
        {
            var r = ModPlatformId.From(ModPlatform.DirectIp, text);
            Assert.Equal(ModPlatform.DirectIp, r.Platform);
            Assert.Equal(id, r.Id);
        }

        [Theory]
        [InlineData("300.1.1.1")]
        [InlineData("1")]
        [InlineData("10.1")]
        [InlineData("0x0a.0.0.1")]
        [InlineData("010.0.0.1")]
        [InlineData("10.0.0.1.5")]
        [InlineData("10.0.0.")]
        [InlineData("10.0.0.5:7777")]
        [InlineData("[::1]")]
        [InlineData("::g")]
        [InlineData(" 10 .0.0.1")]
        public void FromDirectIpIsStrict(string text) => Assert.False(ModPlatformId.From(ModPlatform.DirectIp, text).Known);

        [Fact]
        public void FromNeverThrows()
        {
            Assert.False(ModPlatformId.From(ModPlatform.Unknown, Steam).Known);
            Assert.False(ModPlatformId.From((ModPlatform)9, Steam).Known);
            Assert.False(ModPlatformId.From(ModPlatform.Steam, null).Known);
            Assert.False(ModPlatformId.From(ModPlatform.Steam, "").Known);
        }

        [Fact]
        public void TryParseKey()
        {
            foreach (var key in new[] { "Steam:" + Steam, "steam:" + Steam })
            {
                Assert.True(ModPlatformId.TryParseKey(key, out var s));
                Assert.Equal(ModPlatform.Steam, s.Platform);
            }
            Assert.True(ModPlatformId.TryParseKey("DirectIp:fe80::1", out var ip));
            Assert.Equal(ModPlatform.DirectIp, ip.Platform);
            Assert.Equal("fe80::1", ip.Id);
            foreach (var bad in new[] { "1:" + Steam, "Unknown:x", "Steam", ":x", null, "Steam:" })
            {
                Assert.False(ModPlatformId.TryParseKey(bad, out var id), bad);
                Assert.False(id.Known);
            }
            foreach (var known in Samples())
            {
                Assert.True(ModPlatformId.TryParseKey(known.Key, out var back), known.Key);
                Assert.True(back.Equals(known));
            }
        }

        private static ModPlatformId[] Samples() => new[]
        {
            ModPlatformId.From(ModPlatform.Steam, Steam), ModPlatformId.From(ModPlatform.Epic, Epic),
            ModPlatformId.From(ModPlatform.DirectIp, "203.0.113.7")
        };

        [Fact]
        public void PlatformIdText()
        {
            foreach (var none in new[] { new ModPlatformId(ModPlatform.Steam, null), new ModPlatformId(ModPlatform.Steam, ""), default })
            {
                Assert.False(none.Known);
                Assert.Equal(ModPlatform.Unknown, none.Platform);
                Assert.Null(none.Id);
                Assert.Equal("", none.Key);
                Assert.Equal("unknown", none.ToString());
            }
            Assert.Equal("Steam:" + Steam, ModPlatformId.From(ModPlatform.Steam, Steam).Key);
            Assert.Equal(new[] { "Steam ID", "Epic ID", "IP address" }, Samples().Select(s => s.ToString()).ToArray());
            foreach (var s in Samples()) Assert.DoesNotContain(s.Id, s.ToString());
        }

        // A player moved clear of a piece in the instant a move verifies: the move expects them at the new spot.
        [Fact]
        public void APlayerMovedClearOfAPieceHasArrived()
        {
            var target = new V3(0, 0, 0);
            var from = new V3(0.1f, 0, 0);
            foreach (var there in new[] { new V3(3, 0, 0), new V3(0, 12, 0) })
            {
                Assert.False(MoveRules.Near(there, target));
                Assert.True(MoveRules.Near(there, MoveRules.Shifted(true, target, from, there).Value));
            }
        }

        [Fact]
        public void ItStillHasToArrive()
        {
            var target = new V3(0, 0, 0);
            Assert.Equal(target, MoveRules.Shifted(true, target, new V3(40, 0, 0), new V3(43, 0, 0)));
        }

        [Fact]
        public void BeforeTheMoveNothingChanges()
        {
            var target = new V3(0, 0, 0);
            Assert.Equal(target, MoveRules.Shifted(false, target, new V3(0.1f, 0, 0), new V3(3, 0, 0)));
        }

        [Fact]
        public void ARefusedPieceShiftsItBack()
        {
            var target = new V3(0, 0, 0);
            var feet = new V3(0.1f, 0, 0);
            var aside = new V3(3, 0, 0);
            var expected = MoveRules.Shifted(true, target, feet, aside);
            expected = MoveRules.Shifted(true, expected, aside, feet);
            Assert.True(MoveRules.Near(feet, expected.Value));
        }

        [Fact]
        public void NoPlaceStaysNoPlace() => Assert.Null(MoveRules.Shifted(true, null, new V3(0, 0, 0), new V3(3, 0, 0)));

        [Fact]
        public void Near()
        {
            var zero = new V3(0, 0, 0);
            Assert.True(MoveRules.Near(new V3(1.9f, 4.9f, 0), zero));
            Assert.False(MoveRules.Near(new V3(2.1f, 0, 0), zero));
            Assert.False(MoveRules.Near(new V3(0, 5.1f, 0), zero));
            Assert.False(MoveRules.Near(null, zero));
        }

        [Fact]
        public void TryNormalise()
        {
            float x, y, z, w;
            Assert.False(MoveRules.TryNormalise(0, 0, 0, 0, out x, out y, out z, out w));
            foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                for (int i = 0; i < 4; i++)
                {
                    var q = new float[] { 0, 0, 0, 1 };
                    q[i] = bad;
                    Assert.False(MoveRules.TryNormalise(q[0], q[1], q[2], q[3], out x, out y, out z, out w));
                }
            Assert.False(MoveRules.TryNormalise(0, 0, 0, 0.0009f, out x, out y, out z, out w));
            Assert.True(MoveRules.TryNormalise(0, 0, 0, 2, out x, out y, out z, out w));
            Assert.Equal((0f, 0f, 0f, 1f), (x, y, z, w));
            Assert.True(MoveRules.TryNormalise(0, 0, 0, 1, out x, out y, out z, out w));
            Assert.Equal((0f, 0f, 0f, 1f), (x, y, z, w));
            Assert.True(MoveRules.TryNormalise(1, 1, 1, 1, out x, out y, out z, out w));
            foreach (var v in new[] { x, y, z, w }) Assert.InRange(v, 0.5f - 1e-6f, 0.5f + 1e-6f);
        }

        [Fact]
        public void PrepOnlyForARemotePeerWithTheChannel()
        {
            Assert.False(MoveRules.ShouldSendPrep(true, true, true));
            Assert.False(MoveRules.ShouldSendPrep(false, false, false));
            Assert.False(MoveRules.ShouldSendPrep(false, true, false));   // an older toolkit
            Assert.True(MoveRules.ShouldSendPrep(false, true, true));
        }

        [Fact]
        public void TheCapLeavesRoomForANormalRespawn() =>
            Assert.True(MoveRules.ExitSeconds + MoveRules.LoadSeconds + MoveRules.VerifyRespawnSeconds <= MoveRules.MoveSeconds - 1f);

        // A text change has to update this table on purpose.
        [Fact]
        public void ReasonTexts()
        {
            const string n = "Anna";
            var table = new (string Got, string Want)[]
            {
                (MoveRules.OffThread, "Players can only be moved from the main thread."),
                (MoveRules.Broke, "That didn't work (see the log)."),   // no mod, and a step that threw
                (MoveRules.Unavailable, "Moving players doesn't work on this game version (see the log)."),
                (MoveRules.Left, "That player has left."),
                (MoveRules.NotAuthority, "Only the host can move players in an online game."),
                (MoveRules.NotInWorld, "Not in a world where players can be moved."),
                (MoveRules.BadNumber, "That position or rotation isn't a valid number."),
                (MoveRules.Busy(n, "Mod B"), "Anna is already being moved by Mod B."),
                (MoveRules.Dead(n), "Anna is dead; the game respawns them by itself."),
                (MoveRules.NoCharacter(n), "Anna has no character right now."),
                (MoveRules.InCutscene(n), "Anna is in a cutscene."),
                (MoveRules.RespawnByMode, "Respawning isn't possible in this game mode."),
                (MoveRules.RespawnHeld(n), "The game doesn't let Anna respawn right now (a job, a mission or sleeping)."),
                (MoveRules.StillSeated(n), "Anna can't leave that seat right now (it's locked, as in some jobs)."),
                (MoveRules.LeftDuring(n), "Anna left before the move finished."),
                (MoveRules.WorldChanged, "The world changed before the move finished."),
                (MoveRules.TooLong, "That took too long, so it stopped."),
                (MoveRules.NotThere(n, 37.4f), "Anna didn't arrive: the host sees them 37 m from the spot."),
                (MoveRules.NoNewCharacter(n), "Anna has no new character after 10 s."),
                (MoveRules.Name("", "7"), "Player 7"),
                (MoveRules.Name(n, "7"), "Anna"),
            };
            foreach (var row in table) Assert.Equal(row.Want, row.Got);
        }

        [Fact]
        public void KindOf()
        {
            foreach (ModMoveStatus s in Enum.GetValues(typeof(ModMoveStatus)))
            {
                var want = s == ModMoveStatus.Done ? ModCommandResult.Ran
                    : s == ModMoveStatus.Failed || s == ModMoveStatus.Unavailable || s == ModMoveStatus.NotArrived || s == ModMoveStatus.StillLying ? ModCommandResult.Failed
                    : ModCommandResult.Refused;
                Assert.Equal(want, MoveRules.KindOf(s));
            }
        }
    }
}
