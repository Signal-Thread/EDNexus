using SignalThread.Orbit.Telemetry;

namespace SignalThread.Orbit.Telemetry.Tests;

public class UserConfigTests
{
    [Theory]
    [InlineData("grpc.client.server.port = 3000", 3000)]
    [InlineData("r_DisplayInfo = 1\ngrpc.client.server.port=3001\r\n", 3001)]
    [InlineData("GRPC.Client.Server.Port 3002", 3002)]
    [InlineData("; grpc.client.server.port = 3003", null)]
    [InlineData("grpc.client.server.port = 3004 -- moved for my setup", 3004)]
    [InlineData("grpc.client.server.port = 70000", null)]
    [InlineData("grpc.client.server.port = abc", null)]
    [InlineData("grpc.client.server.port = 3005\ngrpc.client.server.port = 3006", 3006)]
    [InlineData("grpc.client.server.portx = 3007", null)]
    public void Reads_the_port_cvar(string text, int? expected) => Assert.Equal(expected, ScUserConfig.ParsePort(text));

    [Fact]
    public void Finds_the_first_channel_folder_that_sets_it()
    {
        var root = Directory.CreateTempSubdirectory("sc-usercfg-").FullName;
        try
        {
            var live = Directory.CreateDirectory(Path.Combine(root, "LIVE")).FullName;
            var ptu = Directory.CreateDirectory(Path.Combine(root, "PTU")).FullName;
            File.WriteAllText(Path.Combine(live, "user.cfg"), "r_DisplayInfo = 1\n");
            File.WriteAllText(Path.Combine(ptu, "user.cfg"), "grpc.client.server.port = 4242\n");

            Assert.Equal(4242, ScUserConfig.ReadPort([Path.Combine(root, "missing"), live, ptu]));
            Assert.Null(ScUserConfig.ReadPort([live]));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
