using System.Collections.Generic;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    /// <summary>The arguments of the console's connect, host and transport commands (DirectIpArgs).</summary>
    public class DirectIpTests
    {
        private static string Connect(params string[] args)
        {
            string err = DirectIpArgs.ParseConnect(args, out string host, out bool isIp, out int port, out int? slot);
            return err != null ? "error" : $"{host}|{(isIp ? "ip" : "name")}|{port}|{(slot.HasValue ? slot.Value.ToString() : "-")}";
        }

        private static string Host(params string[] args)
        {
            string err = DirectIpArgs.ParseHost(args, out int port, out int? slot);
            return err != null ? "error" : $"{port}|{(slot.HasValue ? slot.Value.ToString() : "-")}";
        }

        [Theory]
        [InlineData("10.0.0.45:27015", "10.0.0.45|ip|27015|-")]
        [InlineData("10.0.0.45", "10.0.0.45|ip|27015|-")]
        [InlineData("010.000.0.45:8080", "10.0.0.45|ip|8080|-")]
        [InlineData("MyServer.DuckDNS.org:27016", "myserver.duckdns.org|name|27016|-")]
        [InlineData("myserver.duckdns.org.", "myserver.duckdns.org|name|27015|-")]
        [InlineData("localhost:1", "localhost|name|1|-")]
        [InlineData("localhost:65535", "localhost|name|65535|-")]
        public void OneArgument(string arg, string expected) => Assert.Equal(expected, Connect(arg));

        [Fact] public void EndpointThenSlot() => Assert.Equal("10.0.0.45|ip|27015|3", Connect("10.0.0.45:27015", "3"));
        [Fact] public void SpaceForTheColon() => Assert.Equal("10.0.0.45|ip|27016|-", Connect("10.0.0.45", "27016"));
        [Fact] public void SpaceForTheColonThenSlot() => Assert.Equal("10.0.0.45|ip|27016|2", Connect("10.0.0.45", "27016", "2"));
        [Fact] public void ASmallNumberAfterABareHostIsTheSlot() => Assert.Equal("10.0.0.45|ip|27015|4", Connect("10.0.0.45", "4"));

        [Theory]
        [InlineData("")]
        [InlineData(":27015")]
        [InlineData("10.0.0.45:")]
        [InlineData("10.0.0.45:0")]
        [InlineData("10.0.0.45:65536")]
        [InlineData("10.0.0.45:-1")]
        [InlineData("10.0.0.45:http")]
        [InlineData("10.0.0.256")]
        [InlineData("10.0.0")]
        [InlineData("10.0.0.0.1")]
        [InlineData("1")]
        [InlineData("0.0.0.0")]
        [InlineData("255.255.255.255")]
        [InlineData("239.1.2.3")]
        [InlineData("[::1]:27015")]
        [InlineData("::1")]
        [InlineData("fe80::1:27015")]
        [InlineData("http://example.com:27015")]
        [InlineData("my_server.example.com")]
        [InlineData("-bad.example.com")]
        [InlineData("a..b")]
        public void BadEndpoints(string arg) => Assert.Equal("error", Connect(arg));

        [Fact] public void NoArguments() => Assert.Equal("error", Connect());
        [Fact] public void SlotOutOfRange() => Assert.Equal("error", Connect("10.0.0.45:27015", "6"));
        [Fact] public void SlotZero() => Assert.Equal("error", Connect("10.0.0.45:27015", "0"));
        [Fact] public void TooMany() => Assert.Equal("error", Connect("10.0.0.45:27015", "2", "x"));
        [Fact] public void PortTwiceIsTooMany() => Assert.Equal("error", Connect("10.0.0.45:27015", "27016", "2"));

        [Fact] public void HostDefaults() => Assert.Equal("27015|-", Host());
        [Fact] public void HostPort() => Assert.Equal("27016|-", Host("27016"));
        [Fact] public void HostPortAndSlot() => Assert.Equal("27016|2", Host("27016", "2"));
        [Fact] public void HostLowestPort() => Assert.Equal("1024|-", Host("1024"));
        [Theory]
        [InlineData("3")]          // a slot where the port goes: ports under 1024 are refused, with the reason
        [InlineData("80")]
        [InlineData("65536")]
        [InlineData("abc")]
        public void HostBadPort(string port) => Assert.Equal("error", Host(port));
        [Fact] public void HostBadSlot() => Assert.Equal("error", Host("27015", "9"));
        [Fact] public void HostTooMany() => Assert.Equal("error", Host("27015", "2", "3"));

        [Theory]
        [InlineData("steam", "Steam")]
        [InlineData("Steam", "Steam")]
        [InlineData("directip", "Direct")]
        [InlineData("direct", "Direct")]
        [InlineData("ip", "Direct")]
        public void Transport(string arg, string wish)
        {
            Assert.Null(DirectIpArgs.ParseTransport(new[] { arg }, out var w));
            Assert.Equal(wish, w.ToString());
        }

        [Fact]
        public void TransportShowAndRefusals()
        {
            Assert.Null(DirectIpArgs.ParseTransport(new string[0], out var w));
            Assert.Equal(DirectIpArgs.TransportWish.Show, w);
            Assert.NotNull(DirectIpArgs.ParseTransport(new[] { "eos" }, out _));
            Assert.NotNull(DirectIpArgs.ParseTransport(new[] { "steam", "now" }, out _));
        }

        [Fact]
        public void ErrorsAreOneReadableLine()
        {
            foreach (var bad in new[] { "[::1]:27015", "10.0.0.256", "10.0.0.45:0", "my_server" })
            {
                string err = DirectIpArgs.ParseConnect(new List<string> { bad }, out _, out _, out _, out _);
                Assert.False(string.IsNullOrEmpty(err));
                Assert.DoesNotContain("\n", err);
            }
        }
    }
}
