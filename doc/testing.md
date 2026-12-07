# Testing

```
cd src
dotnet test Nager.MtaMilter.slnx
```

## Unit tests

`Nager.MtaMilter.UnitTest` covers the protocol handling without network or Docker: option negotiation, macros, connect parsing, envelope, replies, modifications and framing of fragmented and coalesced TCP reads. Many tests use packets captured from Stalwart.

Run only the unit tests:

```
dotnet test Nager.MtaMilter.slnx --filter TestCategory!=Integration
```

## SMTP integration tests

`Nager.MtaMilter.IntegrationTest` starts [Stalwart](https://stalw.art) (`stalwartlabs/stalwart:v1.2.3`) with [Testcontainers](https://dotnet.testcontainers.org) and runs real SMTP dialogs against it. Stalwart consults a `MilterServer` running in the test process. The tests check the SMTP replies the milter decisions lead to:

| Test | Milter decision | SMTP reply |
|---|---|---|
| Connect | continue | `220` |
| EHLO | reject | `550` |
| MAIL FROM | `RejectWith` | `550 5.7.1 Sender domain is blocked` |
| RCPT TO | `Reply(550, …, "5.1.1")` | `550 5.1.1 No such user here` |
| DATA | continue / reject / temp fail / discard | `250` / `550` / `451` / `250` |
| DATA | header, recipient and body modifications | `250` |
| DATA | ~500 KB body | `250`, the milter received every byte |

The test setup:

- starts Stalwart with a minimal `config.json` and a recovery administrator,
- configures a test domain, mailboxes and the milter through Stalwart's JMAP management API,
- disables Stalwart's inbound throttles and IP bans (all test sessions come from the same address),
- waits until a `220` greeting proves that Stalwart reaches the milter.

Docker is required. Without Docker the tests are skipped locally. On a CI server (`CI=true`) they fail instead.

Set `STALWART_LOG_FILE` to a file path to get the Stalwart server log of a test run.

## CI

The [CI workflow](../.github/workflows/ci.yml) runs for every push to `main`, every pull request and on demand:

1. restore and build (Release)
2. unit tests
3. pull the Stalwart image
4. SMTP integration tests
5. upload the test results (TRX) and the Stalwart log as artifact `test-results`

## Manual test with Stalwart

Start the sample milter (`src/Nager.MtaMilter.ServerConsole`), set up Stalwart as described in [MTA configuration › Stalwart](mta-configuration.md#stalwart) and send a mail with telnet as shown in [Testing the setup](mta-configuration.md#testing-the-setup).
