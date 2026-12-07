using Microsoft.Extensions.Logging;
using Nager.MtaMilter.Models;
using Nager.MtaMilter.Protocol;

namespace Nager.MtaMilter.ServerConsole
{
    /// <summary>
    /// Example milter: rejects a blocked sender domain and adds a header to every accepted message
    /// </summary>
    public sealed class SampleMilterHandler : MilterHandler
    {
        private readonly ILogger<SampleMilterHandler> _logger;

        public SampleMilterHandler(ILogger<SampleMilterHandler> logger)
        {
            this._logger = logger;
        }

        public override MilterActions RequestedActions => MilterActions.AddHeaders;

        public override ValueTask<MilterResult> OnConnectAsync(MilterContext context, MilterConnectInfo connectInfo, CancellationToken cancellationToken)
        {
            this._logger.LogInformation("Connect {Hostname} {IpAddress}:{Port}", connectInfo.Hostname, connectInfo.IpAddress, connectInfo.Port);
            return ValueTask.FromResult(MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnMailFromAsync(MilterContext context, MilterEnvelopeAddress sender, CancellationToken cancellationToken)
        {
            this._logger.LogInformation("Mail from {Sender} (authenticated as {AuthUser})", sender.Address, context.GetMacro("{auth_authen}"));

            if (sender.Address.EndsWith("@blocked.example", StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult(MilterResult.RejectWith("Sender domain is blocked"));
            }

            return ValueTask.FromResult(MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnRcptToAsync(MilterContext context, MilterEnvelopeAddress recipient, CancellationToken cancellationToken)
        {
            this._logger.LogInformation("Rcpt to {Recipient}", recipient.Address);
            return ValueTask.FromResult(MilterResult.Continue);
        }

        public override ValueTask<MilterResult> OnEndOfMessageAsync(MilterContext context, CancellationToken cancellationToken)
        {
            this._logger.LogInformation("Message {QueueId} complete, {HeaderCount} headers, {BodyLength} body bytes",
                context.GetMacro("i"), context.Headers.Count, context.BodyLength);

            if (context.NegotiatedActions.HasFlag(MilterActions.AddHeaders))
            {
                context.AddHeader("X-Nager-MtaMilter", "processed");
            }

            return ValueTask.FromResult(MilterResult.Continue);
        }
    }
}
