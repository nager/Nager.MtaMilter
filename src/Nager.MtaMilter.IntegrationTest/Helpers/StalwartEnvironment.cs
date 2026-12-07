using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nager.MtaMilter.IntegrationTest.Helpers
{
    /// <summary>
    /// Stalwart mail server in a container, configured to consult a <see cref="MilterServer"/>
    /// that runs in the test process.
    /// </summary>
    public sealed class StalwartEnvironment : IAsyncDisposable
    {
        public const string Image = "stalwartlabs/stalwart:v1.2.3";

        private const int SmtpPort = 25;
        private const int HttpPort = 8080;
        private const string AdminUser = "admin";

        private readonly IContainer _container;
        private readonly MilterServer _milterServer;
        private readonly string _adminPassword;
        private readonly Func<int> _milterConnectionCount;

        private StalwartEnvironment(
            IContainer container,
            MilterServer milterServer,
            string adminPassword,
            ConcurrentQueue<ReceivedMessage> receivedMessages,
            Func<int> milterConnectionCount)
        {
            this._container = container;
            this._milterServer = milterServer;
            this._adminPassword = adminPassword;
            this.ReceivedMessages = receivedMessages;
            this._milterConnectionCount = milterConnectionCount;
        }

        /// <summary>
        /// Messages the milter received at end of message
        /// </summary>
        public ConcurrentQueue<ReceivedMessage> ReceivedMessages { get; }

        public string SmtpHost => this._container.Hostname;

        public int SmtpMappedPort => this._container.GetMappedPublicPort(SmtpPort);

        /// <summary>
        /// Opens an SMTP session. A connection that is closed before the greeting is an infrastructure
        /// hiccup (listener or port forwarding not ready), never a milter decision (that would be a 4xx/5xx greeting),
        /// so it is retried a few times.
        /// </summary>
        public async Task<SmtpTestClient> ConnectSmtpAsync(CancellationToken cancellationToken = default)
        {
            const int maxAttempts = 5;

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await SmtpTestClient.ConnectAsync(this.SmtpHost, this.SmtpMappedPort, cancellationToken);
                }
                catch (IOException) when (attempt < maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);
                }
            }
        }

        public static async Task<StalwartEnvironment> StartAsync(CancellationToken cancellationToken = default)
        {
            var receivedMessages = new ConcurrentQueue<ReceivedMessage>();
            var milterConnections = 0;

            // The container reaches the milter through host.docker.internal, so listen on all interfaces
            var milterServer = new MilterServer(new IPEndPoint(IPAddress.Any, 0), () =>
            {
                Interlocked.Increment(ref milterConnections);
                return new RuleMilterHandler(receivedMessages);
            });
            milterServer.Start();
            var milterPort = ((IPEndPoint)milterServer.LocalEndPoint!).Port;

            var adminPassword = $"Admin-{Guid.NewGuid():N}";

            var container = new ContainerBuilder(Image)
                // Only the data store is configured in the file, everything else is set through the API
                .WithResourceMapping(Encoding.UTF8.GetBytes("""{"@type":"RocksDb","path":"/var/lib/stalwart/"}"""), FilePath.Of("/etc/stalwart/config.json"))
                .WithEnvironment("STALWART_RECOVERY_ADMIN", $"{AdminUser}:{adminPassword}")
                .WithPortBinding(SmtpPort, true)
                .WithPortBinding(HttpPort, true)
                .WithExtraHost("host.docker.internal", "host-gateway")
                .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request
                    .ForPort(HttpPort)
                    .ForPath("/jmap/session")
                    .WithBasicAuthentication(AdminUser, adminPassword)))
                .Build();

            var environment = new StalwartEnvironment(container, milterServer, adminPassword, receivedMessages, () => Volatile.Read(ref milterConnections));

            try
            {
                await container.StartAsync(cancellationToken);
                await environment.ConfigureAsync(milterPort, cancellationToken);
                await environment.WaitForMilterAsync(cancellationToken);
            }
            catch
            {
                await environment.DisposeAsync();
                throw;
            }

            return environment;
        }

        private async Task ConfigureAsync(int milterPort, CancellationToken cancellationToken)
        {
            // Domain with two mailboxes, the milter and no inbound rate limits (the tests open many sessions per second)
            var setup = await this.JmapAsync(
                [
                    Call("x:Domain/set", new JsonObject
                    {
                        ["create"] = new JsonObject
                        {
                            ["dom"] = new JsonObject
                            {
                                ["name"] = "test.de",
                                ["certificateManagement"] = new JsonObject { ["@type"] = "Manual" },
                                ["dkimManagement"] = new JsonObject { ["@type"] = "Manual" },
                                ["dnsManagement"] = new JsonObject { ["@type"] = "Manual" },
                            },
                        },
                    }, "0"),
                    Call("x:Account/set", new JsonObject
                    {
                        ["create"] = new JsonObject
                        {
                            ["test"] = new JsonObject { ["@type"] = "User", ["name"] = "test", ["domainId"] = "#dom" },
                            ["archive"] = new JsonObject { ["@type"] = "User", ["name"] = "archive", ["domainId"] = "#dom" },
                        },
                    }, "1"),
                    Call("x:MtaMilter/set", new JsonObject
                    {
                        ["create"] = new JsonObject
                        {
                            ["milter"] = new JsonObject
                            {
                                ["host"] = "host.docker.internal",
                                ["port"] = milterPort,
                                ["protocolVersion"] = "v6",
                                ["stages"] = new JsonObject { ["connect"] = true, ["ehlo"] = true, ["mail"] = true, ["rcpt"] = true, ["data"] = true },
                                ["enable"] = new JsonObject { ["else"] = "true" },
                                ["tempFailOnError"] = true,
                            },
                        },
                    }, "2"),
                    Call("x:MtaInboundThrottle/get", new JsonObject { ["ids"] = null, ["properties"] = new JsonArray("id") }, "3"),
                    // Server log on stdout, written to STALWART_LOG_FILE when the environment is disposed
                    Call("x:Tracer/set", new JsonObject
                    {
                        ["create"] = new JsonObject
                        {
                            ["stdout"] = new JsonObject
                            {
                                ["@type"] = "Stdout",
                                ["enable"] = true,
                                ["level"] = "info",
                                ["ansi"] = false,
                                ["buffered"] = false,
                                ["lossy"] = false,
                                ["multiline"] = false,
                                ["eventsPolicy"] = "exclude",
                                ["events"] = new JsonObject(),
                            },
                        },
                    }, "4"),
                ],
                cancellationToken);

            var throttleUpdates = new JsonObject();
            foreach (var throttle in setup[3]![1]!["list"]!.AsArray())
            {
                throttleUpdates[throttle!["id"]!.GetValue<string>()] = new JsonObject { ["enable"] = false };
            }

            await this.JmapAsync(
                [
                    Call("x:MtaInboundThrottle/set", new JsonObject { ["update"] = throttleUpdates }, "0"),
                    // All test sessions come from the same Docker gateway address, so never ban it
                    Call("x:Security/set", new JsonObject
                    {
                        ["update"] = new JsonObject
                        {
                            ["singleton"] = new JsonObject
                            {
                                ["abuseBanRate"] = null,
                                ["authBanRate"] = null,
                                ["loiterBanRate"] = null,
                                ["scanBanRate"] = null,
                            },
                        },
                    }, "1"),
                    Call("x:Action/set", new JsonObject { ["create"] = new JsonObject { ["reload"] = new JsonObject { ["@type"] = "ReloadSettings" } } }, "2"),
                ],
                cancellationToken);
        }

        /// <summary>
        /// The milter is consulted at connect, so a 220 greeting proves that Stalwart reaches it
        /// (an unreachable milter is answered with 451 because of tempFailOnError)
        /// </summary>
        private async Task WaitForMilterAsync(CancellationToken cancellationToken)
        {
            SmtpReply? lastGreeting = null;

            for (var attempt = 0; attempt < 30; attempt++)
            {
                try
                {
                    await using var client = await this.ConnectSmtpAsync(cancellationToken);
                    lastGreeting = client.Greeting;
                    if (client.Greeting.Code == 220 && this._milterConnectionCount() > 0)
                    {
                        return;
                    }
                }
                catch (IOException)
                {
                    // Listener not ready yet
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }

            throw new InvalidOperationException($"Stalwart does not consult the milter, last greeting: {lastGreeting}");
        }

        private async Task<JsonArray> JmapAsync(JsonArray methodCalls, CancellationToken cancellationToken)
        {
            using var httpClient = new HttpClient
            {
                BaseAddress = new Uri($"http://{this._container.Hostname}:{this._container.GetMappedPublicPort(HttpPort)}"),
            };
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{AdminUser}:{this._adminPassword}")));

            var request = new JsonObject
            {
                ["using"] = new JsonArray("urn:ietf:params:jmap:core", "urn:stalwart:jmap"),
                ["methodCalls"] = methodCalls,
            };

            using var response = await httpClient.PostAsJsonAsync("/jmap", request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            response.EnsureSuccessStatusCode();

            var methodResponses = JsonNode.Parse(body)!["methodResponses"]!.AsArray();
            foreach (var methodResponse in methodResponses)
            {
                var name = methodResponse![0]!.GetValue<string>();
                var arguments = methodResponse[1]!.AsObject();

                if (name == "error"
                    || arguments["notCreated"] is JsonObject { Count: > 0 }
                    || arguments["notUpdated"] is JsonObject { Count: > 0 })
                {
                    throw new InvalidOperationException($"Stalwart configuration failed: {methodResponse.ToJsonString(new JsonSerializerOptions { WriteIndented = true })}");
                }
            }

            return methodResponses;
        }

        /// <summary>
        /// Writes the Stalwart log to the file named by STALWART_LOG_FILE (used by the CI to upload it)
        /// </summary>
        private async Task WriteServerLogAsync()
        {
            var logFile = System.Environment.GetEnvironmentVariable("STALWART_LOG_FILE");
            if (string.IsNullOrEmpty(logFile) || this._container.State != TestcontainersStates.Running)
            {
                return;
            }

            try
            {
                var (stdout, stderr) = await this._container.GetLogsAsync();
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logFile))!);
                await File.WriteAllTextAsync(logFile, stdout + stderr);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The log is only a diagnostic aid
            }
        }

        private static JsonArray Call(string method, JsonObject arguments, string callId) => new(method, arguments, callId);

        public async ValueTask DisposeAsync()
        {
            await this.WriteServerLogAsync();
            await this._container.DisposeAsync();
            await this._milterServer.DisposeAsync();
        }
    }
}
