using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Nager.MtaMilter
{
    /// <summary>
    /// Milter server for TCP (<c>inet:host:port</c>) or unix domain sockets (<c>unix:/path</c>).
    /// Every MTA connection gets its own <see cref="MilterHandler"/> and is processed independently.
    /// </summary>
    public sealed class MilterServer : IAsyncDisposable
    {
        private readonly EndPoint _endPoint;
        private readonly Func<MilterHandler> _handlerFactory;
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger _logger;
        private readonly MilterOptions _options;
        private readonly ConcurrentDictionary<Task, byte> _connections = new();
        private readonly SemaphoreSlim _connectionLimit;

        private Socket? _listener;
        private CancellationTokenSource? _cancellation;
        private Task? _acceptLoop;

        /// <summary>
        /// Creates a new milter server
        /// </summary>
        /// <param name="endPoint">e.g. <c>new IPEndPoint(IPAddress.Loopback, 11332)</c> or <c>new UnixDomainSocketEndPoint("/run/milter.sock")</c></param>
        /// <param name="handlerFactory">Creates the handler for a new connection</param>
        /// <param name="loggerFactory">Optional logger factory</param>
        /// <param name="options">Optional options</param>
        public MilterServer(
            EndPoint endPoint,
            Func<MilterHandler> handlerFactory,
            ILoggerFactory? loggerFactory = null,
            MilterOptions? options = null)
        {
            this._endPoint = endPoint ?? throw new ArgumentNullException(nameof(endPoint));
            this._handlerFactory = handlerFactory ?? throw new ArgumentNullException(nameof(handlerFactory));
            this._loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
            this._logger = this._loggerFactory.CreateLogger<MilterServer>();
            this._options = options ?? new MilterOptions();
            this._connectionLimit = new SemaphoreSlim(this._options.MaxConcurrentConnections);
        }

        /// <summary>
        /// Endpoint the server is bound to (useful with port 0)
        /// </summary>
        public EndPoint? LocalEndPoint => this._listener?.LocalEndPoint;

        /// <summary>
        /// Number of currently open MTA connections
        /// </summary>
        public int ActiveConnections => this._connections.Count;

        /// <summary>
        /// Bind the socket and start accepting connections
        /// </summary>
        public void Start()
        {
            if (this._listener is not null)
            {
                throw new InvalidOperationException("Server already started");
            }

            var protocolType = this._endPoint is UnixDomainSocketEndPoint ? ProtocolType.Unspecified : ProtocolType.Tcp;
            var listener = new Socket(this._endPoint.AddressFamily, SocketType.Stream, protocolType);

            try
            {
                if (this._endPoint is IPEndPoint)
                {
                    listener.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                }

                listener.Bind(this._endPoint);
                listener.Listen(backlog: 128);
            }
            catch
            {
                listener.Dispose();
                throw;
            }

            this._listener = listener;
            this._cancellation = new CancellationTokenSource();
            this._acceptLoop = this.AcceptLoopAsync(this._cancellation.Token);

            Log.ServerStarted(this._logger, listener.LocalEndPoint?.ToString());
        }

        /// <summary>
        /// Stop accepting connections and wait for open connections to finish
        /// </summary>
        public async Task StopAsync(CancellationToken cancellationToken = default)
        {
            if (this._listener is null || this._cancellation is null)
            {
                return;
            }

            this._cancellation.Cancel();
            this._listener.Dispose();

            if (this._acceptLoop is not null)
            {
                await this._acceptLoop.ConfigureAwait(false);
            }

            try
            {
                await Task.WhenAll(this._connections.Keys).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Caller gave up waiting
            }

            if (this._endPoint is UnixDomainSocketEndPoint unixEndPoint)
            {
                TryDeleteSocketFile(unixEndPoint);
            }

            this._cancellation.Dispose();
            this._cancellation = null;
            this._listener = null;
            this._acceptLoop = null;
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await this.StopAsync().ConfigureAwait(false);
            this._connectionLimit.Dispose();
        }

        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            var listener = this._listener!;

            while (!cancellationToken.IsCancellationRequested)
            {
                Socket socket;
                try
                {
                    await this._connectionLimit.WaitAsync(cancellationToken).ConfigureAwait(false);
                    socket = await listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException exception)
                {
                    this._connectionLimit.Release();
                    Log.ConnectionFailed(this._logger, exception, null);
                    continue;
                }

                var connectionTask = this.HandleConnectionAsync(socket, cancellationToken);
                this._connections.TryAdd(connectionTask, 0);
                _ = connectionTask.ContinueWith(
                    (task, state) => ((ConcurrentDictionary<Task, byte>)state!).TryRemove(task, out _),
                    this._connections,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        private async Task HandleConnectionAsync(Socket socket, CancellationToken cancellationToken)
        {
            // Leave the accept loop immediately
            await Task.Yield();

            var remoteEndPoint = socket.RemoteEndPoint?.ToString();
            Log.ConnectionAccepted(this._logger, remoteEndPoint);

            try
            {
                if (socket.ProtocolType == ProtocolType.Tcp)
                {
                    socket.NoDelay = true;
                }

                await using var stream = new NetworkStream(socket, ownsSocket: true);
                var session = new MilterSession(this._handlerFactory(), this._loggerFactory.CreateLogger<MilterSession>(), this._options);
                await session.RunAsync(stream, cancellationToken).ConfigureAwait(false);

                Log.ConnectionClosed(this._logger, remoteEndPoint);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Server shutdown
            }
            catch (Exception exception)
            {
                Log.ConnectionFailed(this._logger, exception, remoteEndPoint);
            }
            finally
            {
                socket.Dispose();
                this._connectionLimit.Release();
            }
        }

        private static void TryDeleteSocketFile(UnixDomainSocketEndPoint endPoint)
        {
            try
            {
                var path = endPoint.ToString();
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                // Best effort
            }
            catch (UnauthorizedAccessException)
            {
                // Best effort
            }
        }
    }
}
