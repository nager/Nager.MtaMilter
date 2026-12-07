# Milter protocol

A milter is a separate process that the MTA consults while it receives a mail. The MTA connects to the milter over TCP or a unix socket and sends one command per SMTP step. The milter answers with a decision and, at the end of the message, with modifications.

Nager.MtaMilter implements protocol version 6 (Sendmail 8.14+, Postfix 2.6+, Stalwart). MTAs with version 2 or newer are accepted.

## Framing

Every packet in both directions has the same layout:

| Field | Size | Content |
|---|---|---|
| length | 4 bytes, big endian | size of command + data |
| command | 1 byte | e.g. `O`, `C`, `M` |
| data | length - 1 bytes | depends on the command, strings are NUL terminated |

TCP can split one packet into several reads or deliver several packets in one read. `MilterSession` reads exactly one packet at a time. Packets larger than `MilterOptions.MaxFrameSize` close the connection.

## Commands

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

Commands without response must not be answered: the MTA would read the answer as the reply to its next command. Unknown commands close the connection.

## Sequence

The communication always starts with `SMFIC_OPTNEG` and ends with `SMFIC_QUIT`. `SMFIC_MACRO` may precede every command.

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

## Option negotiation

In `SMFIC_OPTNEG` the MTA offers its protocol version, the modification actions it allows (`SMFIF_*`, `MilterActions`) and the steps a milter may skip (`SMFIP_*`, `MilterProtocolOptions`). The library answers with:

- the lower of both protocol versions,
- `MilterHandler.RequestedActions` limited to what the MTA allows (missing actions are logged as warning),
- `MilterHandler.ProtocolOptions` limited to what the MTA offers, plus `SMFIP_SKIP` when available.

The result is available in `MilterContext.ProtocolVersion`, `NegotiatedActions` and `NegotiatedProtocolOptions`.

## Responses

| Code | Name | Library |
|---|---|---|
| `c` | Continue | `MilterResult.Continue` |
| `a` | Accept | `MilterResult.Accept` |
| `r` | Reject | `MilterResult.Reject` |
| `t` | Temporary failure | `MilterResult.TempFail` |
| `d` | Discard | `MilterResult.Discard` |
| `s` | Skip | `MilterResult.Skip` |
| `y` | Reply code | `MilterResult.Reply`, `RejectWith`, `TempFailWith` |
| `h` `i` `m` | Add, insert, change header | `MilterContext.AddHeader`, `InsertHeader`, `ChangeHeader` |
| `+` `-` | Add, delete recipient | `MilterContext.AddRecipient`, `DeleteRecipient` |
| `e` | Change sender | `MilterContext.ChangeFrom` |
| `b` | Replace body | `MilterContext.ReplaceBody` |
| `q` | Quarantine | `MilterContext.Quarantine` |

## References

- [Milter protocol description (go-milter)](https://github.com/emersion/go-milter/blob/master/milter-protocol.txt)
- [Postfix milter support](https://www.postfix.org/MILTER_README.html)
- [Stalwart milter documentation](https://stalw.art/docs/mta/filter/milter)
