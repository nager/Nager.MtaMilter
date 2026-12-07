using Nager.MtaMilter.Models;
using Nager.MtaMilter.Protocol;

namespace Nager.MtaMilter.UnitTest.Helpers
{
    internal sealed class TestMilterHandler : MilterHandler
    {
        public MilterActions Actions { get; set; } = MilterActions.None;
        public MilterProtocolOptions Options { get; set; } = MilterProtocolOptions.None;

        public Func<MilterConnectInfo, MilterResult>? Connect { get; set; }
        public Func<MilterEnvelopeAddress, MilterResult>? MailFrom { get; set; }
        public Func<MilterEnvelopeAddress, MilterResult>? RcptTo { get; set; }
        public Func<ReadOnlyMemory<byte>, MilterResult>? BodyChunk { get; set; }
        public Func<MilterContext, MilterResult>? EndOfMessage { get; set; }

        public List<string> Events { get; } = [];
        public List<byte> Body { get; } = [];

        public override MilterActions RequestedActions => this.Actions;
        public override MilterProtocolOptions ProtocolOptions => this.Options;

        public override ValueTask<MilterResult> OnConnectAsync(MilterContext context, MilterConnectInfo connectInfo, CancellationToken cancellationToken)
        {
            this.Events.Add("connect");
            return ValueTask.FromResult(this.Connect?.Invoke(connectInfo) ?? MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnHeloAsync(MilterContext context, string helo, CancellationToken cancellationToken)
        {
            this.Events.Add($"helo:{helo}");
            return ValueTask.FromResult(MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnMailFromAsync(MilterContext context, MilterEnvelopeAddress sender, CancellationToken cancellationToken)
        {
            this.Events.Add($"mail:{sender.Address}");
            return ValueTask.FromResult(this.MailFrom?.Invoke(sender) ?? MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnRcptToAsync(MilterContext context, MilterEnvelopeAddress recipient, CancellationToken cancellationToken)
        {
            this.Events.Add($"rcpt:{recipient.Address}");
            return ValueTask.FromResult(this.RcptTo?.Invoke(recipient) ?? MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnHeaderAsync(MilterContext context, MilterHeader header, CancellationToken cancellationToken)
        {
            this.Events.Add($"header:{header.Name}={header.Value}");
            return ValueTask.FromResult(MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnBodyChunkAsync(MilterContext context, ReadOnlyMemory<byte> chunk, CancellationToken cancellationToken)
        {
            this.Events.Add("body");
            this.Body.AddRange(chunk.ToArray());
            return ValueTask.FromResult(this.BodyChunk?.Invoke(chunk) ?? MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnEndOfMessageAsync(MilterContext context, CancellationToken cancellationToken)
        {
            this.Events.Add("eom");
            return ValueTask.FromResult(this.EndOfMessage?.Invoke(context) ?? MilterResult.Continue);
        }

        public override ValueTask OnAbortAsync(MilterContext context, CancellationToken cancellationToken)
        {
            this.Events.Add("abort");
            return ValueTask.CompletedTask;
        }

        public override ValueTask OnCloseAsync(MilterContext context)
        {
            this.Events.Add("close");
            return ValueTask.CompletedTask;
        }
    }
}
