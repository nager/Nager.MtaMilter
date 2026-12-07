using Nager.MtaMilter.Models;
using Nager.MtaMilter.Protocol;
using Nager.MtaMilter.UnitTest.Helpers;
using System.Net;
using System.Net.Sockets;

namespace Nager.MtaMilter.UnitTest
{
    [TestClass]
    public sealed class MilterSessionTest
    {
        // Captured from Stalwart Mail Server v0.11.5
        private const string StalwartOptneg = "00-00-00-0D-4F-00-00-00-06-00-00-00-FF-00-00-00-42";
        private const string StalwartMacroConnect = "00-00-00-72-44-43-7B-64-61-65-6D-6F-6E-5F-6E-61-6D-65-7D-00-53-74-61-6C-77-61-72-74-20-4D-61-69-6C-20-53-65-72-76-65-72-20-76-30-2E-31-31-2E-35-00-6A-00-00-7B-63-6C-69-65-6E-74-5F-61-64-64-72-7D-00-31-37-32-2E-31-37-2E-30-2E-31-00-7B-63-6C-69-65-6E-74-5F-70-6F-72-74-7D-00-33-35-32-38-32-00-7B-63-6C-69-65-6E-74-5F-70-74-72-7D-00-75-6E-6B-6E-6F-77-6E-00";
        private const string StalwartMacroMail = "00-00-00-1D-44-4D-7B-6D-61-69-6C-5F-61-64-64-72-7D-00-73-65-6E-64-65-72-40-74-65-73-74-2E-64-65-00";
        private const string StalwartConnect = "00-00-00-28-43-6D-61-69-6C-73-65-72-76-65-72-2E-74-65-73-74-73-79-73-74-65-6D-2E-64-65-00-34-8C-7A-31-37-32-2E-31-37-2E-30-2E-31-00";
        private const string StalwartMail = "00-00-00-12-4D-3C-73-65-6E-64-65-72-40-74-65-73-74-2E-64-65-3E-00";
        private const string StalwartRcpt = "00-00-00-10-52-3C-74-65-73-74-40-74-65-73-74-2E-64-65-3E-00";

        private static async Task<List<MilterFrame>> SendAsync(MilterSession session, byte[] frame)
        {
            var response = await session.ProcessCommandAsync(frame[4], frame.AsMemory(5));
            return MilterFrames.Parse(response.Span);
        }

        private static Task<List<MilterFrame>> SendAsync(MilterSession session, string hex)
        {
            return SendAsync(session, ByteHelper.HexToByteArray(hex));
        }

        private static async Task<MilterSession> CreateNegotiatedSessionAsync(TestMilterHandler handler, uint mtaActions = 0x1FF, uint mtaProtocol = 0x1FFFFF)
        {
            var session = new MilterSession(handler, LoggerHelper.GetLogger<MilterSession>().Object);
            await SendAsync(session, MilterFrames.OptionNegotiation(6, mtaActions, mtaProtocol));
            return session;
        }

        [TestMethod]
        public async Task OptionNegotiation_Stalwart_ReturnsNegotiatedOptions()
        {
            var handler = new TestMilterHandler { Actions = MilterActions.AddHeaders | MilterActions.ChangeHeaders };
            var session = new MilterSession(handler);

            var request = ByteHelper.HexToByteArray(StalwartOptneg);
            var requestCopy = request.ToArray();

            var frames = await SendAsync(session, request);

            Assert.AreEqual(1, frames.Count);
            Assert.AreEqual('O', frames[0].Code);
            CollectionAssert.AreEqual(ByteHelper.HexToByteArray("00-00-00-06-00-00-00-11-00-00-00-00"), frames[0].Payload);
            CollectionAssert.AreEqual(requestCopy, request, "The received buffer must not be modified");
            Assert.AreEqual(MilterActions.AddHeaders | MilterActions.ChangeHeaders, session.Context.NegotiatedActions);
        }

