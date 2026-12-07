using Nager.MtaMilter.Models;
using Nager.MtaMilter.Protocol;

namespace Nager.MtaMilter
{
    /// <summary>
    /// Base class for the milter logic. One instance is created per MTA connection,
    /// so instance fields can safely hold per connection state.
    /// Override only the callbacks you need, all others return <see cref="MilterResult.Continue"/>.
    /// </summary>
    public abstract class MilterHandler
    {
        private static readonly ValueTask<MilterResult> ContinueTask = ValueTask.FromResult(MilterResult.Continue);

        /// <summary>
        /// Modification actions this milter wants to use at end of message
        /// </summary>
        public virtual MilterActions RequestedActions => MilterActions.None;

        /// <summary>
        /// Events this milter is not interested in (e.g. <see cref="MilterProtocolOptions.NoBody"/>).
        /// Skipping events reduces the traffic between MTA and milter.
        /// </summary>
        public virtual MilterProtocolOptions ProtocolOptions => MilterProtocolOptions.None;

        /// <summary>SMTP client connected to the MTA</summary>
        public virtual ValueTask<MilterResult> OnConnectAsync(MilterContext context, MilterConnectInfo connectInfo, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>HELO/EHLO received</summary>
        public virtual ValueTask<MilterResult> OnHeloAsync(MilterContext context, string helo, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>MAIL FROM received, a new transaction starts</summary>
        public virtual ValueTask<MilterResult> OnMailFromAsync(MilterContext context, MilterEnvelopeAddress sender, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>RCPT TO received</summary>
        public virtual ValueTask<MilterResult> OnRcptToAsync(MilterContext context, MilterEnvelopeAddress recipient, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>DATA received</summary>
        public virtual ValueTask<MilterResult> OnDataAsync(MilterContext context, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>Message header received</summary>
        public virtual ValueTask<MilterResult> OnHeaderAsync(MilterContext context, MilterHeader header, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>All headers received</summary>
        public virtual ValueTask<MilterResult> OnEndOfHeadersAsync(MilterContext context, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>
        /// Body chunk received (max. 64 KiB). The memory is only valid during the call, copy it if you need it later.
        /// </summary>
        public virtual ValueTask<MilterResult> OnBodyChunkAsync(MilterContext context, ReadOnlyMemory<byte> chunk, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>
        /// Message complete. This is the only place where modifications
        /// (<see cref="MilterContext.AddHeader"/>, <see cref="MilterContext.AddRecipient"/>, ...) are allowed.
        /// </summary>
        public virtual ValueTask<MilterResult> OnEndOfMessageAsync(MilterContext context, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>Unknown SMTP command received</summary>
        public virtual ValueTask<MilterResult> OnUnknownCommandAsync(MilterContext context, string command, CancellationToken cancellationToken) => ContinueTask;

        /// <summary>The current message transaction was aborted</summary>
        public virtual ValueTask OnAbortAsync(MilterContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        /// <summary>The MTA closed the connection</summary>
        public virtual ValueTask OnCloseAsync(MilterContext context) => ValueTask.CompletedTask;
    }
}
