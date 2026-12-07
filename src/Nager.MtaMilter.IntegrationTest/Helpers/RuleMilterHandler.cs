using Nager.MtaMilter.Models;
using Nager.MtaMilter.Protocol;
using System.Collections.Concurrent;
using System.Text;

namespace Nager.MtaMilter.IntegrationTest.Helpers
{
    /// <summary>
    /// What the milter saw at the end of a message
    /// </summary>
    public sealed record ReceivedMessage(string? Sender, IReadOnlyList<string> Recipients, string? Subject, long BodyLength, string? QueueId);

    /// <summary>
    /// Milter with fixed rules, used to drive the SMTP replies of the MTA
    /// </summary>
    public sealed class RuleMilterHandler : MilterHandler
    {
        public const string BlockedHelo = "evil.example";
        public const string BlockedSenderDomain = "@blocked.example";
        public const string UnknownRecipient = "spamtrap@test.de";
        public const string RejectMarker = "EICAR-VIRUS";
        public const string TempFailMarker = "TEMPFAIL-ME";
        public const string DiscardMarker = "DISCARD-ME";
        public const string ModifyMarker = "MODIFY-ME";

        private readonly ConcurrentQueue<ReceivedMessage> _receivedMessages;
        private readonly StringBuilder _body = new();

        public RuleMilterHandler(ConcurrentQueue<ReceivedMessage> receivedMessages)
        {
            this._receivedMessages = receivedMessages;
        }

        public override MilterActions RequestedActions =>
            MilterActions.AddHeaders | MilterActions.ChangeHeaders | MilterActions.AddRecipient | MilterActions.ChangeBody;

        public override ValueTask<MilterResult> OnHeloAsync(MilterContext context, string helo, CancellationToken cancellationToken)
        {
            return Result(helo == BlockedHelo ? MilterResult.RejectWith("Bad HELO") : MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnMailFromAsync(MilterContext context, MilterEnvelopeAddress sender, CancellationToken cancellationToken)
        {
            return Result(sender.Address.EndsWith(BlockedSenderDomain, StringComparison.OrdinalIgnoreCase)
                ? MilterResult.RejectWith("Sender domain is blocked")
                : MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnRcptToAsync(MilterContext context, MilterEnvelopeAddress recipient, CancellationToken cancellationToken)
        {
            return Result(recipient.Address.Equals(UnknownRecipient, StringComparison.OrdinalIgnoreCase)
                ? MilterResult.Reply(550, "No such user here", "5.1.1")
                : MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnBodyChunkAsync(MilterContext context, ReadOnlyMemory<byte> chunk, CancellationToken cancellationToken)
        {
            // Markers are only searched in the first part of the body
            if (this._body.Length < 4096)
            {
                this._body.Append(Encoding.UTF8.GetString(chunk.Span[..Math.Min(chunk.Length, 4096)]));
            }

            return Result(MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnEndOfMessageAsync(MilterContext context, CancellationToken cancellationToken)
        {
            var subject = context.Headers.FirstOrDefault(o => o.Name.Equals("Subject", StringComparison.OrdinalIgnoreCase))?.Value.Trim();

            this._receivedMessages.Enqueue(new ReceivedMessage(
                context.Sender?.Address,
                context.Recipients.Select(o => o.Address).ToArray(),
                subject,
                context.BodyLength,
                context.GetMacro("i")));

            var body = this._body.ToString();
            this._body.Clear();

            if (body.Contains(RejectMarker))
            {
                return Result(MilterResult.RejectWith("Virus found"));
            }

            if (body.Contains(TempFailMarker))
            {
                return Result(MilterResult.TempFailWith("Try again later"));
            }

            if (body.Contains(DiscardMarker))
            {
                return Result(MilterResult.Discard);
            }

            if (body.Contains(ModifyMarker))
            {
                context.AddHeader("X-Nager-MtaMilter", "processed");
                context.InsertHeader(0, "X-Nager-First", "1");
                if (subject is not null)
                {
                    context.ChangeHeader("Subject", $"[checked] {subject}");
                }
                context.AddRecipient("archive@test.de");
                context.ReplaceBody(Encoding.UTF8.GetBytes("Body replaced by milter\r\n"));
            }

            return Result(MilterResult.Continue);
        }

        private static ValueTask<MilterResult> Result(MilterResult result) => ValueTask.FromResult(result);
    }
}
