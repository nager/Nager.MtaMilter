# MTA configuration

The examples assume the milter listens on `127.0.0.1:11332`.

## Postfix

`/etc/postfix/main.cf`:

```
# Mail received via SMTP
smtpd_milters = inet:127.0.0.1:11332
# Mail submitted locally (sendmail command, pickup)
non_smtpd_milters = $smtpd_milters

# What Postfix does when the milter is not reachable or fails: tempfail, accept, reject or quarantine
milter_default_action = tempfail
milter_protocol = 6
```

For a unix socket use `smtpd_milters = unix:/run/nager-milter/milter.sock`. The smtpd process usually runs chrooted below `/var/spool/postfix`, so the socket must be reachable from there and writable for the `postfix` user.

Reload with `postfix reload`.

## Sendmail

`sendmail.mc`:

```
INPUT_MAIL_FILTER(`nager', `S=inet:11332@127.0.0.1, F=T, T=S:30s;R:30s;E:5m')
```

`F=T` answers with a temporary failure when the milter is not reachable. Rebuild `sendmail.cf` and restart Sendmail.

## Stalwart

Tested with Stalwart v1.2.3. A milter is an `MtaMilter` object (WebUI: *Settings › MTA › Filters › Milters*). With the [stalwart-cli](https://stalw.art/docs/management/cli/) it can be created from a plan file:

```json
{"@type":"create","object":"MtaMilter","value":{"nager":{"host":"127.0.0.1","port":11332,"protocolVersion":"v6","stages":{"connect":true,"ehlo":true,"mail":true,"rcpt":true,"data":true},"enable":{"else":"true"},"tempFailOnError":true}}}
```

```
stalwart-cli --url https://mail.example.com apply --file milter.ndjson
stalwart-cli --url https://mail.example.com create Action/ReloadSettings
```

Notes:

- `stages` selects where the milter is consulted. A new milter only runs at `data`. To reject at connect, EHLO, MAIL FROM or RCPT TO, enable these stages.
- Stalwart opens a **new milter connection for every stage** and repeats the connect information each time. See [Handler API › Lifetime](handler-api.md#lifetime).
- With `tempFailOnError` an unreachable milter is answered with `451 4.3.5`.
- In a test with v1.2.3 Stalwart accepted a quarantine request, but still delivered the message to the inbox.
- Stalwart throttles inbound connections (5 per second per IP by default). Keep that in mind when testing with many quick sessions.

When Stalwart runs in Docker and the milter on the host, use `host.docker.internal` as host (on Linux add `--add-host host.docker.internal:host-gateway`) and let the milter listen on all interfaces (`IPAddress.Any`).

## Testing the setup

Send a test mail by hand:

```
$ telnet localhost 25
EHLO client.example
MAIL FROM:<sender@example.org>
RCPT TO:<user@example.com>
DATA
Subject: Test

Hello
.
QUIT
```

The milter logs every command it receives at log level `Debug`.
