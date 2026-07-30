using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ChiptunePlayer.Companion.Core;

public sealed class LoopbackRomServer : IAsyncDisposable
{
    private readonly RomSnapshotStore _store;
    private WebApplication? _application;

    public LoopbackRomServer(RomSnapshotStore store, int port = 8000)
    {
        if (port is < 1 or > 65_535)
            throw new ArgumentOutOfRangeException(nameof(port));
        _store = store;
        Port = port;
    }

    public int Port { get; }
    public string RomUrl => $"http://127.0.0.1:{Port}/game.nes";
    public bool IsRunning => _application is not null;

    public event EventHandler<RomServedEventArgs>? RomServed;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_application is not null)
            return;

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, Port);
        });

        WebApplication application = builder.Build();
        application.MapMethods("/game.nes", new[] { "GET", "HEAD" }, ServeRomAsync);
        try
        {
            await application.StartAsync(cancellationToken);
        }
        catch
        {
            await application.DisposeAsync();
            throw;
        }
        _application = application;
    }

    private async Task ServeRomAsync(HttpContext context)
    {
        string host = context.Request.Host.Host;
        if (!string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        RomSnapshot? snapshot = _store.Current;
        if (snapshot is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("No compatible ROM is selected.");
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/octet-stream";
        context.Response.ContentLength = snapshot.Bytes.Length;
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Just-NES-Companion"] = "1";

        if (!HttpMethods.IsHead(context.Request.Method))
            await context.Response.Body.WriteAsync(snapshot.Bytes);

        RomServed?.Invoke(
            this,
            new RomServedEventArgs(
                snapshot.Inspection.FileName,
                snapshot.Bytes.Length,
                DateTimeOffset.Now));
    }

    public async ValueTask DisposeAsync()
    {
        WebApplication? application = Interlocked.Exchange(ref _application, null);
        if (application is null)
            return;
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(2));
        await application.StopAsync(timeout.Token);
        await application.DisposeAsync();
    }
}
