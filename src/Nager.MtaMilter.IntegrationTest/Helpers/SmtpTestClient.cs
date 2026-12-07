using System.Net.Sockets;
using System.Text;

namespace Nager.MtaMilter.IntegrationTest.Helpers
{
    /// <summary>
    /// SMTP reply (code and the text of the last line)
    /// </summary>
    public sealed record SmtpReply(int Code, string Text)
    {
        public override string ToString() => $"{this.Code} {this.Text}";
    }

    /// <summary>
    /// Minimal SMTP client that exposes the raw replies of the server
    /// </summary>
    public sealed class SmtpTestClient : IAsyncDisposable
    {
        private readonly TcpClient _tcpClient;
        private readonly StreamReader _reader;
        private readonly Stream _stream;

        private SmtpTestClient(TcpClient tcpClient)
        {
            this._tcpClient = tcpClient;
            this._stream = tcpClient.GetStream();
            this._reader = new StreamReader(this._stream, Encoding.ASCII);
        }

        /// <summary>
        /// Reply to the connection (banner)
        /// </summary>
        public SmtpReply Greeting { get; private set; } = new(0, string.Empty);

        public static async Task<SmtpTestClient> ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
        {
            var tcpClient = new TcpClient { ReceiveTimeout = 30_000, SendTimeout = 30_000 };
            await tcpClient.ConnectAsync(host, port, cancellationToken);

            var client = new SmtpTestClient(tcpClient);
            client.Greeting = await client.ReadReplyAsync(cancellationToken);
            return client;
        }

        public Task<SmtpReply> EhloAsync(string name, CancellationToken cancellationToken = default) => this.CommandAsync($"EHLO {name}", cancellationToken);

        public Task<SmtpReply> MailFromAsync(string address, CancellationToken cancellationToken = default) => this.CommandAsync($"MAIL FROM:<{address}>", cancellationToken);

        public Task<SmtpReply> RcptToAsync(string address, CancellationToken cancellationToken = default) => this.CommandAsync($"RCPT TO:<{address}>", cancellationToken);

        /// <summary>
        /// Sends DATA and, if the server is ready (354), the message. Returns the final reply.
        /// </summary>
        public async Task<SmtpReply> DataAsync(string message, CancellationToken cancellationToken = default)
        {
            var reply = await this.CommandAsync("DATA", cancellationToken);
            if (reply.Code != 354)
            {
                return reply;
            }

            var builder = new StringBuilder(message.Length + 16);
            foreach (var line in message.Replace("\r\n", "\n").Split('\n'))
            {
                // Dot stuffing (RFC 5321 4.5.2)
                builder.Append(line.StartsWith('.') ? "." + line : line).Append("\r\n");
            }
            builder.Append(".\r\n");

            await this._stream.WriteAsync(Encoding.UTF8.GetBytes(builder.ToString()), cancellationToken);
            return await this.ReadReplyAsync(cancellationToken);
        }

        public async Task<SmtpReply> CommandAsync(string command, CancellationToken cancellationToken = default)
        {
            await this._stream.WriteAsync(Encoding.ASCII.GetBytes(command + "\r\n"), cancellationToken);
            return await this.ReadReplyAsync(cancellationToken);
        }

        private async Task<SmtpReply> ReadReplyAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                var line = await this._reader.ReadLineAsync(cancellationToken)
                    ?? throw new IOException("Connection closed by the SMTP server");

                // Multi-line replies use "250-" for all but the last line
                if (line.Length >= 4 && line[3] == '-')
                {
                    continue;
                }

                var code = int.Parse(line.AsSpan(0, 3));
                var text = line.Length > 4 ? line[4..] : string.Empty;
                return new SmtpReply(code, text);
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (this._tcpClient.Connected)
                {
                    await this.CommandAsync("QUIT");
                }
            }
            catch (IOException)
            {
                // Server already closed the connection
            }
            catch (SocketException)
            {
                // Server already closed the connection
            }

            this._reader.Dispose();
            this._tcpClient.Dispose();
        }
    }
}