        [TestMethod]
        public async Task OptionNegotiation_OnlyGrantsActionsAndOptionsOfferedByMta()
        {
            var handler = new TestMilterHandler
            {
                Actions = MilterActions.AddHeaders | MilterActions.Quarantine,
                Options = MilterProtocolOptions.NoBody | MilterProtocolOptions.NoHelo,
            };

            var session = await CreateNegotiatedSessionAsync(handler, mtaActions: 0x01, mtaProtocol: 0x12);

            Assert.AreEqual(MilterActions.AddHeaders, session.Context.NegotiatedActions);
            Assert.AreEqual(MilterProtocolOptions.NoBody | MilterProtocolOptions.NoHelo, session.Context.NegotiatedProtocolOptions);
        }

        [TestMethod]
        public async Task OptionNegotiation_UsesLowerVersionOfMta()
        {
            var session = new MilterSession(new TestMilterHandler());
            var frames = await SendAsync(session, MilterFrames.OptionNegotiation(version: 2));

            Assert.AreEqual(2u, session.Context.ProtocolVersion);
            Assert.AreEqual(2, frames[0].Payload[3]);
        }

        [TestMethod]
        public async Task Macro_Stalwart_ParsesAllPairs_NoResponse()
        {
            var session = await CreateNegotiatedSessionAsync(new TestMilterHandler());

            var frames = await SendAsync(session, StalwartMacroConnect);

            Assert.AreEqual(0, frames.Count, "SMFIC_MACRO must not be answered");
            Assert.AreEqual("Stalwart Mail Server v0.11.5", session.Context.GetMacro("{daemon_name}"));
            Assert.AreEqual(string.Empty, session.Context.GetMacro("j"));
            Assert.AreEqual("172.17.0.1", session.Context.GetMacro("client_addr"));
            Assert.AreEqual("35282", session.Context.GetMacro("{client_port}"));
            Assert.AreEqual("unknown", session.Context.GetMacro("client_ptr"));
            Assert.AreEqual(5, session.Context.GetMacros(MilterCommand.Connect).Count);
        }

        [TestMethod]
        public async Task Macro_Stalwart_MailMacro()
        {
            var session = await CreateNegotiatedSessionAsync(new TestMilterHandler());

            var frames = await SendAsync(session, StalwartMacroMail);

            Assert.AreEqual(0, frames.Count);
            Assert.AreEqual("sender@test.de", session.Context.GetMacro("mail_addr"));
        }

        [TestMethod]
        public async Task Connect_Stalwart_ParsesConnectInfo()
        {
            MilterConnectInfo? received = null;
            var handler = new TestMilterHandler { Connect = info => { received = info; return MilterResult.Continue; } };
            var session = await CreateNegotiatedSessionAsync(handler);

            var frames = await SendAsync(session, StalwartConnect);

            Assert.AreEqual(1, frames.Count);
            Assert.AreEqual('c', frames[0].Code);
            Assert.IsNotNull(received);
            Assert.AreEqual("mailserver.testsystem.de", received.Hostname);
            Assert.AreEqual(MilterAddressFamily.Inet, received.Family);
            Assert.AreEqual((ushort)35962, received.Port);
            Assert.AreEqual(IPAddress.Parse("172.17.0.1"), received.IpAddress);
        }

        [TestMethod]
        public async Task Connect_Reject_SendsRejectNotAccept()
        {
            var handler = new TestMilterHandler
            {
                Connect = info => info.IpAddress?.Equals(IPAddress.Parse("172.17.0.1")) == true ? MilterResult.Reject : MilterResult.Continue,
            };
            var session = await CreateNegotiatedSessionAsync(handler);

            var frames = await SendAsync(session, StalwartConnect);

            Assert.AreEqual(1, frames.Count);
            Assert.AreEqual('r', frames[0].Code, "0x61 'a' would be SMFIR_ACCEPT");
        }

        [TestMethod]
        public void Connect_IPv6AndUnknownFamily()
        {
            // "host\0" + family '6' + port 25 + "IPv6:2001:db8::1\0"
            var ipv6Payload = "host\0"u8.ToArray()
                .Concat(new byte[] { (byte)'6', 0x00, 0x19 })
                .Concat("IPv6:2001:db8::1\0"u8.ToArray())
                .ToArray();

            var ipv6Info = MilterSession.ParseConnect(ipv6Payload);

            Assert.AreEqual(MilterAddressFamily.Inet6, ipv6Info.Family);
            Assert.AreEqual((ushort)25, ipv6Info.Port);
            Assert.AreEqual(IPAddress.Parse("2001:db8::1"), ipv6Info.IpAddress);

            var unknownInfo = MilterSession.ParseConnect(System.Text.Encoding.ASCII.GetBytes("localhost\0U"));
            Assert.AreEqual(MilterAddressFamily.Unknown, unknownInfo.Family);
            Assert.IsNull(unknownInfo.Address);
        }

