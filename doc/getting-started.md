# Getting started

This guide builds a small milter, starts it and connects it to a mail server.

## Requirements

- .NET 10 SDK
- An MTA that speaks the milter protocol: Postfix, Sendmail or Stalwart (see [MTA configuration](mta-configuration.md))

## Add the library

The package is not published on NuGet yet. Reference the project directly:

```xml
<ItemGroup>
  <ProjectReference Include="..\Nager.MtaMilter\Nager.MtaMilter.csproj" />
</ItemGroup>
```

## 1. Write a handler

Derive from `MilterHandler` and override only the callbacks you need. Every callback you do not override answers `Continue`.

```csharp
using Nager.MtaMilter;
using Nager.MtaMilter.Models;
using Nager.MtaMilter.Protocol;

public sealed class MyMilter : MilterHandler
{
    // Modifications this milter wants to perform. They are negotiated with the MTA at connect.
    public override MilterActions RequestedActions => MilterActions.AddHeaders;

    // Events this milter does not need. The MTA does not send them, which saves round trips.
    public override MilterProtocolOptions ProtocolOptions => MilterProtocolOptions.NoBody;

    public override ValueTask<MilterResult> OnMailFromAsync(MilterContext context, MilterEnvelopeAddress sender, CancellationToken cancellationToken)
    {
        if (sender.Address.EndsWith("@blocked.example", StringComparison.OrdinalIgnoreCase))
        {
            // The SMTP client receives: 550 5.7.1 Sender domain is blocked
            return ValueTask.FromResult(MilterResult.RejectWith("Sender domain is blocked"));
        }

        return ValueTask.FromResult(MilterResult.Continue);
    }

    public override ValueTask<MilterResult> OnEndOfMessageAsync(MilterContext context, CancellationToken cancellationToken)
    {
        context.AddHeader("X-Checked-By", "Nager.MtaMilter");
        return ValueTask.FromResult(MilterResult.Continue);
    }
}
```

## 2. Start the server

`MilterServer` accepts MTA connections and creates one handler instance per connection.

```csharp
using Microsoft.Extensions.Logging;
using Nager.MtaMilter;
using System.Net;

using var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());

await using var server = new MilterServer(
    new IPEndPoint(IPAddress.Loopback, 11332),
    () => new MyMilter(),
    loggerFactory);

server.Start();
Console.WriteLine("Milter listening on 127.0.0.1:11332, press Ctrl+C to quit");

var shutdown = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.TrySetResult(); };
await shutdown.Task;

await server.StopAsync();
```

### Unix domain socket

Postfix and Sendmail often talk to milters through a unix socket:

```csharp
await using var server = new MilterServer(
    new UnixDomainSocketEndPoint("/run/nager-milter/milter.sock"),
    () => new MyMilter(),
    loggerFactory);
```

The MTA user must be allowed to open the socket. A socket file left over from a crash must be removed before the next start.

### Options

```csharp
var options = new MilterOptions
{
    MaxFrameSize = 1024 * 1024,                 // largest accepted milter frame, default 1 MiB
    ReadTimeout = TimeSpan.FromMinutes(10),     // close idle connections, null = no timeout
    HandlerErrorResult = MilterResult.TempFail, // answer when a callback throws
    MaxConcurrentConnections = 256,             // MTA connections served at the same time
};

await using var server = new MilterServer(endPoint, () => new MyMilter(), loggerFactory, options);
```

## 3. Connect the MTA

Point your MTA at the milter, for Postfix for example:

```
smtpd_milters = inet:127.0.0.1:11332
non_smtpd_milters = $smtpd_milters
milter_default_action = tempfail
```

[MTA configuration](mta-configuration.md) covers Postfix, Sendmail and Stalwart.

## Next steps

- [Handler API](handler-api.md): all callbacks, results, modifications and macros
- [Protocol](protocol.md): how the milter protocol works and what this library implements
- [Testing](testing.md): unit tests, Stalwart integration tests and CI
- A complete example is the console project [`Nager.MtaMilter.ServerConsole`](../src/Nager.MtaMilter.ServerConsole)
