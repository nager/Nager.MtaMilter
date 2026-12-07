<p align="center">
  <img src="doc/hero.svg" alt="Nager.MtaMilter: write mail filters in C# for Postfix, Sendmail and Stalwart" width="100%">
</p>

<p align="center">
  <a href="https://github.com/nager/Nager.MtaMilter/actions/workflows/ci.yml"><img src="https://github.com/nager/Nager.MtaMilter/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <img src="https://img.shields.io/badge/milter%20protocol-v6-0a0a0a" alt="Milter protocol v6">
  <img src="https://img.shields.io/badge/license-MIT-green" alt="MIT license">
</p>

# Nager.MtaMilter

Nager.MtaMilter is a .NET implementation of the **milter protocol**. With it you write mail filters in C# that your mail server consults while it receives a message: check the client, the sender, the recipients and the content, then accept, reject or modify the mail.

It works with every MTA that speaks milter, such as **Postfix**, **Sendmail** and **Stalwart**.

## Features

- **Complete milter protocol v6**: option negotiation, macros, all SMTP stages from connect to end of message
- **Simple handler API**: override only the callbacks you need, return a `MilterResult`
- **Custom SMTP replies**: `550 5.7.1 …`, `451 4.7.1 …` or any 4xx/5xx code
- **Message modifications**: add, insert, change and delete headers, add and remove recipients, change the sender, replace the body, quarantine
- **Built-in server**: async TCP and unix socket server, one isolated handler per MTA connection
- **No dependencies** besides `Microsoft.Extensions.Logging.Abstractions`
- **Tested against a real MTA**: SMTP integration tests with Stalwart in CI

## Quick start

```csharp
public sealed class MyMilter : MilterHandler
{
    public override MilterActions RequestedActions => MilterActions.AddHeaders;

    public override ValueTask<MilterResult> OnMailFromAsync(MilterContext context, MilterEnvelopeAddress sender, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(sender.Address.EndsWith("@blocked.example")
            ? MilterResult.RejectWith("Sender domain is blocked")   // 550 5.7.1 Sender domain is blocked
            : MilterResult.Continue);
    }

    public override ValueTask<MilterResult> OnEndOfMessageAsync(MilterContext context, CancellationToken cancellationToken)
    {
        context.AddHeader("X-Checked-By", "Nager.MtaMilter");
        return ValueTask.FromResult(MilterResult.Continue);
    }
}
```

```csharp
await using var server = new MilterServer(new IPEndPoint(IPAddress.Loopback, 11332), () => new MyMilter());
server.Start();
```

```
# Postfix main.cf
smtpd_milters = inet:127.0.0.1:11332
milter_default_action = tempfail
```

The package is not published on NuGet yet. Reference `src/Nager.MtaMilter` as a project, see [Getting started](doc/getting-started.md).

## Documentation

| | |
|---|---|
| [Getting started](doc/getting-started.md) | Write a handler, start the server, connect the MTA |
| [Handler API](doc/handler-api.md) | Callbacks, results, modifications, macros and the context |
| [MTA configuration](doc/mta-configuration.md) | Postfix, Sendmail and Stalwart |
| [Milter protocol](doc/protocol.md) | Framing, commands, negotiation and responses |
| [Testing](doc/testing.md) | Unit tests, SMTP integration tests with Stalwart and CI |

## How it works

```mermaid
sequenceDiagram
    participant C as SMTP client
    participant M as MTA (Postfix, Stalwart, …)
    participant H as MilterHandler (C#)
    C->>M: MAIL FROM:<spam@blocked.example>
    M->>H: SMFIC_MAIL
    H-->>M: RejectWith("Sender domain is blocked")
    M-->>C: 550 5.7.1 Sender domain is blocked
```

## Other milter projects

- [emersion/go-milter](https://github.com/emersion/go-milter) (Go)
- [noumenia/libmilterphp](https://gitlab.com/noumenia/libmilterphp) (PHP)

## Contributing

Contributions are welcome. Please open an issue or a pull request. `dotnet test src/Nager.MtaMilter.slnx` runs all tests, the integration tests need Docker.

## License

This project is licensed under the MIT License.

Created and maintained by [nager](https://github.com/nager).
