using Microsoft.Extensions.Logging;

namespace Nager.MtaMilter
{
    /// <summary>
    /// Source generated, allocation free log messages
    /// </summary>
    internal static partial class Log
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "Option negotiation - MTA version:{MtaVersion} actions:{MtaActions} protocol:0x{MtaProtocol:X} -> version:{Version} actions:{Actions} protocol:{Protocol}")]
        public static partial void OptionNegotiation(ILogger logger, uint mtaVersion, uint mtaActions, uint mtaProtocol, uint version, Protocol.MilterActions actions, Protocol.MilterProtocolOptions protocol);

        [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "The MTA does not allow the requested actions {MissingActions}")]
        public static partial void ActionsNotAllowed(ILogger logger, Protocol.MilterActions missingActions);

        [LoggerMessage(EventId = 3, Level = LogLevel.Debug, Message = "{Command} -> {Result}")]
        public static partial void CommandProcessed(ILogger logger, char command, MilterResult result);

        [LoggerMessage(EventId = 4, Level = LogLevel.Trace, Message = "Macros for {Command}: {Count}")]
        public static partial void MacrosReceived(ILogger logger, char command, int count);

        [LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "Handler callback for {Command} failed, answer with {Result}")]
        public static partial void HandlerFailed(ILogger logger, Exception exception, char command, MilterResult result);

        [LoggerMessage(EventId = 6, Level = LogLevel.Warning, Message = "Protocol error, closing connection")]
        public static partial void ProtocolError(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "Connection idle for {Timeout}, closing connection")]
        public static partial void ReadTimeout(ILogger logger, TimeSpan timeout);

        [LoggerMessage(EventId = 8, Level = LogLevel.Debug, Message = "Connection accepted from {RemoteEndPoint}")]
        public static partial void ConnectionAccepted(ILogger logger, string? remoteEndPoint);

        [LoggerMessage(EventId = 9, Level = LogLevel.Debug, Message = "Connection closed {RemoteEndPoint}")]
        public static partial void ConnectionClosed(ILogger logger, string? remoteEndPoint);

        [LoggerMessage(EventId = 10, Level = LogLevel.Warning, Message = "Connection {RemoteEndPoint} terminated unexpectedly")]
        public static partial void ConnectionFailed(ILogger logger, Exception exception, string? remoteEndPoint);

        [LoggerMessage(EventId = 11, Level = LogLevel.Information, Message = "Milter server listening on {EndPoint}")]
        public static partial void ServerStarted(ILogger logger, string? endPoint);

        [LoggerMessage(EventId = 12, Level = LogLevel.Debug, Message = "Skip requested but not negotiated, answer with continue")]
        public static partial void SkipNotNegotiated(ILogger logger);
    }
}
