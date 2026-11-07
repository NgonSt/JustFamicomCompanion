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
    RomInspectionResult nes2Result = RomInspector.Inspect(nes2, "nes2.nes");
    Require(nes2Result.IsCompatible, nes2Result.Error);
    Require(nes2Result.Mapper == 0 && nes2Result.PrgBanks == 1 && nes2Result.ChrBanks == 1,
        "NES 2.0 NROM metadata was parsed incorrectly.");

    byte[] nes2Mapper258 = BuildNrom();
    nes2Mapper258[6] = 0x20;
    nes2Mapper258[7] = 0x08;
    nes2Mapper258[8] = 0x01;
    Require(!RomInspector.Inspect(nes2Mapper258, "mapper258.nes").IsCompatible,
        "NES 2.0 mapper 258 was accepted as mapper 2.");

    byte[] mmc6 = BuildNrom(8, 8);
    mmc6[6] = 0x40;
    mmc6[7] = 0x08;
    mmc6[8] = 0x10;
    Require(RomInspector.Inspect(mmc6, "mmc6.nes").Error == "MMC6 is not supported.",
        "NES 2.0 MMC6 was accepted.");

    byte[] exponent = BuildNrom();
    exponent[7] = 0x08;
    exponent[9] = 0x0f;
    Require(RomInspector.Inspect(exponent, "exponent.nes").Error == "Unsupported NES 2.0 header.",
        "NES 2.0 exponent size was accepted.");

    byte[] largePrg = BuildNrom();
    largePrg[7] = 0x08;
    largePrg[9] = 0x01;
    Require(!RomInspector.Inspect(largePrg, "large-prg.nes").IsCompatible,
        "NES 2.0 PRG size MSB was ignored.");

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
