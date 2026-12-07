using Microsoft.Extensions.Logging;
using Nager.MtaMilter;
using Nager.MtaMilter.ServerConsole;
using System.Net;

using var loggerFactory = LoggerFactory.Create(builder =>
{
    builder.SetMinimumLevel(LogLevel.Debug);
    builder.AddSimpleConsole(options => options.SingleLine = true);
});

var milterServerPort = 11332;

await using var milterServer = new MilterServer(
    new IPEndPoint(IPAddress.Loopback, milterServerPort),
    () => new SampleMilterHandler(loggerFactory.CreateLogger<SampleMilterHandler>()),
    loggerFactory);

milterServer.Start();
Console.WriteLine($"Milter ready on 127.0.0.1:{milterServerPort}, press Ctrl+C to quit");

var shutdown = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    shutdown.TrySetResult();
};

await shutdown.Task;
await milterServer.StopAsync(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
