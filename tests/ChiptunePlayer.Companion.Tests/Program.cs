using System.Net;
using System.Net.Sockets;
using ChiptunePlayer.Companion.Core;

static byte[] BuildNrom(int prgBanks = 1, int chrBanks = 1)
{
    byte[] rom = new byte[16 + prgBanks * 16_384 + chrBanks * 8_192];
    rom[0] = 0x4e;
    rom[1] = 0x45;
    rom[2] = 0x53;
    rom[3] = 0x1a;
    rom[4] = (byte)prgBanks;
    rom[5] = (byte)chrBanks;
    for (int i = 16; i < rom.Length; i++)
        rom[i] = (byte)(i * 31);
    return rom;
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static int FindFreePort()
{
    TcpListener listener = new(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
}

static void TestInspector()
{
    byte[] valid = BuildNrom();
    RomInspectionResult result = RomInspector.Inspect(valid, "valid.nes");
    Require(result.IsCompatible, result.Error);
    Require(result.Mapper == 0 && result.PrgBanks == 1 && result.ChrBanks == 1,
        "Valid NROM metadata was parsed incorrectly.");
    Require(result.Sha256.Length == 64, "SHA-256 was not calculated.");

    byte[] nes2 = BuildNrom();
    nes2[7] = 0x08;
    Require(!RomInspector.Inspect(nes2, "nes2.nes").IsCompatible,
        "NES 2.0 was accepted.");

    byte[] mapper5 = BuildNrom();
    mapper5[6] = 0x50;
    Require(!RomInspector.Inspect(mapper5, "mapper5.nes").IsCompatible,
        "Unsupported mapper was accepted.");

    byte[] truncated = BuildNrom()[..100];
    Require(!RomInspector.Inspect(truncated, "truncated.nes").IsCompatible,
        "Truncated ROM was accepted.");

    byte[] tooLarge = new byte[RomInspector.MaxRomBytes + 1];
    Require(!RomInspector.Inspect(tooLarge, "large.nes").IsCompatible,
        "Oversized ROM was accepted.");
}

static async Task TestServerAsync()
{
    RomSnapshotStore store = new();
    int port = FindFreePort();
    await using LoopbackRomServer server = new(store, port);
    await server.StartAsync();

    using HttpClient client = new();
    HttpResponseMessage empty =
        await client.GetAsync($"http://127.0.0.1:{port}/game.nes");
    Require(empty.StatusCode == HttpStatusCode.NotFound,
        "Server did not return 404 without a ROM.");

    byte[] rom = BuildNrom();
    RomInspectionResult inspection = RomInspector.Inspect(rom, "served.nes");
    store.Publish(inspection, rom);
    rom[16] ^= 0xff;

    TaskCompletionSource<RomServedEventArgs> served =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    server.RomServed += (_, args) =>
    {
        served.TrySetResult(args);
    };

    HttpResponseMessage response =
        await client.GetAsync($"http://127.0.0.1:{port}/game.nes");
    byte[] downloaded = await response.Content.ReadAsByteArrayAsync();
    Require(response.StatusCode == HttpStatusCode.OK, "ROM GET did not succeed.");
    Require(downloaded[16] != rom[16],
        "Published snapshot changed when the source array changed.");
    Require(response.Headers.CacheControl?.NoStore == true,
        "ROM response is missing Cache-Control: no-store.");
    RomServedEventArgs servedArgs =
        await served.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Require(servedArgs.FileName == "served.nes",
        "Served event has wrong file.");
    Require(servedArgs.ByteLength == downloaded.Length,
        "Served event has wrong byte length.");

    using HttpRequestMessage hostile =
        new(HttpMethod.Get, $"http://127.0.0.1:{port}/game.nes");
    hostile.Headers.Host = "example.com";
    HttpResponseMessage rejected = await client.SendAsync(hostile);
    Require(rejected.StatusCode == HttpStatusCode.BadRequest,
        "Non-loopback Host header was accepted.");
}

try
{
    TestInspector();
    await TestServerAsync();
    Console.WriteLine("OK: companion ROM inspector and loopback server tests passed");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine("FAIL: " + exception);
    return 1;
}
