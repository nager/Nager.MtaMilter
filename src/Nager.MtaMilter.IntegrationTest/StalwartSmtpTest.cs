using Nager.MtaMilter.IntegrationTest.Helpers;

[assembly: DoNotParallelize]

namespace Nager.MtaMilter.IntegrationTest
{
    /// <summary>
    /// Runs a real SMTP dialog against Stalwart (Docker) which consults the milter of this library.
    /// Only the SMTP replies seen by the client (and what the milter received) are checked.
    /// </summary>
    [TestClass]
    [TestCategory("Integration")]
    public sealed class StalwartSmtpTest
    {
        private const string Sender = "sender@extern.example";
        private const string Recipient = "test@test.de";

        private static StalwartEnvironment? _environment;

        public TestContext TestContext { get; set; } = null!;

        private static StalwartEnvironment Environment => _environment ?? throw new InvalidOperationException("Environment not started");

        [ClassInitialize]
        public static async Task ClassInitialize(TestContext testContext)
        {
            try
            {
                _environment = await StalwartEnvironment.StartAsync(testContext.CancellationToken);
            }
            catch (Exception exception) when (IsDockerUnavailable(exception) && !IsContinuousIntegration())
            {
                Assert.Inconclusive($"Docker is not available, skipping Stalwart integration tests: {exception.Message}");
            }
        }

