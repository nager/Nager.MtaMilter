using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nager.MtaMilter.Models;
using Nager.MtaMilter.Protocol;
using System.Buffers;
using System.Buffers.Binary;
using System.Net;

namespace Nager.MtaMilter
{
    /// <summary>
    /// Milter protocol state machine for one MTA connection.
    /// Handles framing (fragmented and coalesced TCP packets), option negotiation,
    /// macros, the envelope and the replies required by the protocol.
    /// </summary>
    public sealed class MilterSession
    {
        /// <summary>
        /// Highest protocol version implemented (Sendmail 8.14+, Postfix 2.6+)
        /// </summary>
        public const uint SupportedProtocolVersion = 6;

        /// <summary>
        /// Protocol options this implementation knows how to handle
        /// </summary>
        private const MilterProtocolOptions SupportedProtocolOptions =
            MilterProtocolOptions.NoConnect |
            MilterProtocolOptions.NoHelo |
            MilterProtocolOptions.NoMail |
            MilterProtocolOptions.NoRcpt |
            MilterProtocolOptions.NoBody |
            MilterProtocolOptions.NoHeaders |
            MilterProtocolOptions.NoEndOfHeaders |
            MilterProtocolOptions.NoUnknown |
            MilterProtocolOptions.NoData |
            MilterProtocolOptions.Skip |
            MilterProtocolOptions.SendRejectedRecipients;

        private readonly MilterHandler _handler;
        private readonly ILogger _logger;
        private readonly MilterOptions _options;
        private readonly MilterResponseWriter _writer = new();
        private bool _negotiated;

        /// <summary>
        /// Creates a session for one MTA connection
        /// </summary>
        public MilterSession(MilterHandler handler, ILogger? logger = null, MilterOptions? options = null)
        {
            this._handler = handler ?? throw new ArgumentNullException(nameof(handler));
            this._logger = logger ?? NullLogger.Instance;
            this._options = options ?? new MilterOptions();
        }

        /// <summary>
        /// Connection state
        /// </summary>
        public MilterContext Context { get; } = new();

        /// <summary>
        /// True after SMFIC_QUIT was received
        /// </summary>
        public bool IsClosed { get; private set; }

