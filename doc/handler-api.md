# Handler API

All milter logic lives in a class derived from `MilterHandler`.

## Lifetime

`MilterServer` calls the handler factory once per MTA connection. Instance fields of a handler therefore hold state for exactly one connection, and no locking is needed.

How much of a mail transaction one connection covers depends on the MTA:

- **Postfix and Sendmail** keep one milter connection for the whole SMTP session.
- **Stalwart** opens a new milter connection for every configured stage (connect, EHLO, MAIL, RCPT, DATA). A handler instance then sees only one stage. Do not keep state across stages in instance fields. Within the DATA stage (headers, body, end of message) instance fields work as expected.

## Callbacks

| Callback | When | Typical use |
|---|---|---|
| `OnConnectAsync(context, connectInfo, ct)` | SMTP client connected to the MTA | IP based checks (`connectInfo.IpAddress`) |
| `OnHeloAsync(context, helo, ct)` | HELO/EHLO received | HELO name checks |
| `OnMailFromAsync(context, sender, ct)` | MAIL FROM received, a new transaction starts | Sender checks, `sender.Parameters` holds ESMTP parameters |
| `OnRcptToAsync(context, recipient, ct)` | RCPT TO received | Recipient checks |
| `OnDataAsync(context, ct)` | DATA received | |
| `OnHeaderAsync(context, header, ct)` | One message header | Header checks |
| `OnEndOfHeadersAsync(context, ct)` | All headers received | |
| `OnBodyChunkAsync(context, chunk, ct)` | Body chunk (max. 64 KiB) | Content scanning. The memory is only valid during the call. |
| `OnEndOfMessageAsync(context, ct)` | Message complete | Final decision and **modifications** |
| `OnUnknownCommandAsync(context, command, ct)` | Unknown SMTP command | |
| `OnAbortAsync(context, ct)` | Transaction aborted (RSET, error) | Reset message state |
| `OnCloseAsync(context)` | MTA closed the connection | Release resources |

A callback that throws is logged and answered with `MilterOptions.HandlerErrorResult` (default `TempFail`).

## Results

Each callback returns a `MilterResult`. The table shows what the SMTP client typically sees, the exact text depends on the MTA.

| Result | Meaning | SMTP client sees |
|---|---|---|
| `MilterResult.Continue` | Go on | the normal reply, e.g. `250` |
| `MilterResult.Accept` | Accept, no further callbacks for this message | `250` |
| `MilterResult.Reject` | Permanent rejection with the default text of the MTA | `5xx` |
| `MilterResult.TempFail` | Temporary rejection with the default text of the MTA | `4xx` |
| `MilterResult.Discard` | Accept, but drop the message silently | `250` |
| `MilterResult.Skip` | Skip the remaining body chunks (only in `OnBodyChunkAsync`) | |
| `MilterResult.RejectWith(text)` | Permanent rejection with own text | `550 5.7.1 text` |
| `MilterResult.TempFailWith(text)` | Temporary rejection with own text | `451 4.7.1 text` |
| `MilterResult.Reply(code, text, enhancedStatusCode)` | Any 4xx/5xx reply | `code enhancedStatusCode text` |

`Reply` replaces line breaks in the text and escapes `%`, so the SMTP dialog cannot be broken by the text.

`Skip` is only sent when the MTA supports it (`SMFIP_SKIP`), otherwise the library answers `Continue`.

## Modifications

Modifications are only allowed in `OnEndOfMessageAsync`. Each one needs an action in `RequestedActions` that the MTA has granted, otherwise an `InvalidOperationException` is thrown. Check `context.NegotiatedActions` if your milter has to work with MTAs that allow less.

| Method | Required action |
|---|---|
| `AddHeader(name, value)` | `MilterActions.AddHeaders` |
| `InsertHeader(index, name, value)` | `MilterActions.AddHeaders` |
| `ChangeHeader(name, value, occurrence = 1)` | `MilterActions.ChangeHeaders` |
| `DeleteHeader(name, occurrence = 1)` | `MilterActions.ChangeHeaders` |
| `AddRecipient(address)` | `MilterActions.AddRecipient` |
| `DeleteRecipient(address)` | `MilterActions.DeleteRecipient` |
| `ChangeFrom(address, parameters)` | `MilterActions.ChangeFrom` |
| `ReplaceBody(body)` | `MilterActions.ChangeBody` |
| `Quarantine(reason)` | `MilterActions.Quarantine` |

Modifications are sent to the MTA only when the final result is `Continue` or `Accept`.

```csharp
public override MilterActions RequestedActions =>
    MilterActions.AddHeaders | MilterActions.ChangeHeaders | MilterActions.AddRecipient;

public override ValueTask<MilterResult> OnEndOfMessageAsync(MilterContext context, CancellationToken cancellationToken)
{
    context.AddHeader("X-Scanned", "yes");

    var subject = context.Headers.FirstOrDefault(o => o.Name.Equals("Subject", StringComparison.OrdinalIgnoreCase));
    if (subject is not null)
    {
        context.ChangeHeader("Subject", $"[checked] {subject.Value.Trim()}");
    }

    context.AddRecipient("archive@example.com");
    return ValueTask.FromResult(MilterResult.Continue);
}
```

## Context

`MilterContext` holds the state of the connection:

| Property / method | Content |
|---|---|
| `Connection` | Hostname, address family, IP address and port of the SMTP client |
| `Helo` | HELO/EHLO name |
| `Sender`, `Recipients` | Envelope of the current transaction (only accepted recipients) |
| `Headers`, `BodyLength` | Headers and body size of the current message |
| `GetMacro(name)` | Macro value, e.g. `GetMacro("i")` (queue id) or `GetMacro("{auth_authen}")`. Braces are optional. |
| `GetMacros(command)` | All macros the MTA sent for one command |
| `ProtocolVersion`, `NegotiatedActions`, `NegotiatedProtocolOptions` | Result of the option negotiation |

Which macros are available depends on the MTA and its configuration (for Postfix see `milter_*_macros`).