        [TestMethod]
        public async Task MailAndRcpt_Stalwart_ParsesEnvelope()
        {
            var handler = new TestMilterHandler();
            var session = await CreateNegotiatedSessionAsync(handler);

            var mailFrames = await SendAsync(session, StalwartMail);
            var rcptFrames = await SendAsync(session, StalwartRcpt);

            Assert.AreEqual('c', mailFrames.Single().Code);
            Assert.AreEqual('c', rcptFrames.Single().Code);
            Assert.AreEqual("sender@test.de", session.Context.Sender?.Address);
            Assert.AreEqual("test@test.de", session.Context.Recipients.Single().Address);
        }

        [TestMethod]
        public async Task Mail_WithEsmtpParameters()
        {
            var session = await CreateNegotiatedSessionAsync(new TestMilterHandler());

            await SendAsync(session, MilterFrames.Build('M', "<a@b.de>", "SIZE=1234", "BODY=8BITMIME"));

            Assert.AreEqual("a@b.de", session.Context.Sender?.Address);
            CollectionAssert.AreEqual(new[] { "SIZE=1234", "BODY=8BITMIME" }, session.Context.Sender?.Parameters.ToArray());
        }

        [TestMethod]
        public async Task Rcpt_Rejected_IsNotAddedToRecipients()
        {
            var handler = new TestMilterHandler { RcptTo = rcpt => rcpt.Address.StartsWith("bad") ? MilterResult.RejectWith("Unknown user") : MilterResult.Continue };
            var session = await CreateNegotiatedSessionAsync(handler);

            await SendAsync(session, MilterFrames.Build('M', "<a@b.de>"));
            var frames = await SendAsync(session, MilterFrames.Build('R', "<bad@b.de>"));
            await SendAsync(session, MilterFrames.Build('R', "<good@b.de>"));

            Assert.AreEqual('y', frames.Single().Code);
            Assert.AreEqual("550 5.7.1 Unknown user\0", frames.Single().PayloadText);
            Assert.AreEqual("good@b.de", session.Context.Recipients.Single().Address);
        }

        [TestMethod]
        public async Task Header_ParsesNameAndValue()
        {
            var handler = new TestMilterHandler();
            var session = await CreateNegotiatedSessionAsync(handler);

            await SendAsync(session, MilterFrames.Build('L', "Subject", "Hällo"));

            Assert.AreEqual(new MilterHeader("Subject", "Hällo"), session.Context.Headers.Single());
        }

        [TestMethod]
        public async Task Quit_NoResponse_SessionClosed()
        {
            var session = await CreateNegotiatedSessionAsync(new TestMilterHandler());

            var frames = await SendAsync(session, "00-00-00-01-51");

            Assert.AreEqual(0, frames.Count);
            Assert.IsTrue(session.IsClosed);
        }

        [TestMethod]
        public async Task Abort_NoResponse_ResetsTransaction()
        {
            var handler = new TestMilterHandler();
            var session = await CreateNegotiatedSessionAsync(handler);

            await SendAsync(session, StalwartMacroConnect);
            await SendAsync(session, StalwartMacroMail);
            await SendAsync(session, StalwartMail);
            await SendAsync(session, StalwartRcpt);
            var frames = await SendAsync(session, MilterFrames.Build('A', Array.Empty<byte>()));

            Assert.AreEqual(0, frames.Count);
            Assert.IsNull(session.Context.Sender);
            Assert.AreEqual(0, session.Context.Recipients.Count);
            Assert.IsNull(session.Context.GetMacro("mail_addr"), "Message macros are reset");
            Assert.AreEqual("172.17.0.1", session.Context.GetMacro("client_addr"), "Connection macros are kept");
            Assert.IsTrue(handler.Events.Contains("abort"));
        }