        /// <summary>
        /// Reads commands from the stream until the MTA quits or closes the connection
        /// </summary>
        public async Task RunAsync(Stream stream, CancellationToken cancellationToken = default)
        {
            var header = new byte[4];
            using var readCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            try
            {
                while (!this.IsClosed)
                {
                    if (this._options.ReadTimeout is { } readTimeout)
                    {
                        readCancellation.CancelAfter(readTimeout);
                    }

                    var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, readCancellation.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        // MTA closed the connection
                        break;
                    }

                    if (read < header.Length)
                    {
                        throw new MilterProtocolException("Connection closed within the frame header");
                    }

                    var frameLength = BinaryPrimitives.ReadUInt32BigEndian(header);
                    if (frameLength == 0 || frameLength > this._options.MaxFrameSize)
                    {
                        throw new MilterProtocolException($"Invalid frame length {frameLength} (max {this._options.MaxFrameSize})");
                    }

                    var buffer = ArrayPool<byte>.Shared.Rent((int)frameLength);
                    try
                    {
                        await stream.ReadExactlyAsync(buffer.AsMemory(0, (int)frameLength), readCancellation.Token).ConfigureAwait(false);
                        readCancellation.CancelAfter(Timeout.InfiniteTimeSpan);

                        var response = await this.ProcessCommandAsync(buffer[0], buffer.AsMemory(1, (int)frameLength - 1), cancellationToken).ConfigureAwait(false);
                        if (!response.IsEmpty)
                        {
                            await stream.WriteAsync(response, cancellationToken).ConfigureAwait(false);
                            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }
            }
            catch (OperationCanceledException) when (readCancellation.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                Log.ReadTimeout(this._logger, this._options.ReadTimeout ?? TimeSpan.Zero);
            }
            catch (EndOfStreamException exception)
            {
                Log.ProtocolError(this._logger, exception);
            }
            catch (MilterProtocolException exception)
            {
                Log.ProtocolError(this._logger, exception);
            }
            finally
            {
                await this.InvokeSafeAsync(MilterCommand.Quit, () => this._handler.OnCloseAsync(this.Context)).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Processes one command and returns the encoded response frames (empty if the protocol expects no response).
        /// The returned memory is only valid until the next call.
        /// </summary>
        /// <param name="command">Command code (<see cref="MilterCommand"/>)</param>
        /// <param name="payload">Command payload without length and command code</param>
        /// <param name="cancellationToken">Cancellation token</param>
        public async ValueTask<ReadOnlyMemory<byte>> ProcessCommandAsync(byte command, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
        {
            this._writer.Clear();

            if (!this._negotiated && command is not MilterCommand.OptionNegotiation and not MilterCommand.Quit)
            {
                throw new MilterProtocolException($"Command '{(char)command}' received before option negotiation");
            }

            switch (command)
            {
                case MilterCommand.OptionNegotiation:
                    this.HandleOptionNegotiation(payload.Span);
                    break;

                case MilterCommand.Macro:
                    this.HandleMacro(payload.Span);
                    break;

                case MilterCommand.Connect:
                    var connectInfo = ParseConnect(payload.Span);
                    this.Context.Connection = connectInfo;
                    await this.InvokeAsync(command, () => this._handler.OnConnectAsync(this.Context, connectInfo, cancellationToken)).ConfigureAwait(false);
                    break;

                case MilterCommand.Helo:
                    var helo = new MilterPayloadReader(payload.Span).ReadString();
                    this.Context.Helo = helo;
                    await this.InvokeAsync(command, () => this._handler.OnHeloAsync(this.Context, helo, cancellationToken)).ConfigureAwait(false);
                    break;

                case MilterCommand.Mail:
                    var sender = ParseEnvelopeAddress(payload.Span);
                    this.Context.BeginTransaction(sender);
                    await this.InvokeAsync(command, () => this._handler.OnMailFromAsync(this.Context, sender, cancellationToken)).ConfigureAwait(false);
                    break;

                case MilterCommand.Rcpt:
                    var recipient = ParseEnvelopeAddress(payload.Span);
                    var rcptResult = await this.InvokeAsync(command, () => this._handler.OnRcptToAsync(this.Context, recipient, cancellationToken)).ConfigureAwait(false);
                    if (rcptResult.Kind is not (MilterResultKind.Reject or MilterResultKind.TempFail or MilterResultKind.Reply))
                    {
                        this.Context.AddAcceptedRecipient(recipient);
                    }
                    break;

                case MilterCommand.Data:
                    await this.InvokeAsync(command, () => this._handler.OnDataAsync(this.Context, cancellationToken)).ConfigureAwait(false);
                    break;

                case MilterCommand.Header:
                    var header = ParseHeader(payload.Span);
                    this.Context.AddReceivedHeader(header);
                    await this.InvokeAsync(command, () => this._handler.OnHeaderAsync(this.Context, header, cancellationToken)).ConfigureAwait(false);
                    break;

                case MilterCommand.EndOfHeaders:
                    await this.InvokeAsync(command, () => this._handler.OnEndOfHeadersAsync(this.Context, cancellationToken)).ConfigureAwait(false);
                    break;

                case MilterCommand.Body:
                    this.Context.BodyLength += payload.Length;
                    await this.InvokeAsync(command, () => this._handler.OnBodyChunkAsync(this.Context, payload, cancellationToken)).ConfigureAwait(false);
                    break;

                case MilterCommand.EndOfBody:
                    await this.HandleEndOfBodyAsync(payload, cancellationToken).ConfigureAwait(false);
                    break;

                case MilterCommand.Unknown:
                    var unknownCommand = new MilterPayloadReader(payload.Span).ReadString();
                    await this.InvokeAsync(command, () => this._handler.OnUnknownCommandAsync(this.Context, unknownCommand, cancellationToken)).ConfigureAwait(false);
                    break;

                case MilterCommand.Abort:
                    // No response expected
                    await this.InvokeSafeAsync(command, () => this._handler.OnAbortAsync(this.Context, cancellationToken)).ConfigureAwait(false);
                    this.Context.ResetTransaction();
                    break;

                case MilterCommand.QuitNewConnection:
                    // No response expected, the next SMTP connection reuses this milter connection
                    this.Context.ResetConnection();
                    break;

                case MilterCommand.Quit:
                    // No response expected
                    this.IsClosed = true;
                    break;

                default:
                    // Answering an unknown command would desynchronize the dialog, close the connection instead
                    throw new MilterProtocolException($"Unknown command 0x{command:X2}");
            }

            return this._writer.WrittenMemory;
        }

        private void HandleOptionNegotiation(ReadOnlySpan<byte> payload)
        {
            var reader = new MilterPayloadReader(payload);
            var mtaVersion = reader.ReadUInt32();
            var mtaActions = reader.ReadUInt32();
            var mtaProtocol = reader.ReadUInt32();

            if (mtaVersion < 2)
            {
                throw new MilterProtocolException($"Protocol version {mtaVersion} is not supported");
            }

            var requestedActions = this._handler.RequestedActions;
            var actions = requestedActions & (MilterActions)mtaActions;
            var missingActions = requestedActions & ~actions;
            if (missingActions != MilterActions.None)
            {
                Log.ActionsNotAllowed(this._logger, missingActions);
            }

            var offeredProtocol = (MilterProtocolOptions)mtaProtocol & SupportedProtocolOptions;
            var protocol = (this._handler.ProtocolOptions | MilterProtocolOptions.Skip) & offeredProtocol;

            var version = Math.Min(mtaVersion, SupportedProtocolVersion);

            this.Context.ProtocolVersion = version;
            this.Context.NegotiatedActions = actions;
            this.Context.NegotiatedProtocolOptions = protocol;
            this._negotiated = true;

            Log.OptionNegotiation(this._logger, mtaVersion, mtaActions, mtaProtocol, version, actions, protocol);

            this._writer.WriteOptionNegotiation(version, actions, protocol);
        }

        private void HandleMacro(ReadOnlySpan<byte> payload)
        {
            var reader = new MilterPayloadReader(payload);
            var forCommand = reader.ReadByte();

            var macros = new Dictionary<string, string>(StringComparer.Ordinal);
            while (!reader.IsEmpty)
            {
                var name = reader.ReadString();
                var value = reader.IsEmpty ? string.Empty : reader.ReadString();

                if (name.Length == 0)
                {
                    continue;
                }

                macros[MilterContext.NormalizeMacroName(name)] = value;
            }

            this.Context.SetMacros(forCommand, macros);
            Log.MacrosReceived(this._logger, (char)forCommand, macros.Count);
        }

        private async ValueTask HandleEndOfBodyAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            // Some MTAs deliver the last body chunk together with end of body
            if (!payload.IsEmpty)
            {
                this.Context.BodyLength += payload.Length;
                try
                {
                    await this._handler.OnBodyChunkAsync(this.Context, payload, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    Log.HandlerFailed(this._logger, exception, (char)MilterCommand.Body, this._options.HandlerErrorResult);
                }
            }

            MilterResult result;
            this.Context.BeginModifications();
            try
            {
                result = await this._handler.OnEndOfMessageAsync(this.Context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                result = this._options.HandlerErrorResult;
                this.Context.DiscardModifications();
                Log.HandlerFailed(this._logger, exception, (char)MilterCommand.EndOfBody, result);
            }
            finally
            {
                this.Context.EndModifications();
            }

            if (result.Kind is MilterResultKind.Continue or MilterResultKind.Accept)
            {
                this.Context.WriteModifications(this._writer);
            }

            this.WriteResult(MilterCommand.EndOfBody, result);
            Log.CommandProcessed(this._logger, (char)MilterCommand.EndOfBody, result);

            this.Context.ResetTransaction();
        }

        private async ValueTask<MilterResult> InvokeAsync(byte command, Func<ValueTask<MilterResult>> callback)
        {
            MilterResult result;
            try
            {
                result = await callback().ConfigureAwait(false) ?? MilterResult.Continue;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                result = this._options.HandlerErrorResult;
                Log.HandlerFailed(this._logger, exception, (char)command, result);
            }

            this.WriteResult(command, result);
            Log.CommandProcessed(this._logger, (char)command, result);

            return result;
        }

        private async ValueTask InvokeSafeAsync(byte command, Func<ValueTask> callback)
        {
            try
            {
                await callback().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Log.HandlerFailed(this._logger, exception, (char)command, MilterResult.Continue);
            }
        }

        private void WriteResult(byte command, MilterResult result)
        {
            switch (result.Kind)
            {
                case MilterResultKind.Continue:
                    this._writer.Write(MilterResponseCode.Continue);
                    break;
                case MilterResultKind.Accept:
                    this._writer.Write(MilterResponseCode.Accept);
                    break;
                case MilterResultKind.Reject:
                    this._writer.Write(MilterResponseCode.Reject);
                    break;
                case MilterResultKind.TempFail:
                    this._writer.Write(MilterResponseCode.TempFail);
                    break;
                case MilterResultKind.Discard:
                    this._writer.Write(MilterResponseCode.Discard);
                    break;
                case MilterResultKind.Skip:
                    if (command == MilterCommand.Body && this.Context.NegotiatedProtocolOptions.HasFlag(MilterProtocolOptions.Skip))
                    {
                        this._writer.Write(MilterResponseCode.Skip);
                        break;
                    }

                    Log.SkipNotNegotiated(this._logger);
                    this._writer.Write(MilterResponseCode.Continue);
                    break;
                case MilterResultKind.Reply:
                    this._writer.WriteStrings(MilterResponseCode.ReplyCode, result.ReplyText!);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown result {result.Kind}");
            }
        }

        #region Parser

        internal static MilterConnectInfo ParseConnect(ReadOnlySpan<byte> payload)
        {
            // char hostname[] NUL, char family, [uint16 port, char address[] NUL]
            var reader = new MilterPayloadReader(payload);
            var hostname = reader.ReadString();

            if (reader.IsEmpty)
            {
                return new MilterConnectInfo(hostname, MilterAddressFamily.Unknown, 0, null, null);
            }

            var family = (MilterAddressFamily)reader.ReadByte();
            if (family == MilterAddressFamily.Unknown || reader.IsEmpty)
            {
                return new MilterConnectInfo(hostname, family, 0, null, null);
            }

            var port = reader.ReadUInt16();
            var address = reader.ReadString();

            IPAddress? ipAddress = null;
            if (family is MilterAddressFamily.Inet or MilterAddressFamily.Inet6)
            {
                // Sendmail and Postfix prefix IPv6 addresses with "IPv6:"
                var addressToParse = address.StartsWith("IPv6:", StringComparison.OrdinalIgnoreCase) ? address[5..] : address;
                if (IPAddress.TryParse(addressToParse, out var parsed))
                {
                    ipAddress = parsed;
                }
            }

            return new MilterConnectInfo(hostname, family, port, address, ipAddress);
        }

        internal static MilterEnvelopeAddress ParseEnvelopeAddress(ReadOnlySpan<byte> payload)
        {
            // char args[][] NUL terminated, first is the address, then ESMTP parameters
            var reader = new MilterPayloadReader(payload);
            var address = reader.ReadString().Trim();

            if (address.Length >= 2 && address[0] == '<' && address[^1] == '>')
            {
                address = address[1..^1];
            }

            List<string>? parameters = null;
            while (!reader.IsEmpty)
            {
                var parameter = reader.ReadString();
                if (parameter.Length > 0)
                {
                    (parameters ??= []).Add(parameter);
                }
            }

            return new MilterEnvelopeAddress(address, (IReadOnlyList<string>?)parameters ?? Array.Empty<string>());
        }

        internal static MilterHeader ParseHeader(ReadOnlySpan<byte> payload)
        {
            // char name[] NUL, char value[] NUL
            var reader = new MilterPayloadReader(payload);
            var name = reader.ReadString();
            var value = reader.IsEmpty ? string.Empty : reader.ReadString();

            return new MilterHeader(name, value);
        }

        #endregion
    }
}