        [ClassCleanup]
        public static async Task ClassCleanup()
        {
            if (_environment is not null)
            {
                await _environment.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Connect_MilterContinues_Greeting220()
        {
            await using var client = await Environment.ConnectSmtpAsync(this.TestContext.CancellationToken);

            Assert.AreEqual(220, client.Greeting.Code, client.Greeting.ToString());
        }

        [TestMethod]
        public async Task Ehlo_RejectedByMilter_550()
        {
            await using var client = await Environment.ConnectSmtpAsync(this.TestContext.CancellationToken);

            var reply = await client.EhloAsync(RuleMilterHandler.BlockedHelo, this.TestContext.CancellationToken);

            Assert.AreEqual(550, reply.Code, reply.ToString());
            StringAssert.Contains(reply.Text, "Bad HELO");
        }

        [TestMethod]
        public async Task MailFrom_RejectedByMilter_CustomReply()
        {
            await using var client = await this.ConnectAndEhloAsync();

            var reply = await client.MailFromAsync($"someone{RuleMilterHandler.BlockedSenderDomain}", this.TestContext.CancellationToken);

            Assert.AreEqual(new SmtpReply(550, "5.7.1 Sender domain is blocked"), reply);
        }

        [TestMethod]
        public async Task RcptTo_RejectedByMilter_OtherRecipientAccepted()
        {
            var subject = NewSubject();
            await using var client = await this.ConnectAndEhloAsync();

            Assert.AreEqual(250, (await client.MailFromAsync(Sender, this.TestContext.CancellationToken)).Code);

            var rejected = await client.RcptToAsync(RuleMilterHandler.UnknownRecipient, this.TestContext.CancellationToken);
            var accepted = await client.RcptToAsync(Recipient, this.TestContext.CancellationToken);
            var data = await client.DataAsync(Message(subject, "Hello"), this.TestContext.CancellationToken);

            Assert.AreEqual(new SmtpReply(550, "5.1.1 No such user here"), rejected);
            Assert.AreEqual(250, accepted.Code, accepted.ToString());
            Assert.AreEqual(250, data.Code, data.ToString());

            var received = GetReceivedMessage(subject);
            CollectionAssert.AreEqual(new[] { Recipient }, received.Recipients.ToArray(), "Only the accepted recipient reaches the end of message");
        }

        [TestMethod]
        public async Task Data_MilterContinues_MessageQueued()
        {
            var subject = NewSubject();

            var reply = await this.SendMessageAsync(subject, "Hello World");

            Assert.AreEqual(250, reply.Code, reply.ToString());

            var received = GetReceivedMessage(subject);
            Assert.AreEqual(Sender, received.Sender);
            CollectionAssert.AreEqual(new[] { Recipient }, received.Recipients.ToArray());
        }

        [TestMethod]
        public async Task Data_RejectedByMilter_550()
        {
            var reply = await this.SendMessageAsync(NewSubject(), $"Attachment contains {RuleMilterHandler.RejectMarker}");

            Assert.AreEqual(new SmtpReply(550, "5.7.1 Virus found"), reply);
        }

        [TestMethod]
        public async Task Data_TempFailByMilter_451()
        {
            var reply = await this.SendMessageAsync(NewSubject(), RuleMilterHandler.TempFailMarker);

            Assert.AreEqual(new SmtpReply(451, "4.7.1 Try again later"), reply);
        }

        [TestMethod]
        public async Task Data_DiscardedByMilter_ClientSees250()
        {
            var reply = await this.SendMessageAsync(NewSubject(), RuleMilterHandler.DiscardMarker);

            Assert.AreEqual(250, reply.Code, reply.ToString());
        }

        [TestMethod]
        public async Task Data_MilterModifiesMessage_Accepted()
        {
            // Header, recipient and body modifications must be valid milter frames, otherwise Stalwart answers 451
            var reply = await this.SendMessageAsync(NewSubject(), RuleMilterHandler.ModifyMarker);

            Assert.AreEqual(250, reply.Code, reply.ToString());
        }

        [TestMethod]
        public async Task Data_LargeMessage_AllBodyChunksReceived()
        {
            var subject = NewSubject();
            var line = new string('x', 998);
            var body = string.Join("\r\n", Enumerable.Repeat(line, 500));

            var reply = await this.SendMessageAsync(subject, body);

            Assert.AreEqual(250, reply.Code, reply.ToString());

            var received = GetReceivedMessage(subject);
            Assert.AreEqual(500 * (998 + 2), received.BodyLength, "Body of ~500 KB is split into several SMFIC_BODY frames");
        }

        [TestMethod]
        public async Task Session_MultipleMessages_EachMessageReachesMilter()
        {
            var subjects = new[] { NewSubject(), NewSubject(), NewSubject() };
            await using var client = await this.ConnectAndEhloAsync();

            foreach (var subject in subjects)
            {
                Assert.AreEqual(250, (await client.MailFromAsync(Sender, this.TestContext.CancellationToken)).Code);
                Assert.AreEqual(250, (await client.RcptToAsync(Recipient, this.TestContext.CancellationToken)).Code);
                var data = await client.DataAsync(Message(subject, "Hello"), this.TestContext.CancellationToken);
                Assert.AreEqual(250, data.Code, data.ToString());
            }

            foreach (var subject in subjects)
            {
                GetReceivedMessage(subject);
            }
        }

        #region Helpers

        private async Task<SmtpTestClient> ConnectAndEhloAsync()
        {
            var client = await Environment.ConnectSmtpAsync(this.TestContext.CancellationToken);
            Assert.AreEqual(220, client.Greeting.Code, client.Greeting.ToString());

            var ehlo = await client.EhloAsync("client.extern.example", this.TestContext.CancellationToken);
            Assert.AreEqual(250, ehlo.Code, ehlo.ToString());

            return client;
        }

        private async Task<SmtpReply> SendMessageAsync(string subject, string body)
        {
            await using var client = await this.ConnectAndEhloAsync();

            var mail = await client.MailFromAsync(Sender, this.TestContext.CancellationToken);
            Assert.AreEqual(250, mail.Code, mail.ToString());

            var rcpt = await client.RcptToAsync(Recipient, this.TestContext.CancellationToken);
            Assert.AreEqual(250, rcpt.Code, rcpt.ToString());

            return await client.DataAsync(Message(subject, body), this.TestContext.CancellationToken);
        }

        private static string NewSubject() => $"Test {Guid.NewGuid():N}";

        private static string Message(string subject, string body)
        {
            return $"From: {Sender}\r\n" +
                $"To: {Recipient}\r\n" +
                $"Subject: {subject}\r\n" +
                $"Message-ID: <{Guid.NewGuid():N}@extern.example>\r\n" +
                $"Date: {DateTimeOffset.UtcNow:R}\r\n" +
                "\r\n" +
                body;
        }

        private static ReceivedMessage GetReceivedMessage(string subject)
        {
            var received = Environment.ReceivedMessages.Where(o => o.Subject == subject).ToArray();
            Assert.HasCount(1, received, $"The milter should have received the message '{subject}' exactly once");
            return received[0];
        }

        /// <summary>
        /// On a CI server (GitHub Actions and most others set CI=true) a missing Docker must fail the build instead of skipping the tests
        /// </summary>
        private static bool IsContinuousIntegration()
        {
            return string.Equals(System.Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDockerUnavailable(Exception exception)
        {
            return exception.GetType().Name is "DockerUnavailableException"
                || exception.InnerException?.GetType().Name is "DockerUnavailableException";
        }

        #endregion
    }
}