        [TestMethod]
        public async Task EndOfMessage_ModificationsAreSentBeforeFinalReply()
        {
            var handler = new TestMilterHandler
            {
                Actions = MilterActions.AddHeaders | MilterActions.ChangeHeaders | MilterActions.AddRecipient,
                EndOfMessage = context =>
                {
                    context.AddHeader("X-Test", "1");
                    context.DeleteHeader("X-Spam", 2);
                    context.AddRecipient("archive@test.de");
                    return MilterResult.Accept;
                },
            };
            var session = await CreateNegotiatedSessionAsync(handler);

            var frames = await SendAsync(session, MilterFrames.Build('E', Array.Empty<byte>()));

            CollectionAssert.AreEqual(new[] { 'h', 'm', '+', 'a' }, frames.Select(o => o.Code).ToArray());
            Assert.AreEqual("X-Test\01\0", frames[0].PayloadText);
            CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 2 }, frames[1].Payload[..4]);
            Assert.AreEqual("X-Spam\0\0", System.Text.Encoding.ASCII.GetString(frames[1].Payload[4..]));
            Assert.AreEqual("<archive@test.de>\0", frames[2].PayloadText);
        }

        [TestMethod]
        public async Task EndOfMessage_WithPayload_IsTreatedAsLastBodyChunk()
        {
            var handler = new TestMilterHandler();
            var session = await CreateNegotiatedSessionAsync(handler);

            await SendAsync(session, MilterFrames.Build('B', "Hello "u8.ToArray()));
            var frames = await SendAsync(session, MilterFrames.Build('E', "World"u8.ToArray()));

            Assert.AreEqual('c', frames.Single().Code);
            Assert.AreEqual("Hello World", System.Text.Encoding.ASCII.GetString(handler.Body.ToArray()));
        }

        [TestMethod]
        public async Task EndOfMessage_NotNegotiatedModification_AnswersWithTempFail()
        {
            var handler = new TestMilterHandler
            {
                EndOfMessage = context =>
                {
                    context.AddHeader("X-Test", "1");
                    return MilterResult.Continue;
                },
            };
            var session = await CreateNegotiatedSessionAsync(handler);

            var frames = await SendAsync(session, MilterFrames.Build('E', Array.Empty<byte>()));

            Assert.AreEqual('t', frames.Single().Code);
        }

        [TestMethod]
        public async Task HandlerException_AnswersWithTempFail()
        {
            var handler = new TestMilterHandler { MailFrom = _ => throw new InvalidOperationException("boom") };
            var session = await CreateNegotiatedSessionAsync(handler);

            var frames = await SendAsync(session, StalwartMail);

            Assert.AreEqual('t', frames.Single().Code);
        }

        [TestMethod]
        public async Task BodySkip_OnlyWhenNegotiated()
        {
            var handler = new TestMilterHandler { BodyChunk = _ => MilterResult.Skip };

            var withSkip = await CreateNegotiatedSessionAsync(handler, mtaProtocol: (uint)MilterProtocolOptions.Skip);
            Assert.AreEqual('s', (await SendAsync(withSkip, MilterFrames.Build('B', "x"u8.ToArray()))).Single().Code);

            var withoutSkip = await CreateNegotiatedSessionAsync(handler, mtaProtocol: 0);
            Assert.AreEqual('c', (await SendAsync(withoutSkip, MilterFrames.Build('B', "x"u8.ToArray()))).Single().Code);
        }

        [TestMethod]
        public void ReplyText_IsSanitized()
        {
            var result = MilterResult.Reply(550, "100% spam\r\nInjected: header", "5.7.1");

            Assert.AreEqual("550 5.7.1 100%% spam  Injected: header", result.ReplyText);
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => MilterResult.Reply(250, "ok"));
            Assert.ThrowsExactly<ArgumentException>(() => MilterResult.Reply(550, "x", "4.7.1"));
        }

        [TestMethod]
        public async Task CommandBeforeNegotiation_IsProtocolError()
        {
            var session = new MilterSession(new TestMilterHandler());

            await Assert.ThrowsExactlyAsync<MilterProtocolException>(() => SendAsync(session, StalwartConnect));
        }

        [TestMethod]
        public async Task UnknownCommand_IsProtocolError()
        {
            var session = await CreateNegotiatedSessionAsync(new TestMilterHandler());

            await Assert.ThrowsExactlyAsync<MilterProtocolException>(() => SendAsync(session, MilterFrames.Build('Z', Array.Empty<byte>())));
        }

        [TestMethod]
        [DataRow(1)]
        [DataRow(3)]
        [DataRow(7)]
        [DataRow(int.MaxValue)]
        public async Task RunAsync_FragmentedAndCoalescedFrames(int chunkSize)
        {
            var input = new[]
            {
                ByteHelper.HexToByteArray(StalwartOptneg),
                ByteHelper.HexToByteArray(StalwartMacroConnect),
                ByteHelper.HexToByteArray(StalwartConnect),
                MilterFrames.Build('H', "client.example"),
                ByteHelper.HexToByteArray(StalwartMacroMail),
                ByteHelper.HexToByteArray(StalwartMail),
                ByteHelper.HexToByteArray(StalwartRcpt),
                MilterFrames.Build('T', Array.Empty<byte>()),
                MilterFrames.Build('L', "Subject", "Test"),
                MilterFrames.Build('N', Array.Empty<byte>()),
                MilterFrames.Build('B', new byte[70000 - 1]),
                MilterFrames.Build('E', Array.Empty<byte>()),
                ByteHelper.HexToByteArray("00-00-00-01-51"),
            }.SelectMany(o => o).ToArray();

            var handler = new TestMilterHandler
            {
                Actions = MilterActions.AddHeaders,
                EndOfMessage = context =>
                {
                    context.AddHeader("X-Recipients", context.Recipients.Count.ToString());
                    return MilterResult.Continue;
                },
            };

            var stream = new ChunkedDuplexStream(input, chunkSize);
            var session = new MilterSession(handler, LoggerHelper.GetLogger<MilterSession>().Object);

            await session.RunAsync(stream);

            var frames = MilterFrames.Parse(stream.Output.ToArray());
            CollectionAssert.AreEqual(
                new[] { 'O', 'c', 'c', 'c', 'c', 'c', 'c', 'c', 'c', 'h', 'c' },
                frames.Select(o => o.Code).ToArray());
            Assert.AreEqual("X-Recipients\01\0", frames[9].PayloadText);
            CollectionAssert.AreEqual(
                new[] { "connect", "helo:client.example", "mail:sender@test.de", "rcpt:test@test.de", "header:Subject=Test", "body", "eom", "close" },
                handler.Events);
            Assert.AreEqual(69999, handler.Body.Count);
        }

        [TestMethod]
        public async Task RunAsync_FrameTooLarge_ClosesConnection()
        {
            var stream = new ChunkedDuplexStream(ByteHelper.HexToByteArray("7F-FF-FF-FF-4F"), int.MaxValue);
            var handler = new TestMilterHandler();

            await new MilterSession(handler).RunAsync(stream);

            Assert.AreEqual(0, stream.Output.Length);
            CollectionAssert.AreEqual(new[] { "close" }, handler.Events);
        }

        [TestMethod]
        public async Task Server_TcpRoundtrip_ConcurrentConnections()
        {
            await using var server = new MilterServer(
                new IPEndPoint(IPAddress.Loopback, 0),
                () => new TestMilterHandler { Connect = _ => MilterResult.TempFail });
            server.Start();

            var port = ((IPEndPoint)server.LocalEndPoint!).Port;

            async Task<char[]> ClientAsync()
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port);
                var stream = client.GetStream();

                var request = MilterFrames.OptionNegotiation().Concat(ByteHelper.HexToByteArray(StalwartConnect)).ToArray();
                await stream.WriteAsync(request);

                var buffer = new byte[4 + 13 + 4 + 1];
                await stream.ReadExactlyAsync(buffer);

                await stream.WriteAsync(ByteHelper.HexToByteArray("00-00-00-01-51"));
                return MilterFrames.Parse(buffer).Select(o => o.Code).ToArray();
            }

            var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ClientAsync()));

            foreach (var codes in results)
            {
                CollectionAssert.AreEqual(new[] { 'O', 't' }, codes);
            }
        }
    }
}
