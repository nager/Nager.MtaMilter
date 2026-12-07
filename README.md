# Nager.MtaMilter

[![CI](https://github.com/nager/Nager.MtaMilter/actions/workflows/ci.yml/badge.svg)](https://github.com/nager/Nager.MtaMilter/actions/workflows/ci.yml)

## Overview
Nager.MtaMilter is a C# implementation of an MTA Milter, providing the core logic for the Milter protocol. This project enables seamless integration with popular mail servers such as Postfix, Sendgrid, and Stalwart. It focuses primarily on implementing the Milter protocol and handling various Milter events.

## Features
- Pure C# implementation of the Milter protocol
- Compatible with Postfix, Sendgrid, Stalwart, and other MTA systems
- Event-driven handling of mail processing steps
- Lightweight and modular design

## Usage

Create a handler and override only the callbacks you need. One handler instance is created per MTA connection,
so instance fields can hold per connection state.

```csharp
public sealed class MyMilter : MilterHandler
{
    // Modifications the milter wants to perform (negotiated with the MTA)
    public override MilterActions RequestedActions => MilterActions.AddHeaders;

    // Events the milter does not need, the MTA will not send them
    public override MilterProtocolOptions ProtocolOptions => MilterProtocolOptions.NoBody;

    public override ValueTask<MilterResult> OnMailFromAsync(MilterContext context, MilterEnvelopeAddress sender, CancellationToken cancellationToken)
    {
        if (sender.Address.EndsWith("@blocked.example", StringComparison.OrdinalIgnoreCase))
        {
            return ValueTask.FromResult(MilterResult.RejectWith("Sender domain is blocked")); // 550 5.7.1 ...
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

Start the server (TCP or unix domain socket):

```csharp
await using var server = new MilterServer(new IPEndPoint(IPAddress.Loopback, 11332), () => new MyMilter(), loggerFactory);
server.Start();
```

Available results: `Continue`, `Accept`, `Reject`, `TempFail`, `Discard`, `Skip` (body chunks), `Reply(code, text, enhancedStatusCode)`.
Modifications at end of message: `AddHeader`, `InsertHeader`, `ChangeHeader`, `DeleteHeader`, `AddRecipient`, `DeleteRecipient`, `ChangeFrom`, `ReplaceBody`, `Quarantine`.
Macros are available via `context.GetMacro("i")` or `context.GetMacro("{auth_authen}")`.

### Postfix

```
smtpd_milters = inet:127.0.0.1:11332
non_smtpd_milters = $smtpd_milters
milter_default_action = tempfail
```

## Supported Commands
Nager.MtaMilter implements milter protocol version 6 (version 2 or newer MTAs are accepted).

| Command | Code | Callback | Response |
|-------|-------------|-------------|----------|
| `SMFIC_OPTNEG` | `O` | - (negotiated automatically) | Yes |
| `SMFIC_MACRO` | `D` | - (`MilterContext.GetMacro`) | No |
| `SMFIC_CONNECT` | `C` | `OnConnectAsync` | Yes |
| `SMFIC_HELO` | `H` | `OnHeloAsync` | Yes |
| `SMFIC_MAIL` | `M` | `OnMailFromAsync` | Yes |
| `SMFIC_RCPT` | `R` | `OnRcptToAsync` | Yes |
| `SMFIC_DATA` | `T` | `OnDataAsync` | Yes |
| `SMFIC_HEADER` | `L` | `OnHeaderAsync` | Yes |
| `SMFIC_EOH` | `N` | `OnEndOfHeadersAsync` | Yes |
| `SMFIC_BODY` | `B` | `OnBodyChunkAsync` | Yes |
| `SMFIC_BODYEOB` | `E` | `OnEndOfMessageAsync` | Yes (modifications + final decision) |
| `SMFIC_UNKNOWN` | `U` | `OnUnknownCommandAsync` | Yes |
| `SMFIC_ABORT` | `A` | `OnAbortAsync` | No |
| `SMFIC_QUIT_NC` | `K` | - | No |
| `SMFIC_QUIT` | `Q` | `OnCloseAsync` | No |


## Default message sequence

The communication always starts with SMFIC_OPTNEG, which negotiates protocol options.
It always ends with SMFIC_QUIT, indicating the termination of the session.
SMFIC_MACRO may precede every command and is never answered.

```mermaid
graph TD;
    SMFIC_OPTNEG-->SMFIC_CONNECT;
    SMFIC_CONNECT-->SMFIC_HELO;
    SMFIC_HELO-->SMFIC_MAIL;
    SMFIC_MAIL-->SMFIC_RCPT;
    SMFIC_RCPT-->SMFIC_RCPT;
    SMFIC_RCPT-->SMFIC_DATA;
    SMFIC_DATA-->SMFIC_HEADER;
    SMFIC_HEADER-->SMFIC_HEADER;
    SMFIC_HEADER-->SMFIC_EOH;
    SMFIC_EOH-->SMFIC_BODY;
    SMFIC_BODY-->SMFIC_BODY;
    SMFIC_BODY-->SMFIC_BODYEOB;
    SMFIC_BODYEOB-->SMFIC_MAIL;
    SMFIC_BODYEOB-->SMFIC_QUIT;
```


## Tests

```
cd src
dotnet test Nager.MtaMilter.slnx
```

- `Nager.MtaMilter.UnitTest` covers the protocol handling without network or Docker.
- `Nager.MtaMilter.IntegrationTest` starts [Stalwart](https://stalw.art) (`stalwartlabs/stalwart:v1.2.3`) with [Testcontainers](https://dotnet.testcontainers.org)
  and runs real SMTP dialogs against it. Stalwart consults a `MilterServer` running in the test process, and the tests check the SMTP replies
  (greeting, EHLO, MAIL FROM, RCPT TO, DATA) produced by the milter decisions. Docker is required. Without Docker the tests are skipped.
  Run only the unit tests with `dotnet test Nager.MtaMilter.slnx --filter TestCategory!=Integration`.

The [CI workflow](.github/workflows/ci.yml) builds the solution and runs the unit and integration tests for every push to `main` and every pull request.
On the CI server (`CI=true`) a missing Docker fails the integration tests instead of skipping them.

## Development
Tested with Stalwart Mail Server. During development, I used the Stalwart Mail Server to test and validate Nager.MtaMilter. The integration was successful, ensuring compatibility with the Milter protocol.

### Stalwart Mail Server Documentation

Find installation and configuration details in the official documentation: [Stalwart Mail Server Docs](https://stalw.art/docs/install/docker/)

### Running Stalwart Mail Server with Docker

```
docker run -d -ti -p 443:443 -p 8080:8080 -p 25:25 -p 587:587 -p 465:465 -p 143:143 -p 993:993 -p 4190:4190 -p 110:110 -p 995:995 -v c:\Temp\stalwart:/opt/stalwart-mail --name stalwart-mail stalwartlabs/mail-server:latest
```

**Send test mail via telnet**
```
helo test.de
mail from:<sender@test.de>
rcpt to:<test@test.de>
data
354 Start mail input; end with <CRLF>.<CRLF>
Date: Sun, 09 Mar 2025 06:28:30 -0700
From: Max <max@test.com>
To: "Muster" <muster@test.de>
Subject: Test Mail


test mail

.
```

**Milter Configuration**
![Stalwart Milter](https://github.com/user-attachments/assets/e996dfcd-2e11-4758-945f-cc693d9864f7)

## Other Milter Projects
- https://github.com/emersion/go-milter
- https://gitlab.com/noumenia/libmilterphp

## Contributing
Contributions are welcome! Feel free to submit issues, feature requests, or pull requests via GitHub.

## License
This project is licensed under the MIT License.

## Author
Created and maintained by [nager](https://github.com/nager).
