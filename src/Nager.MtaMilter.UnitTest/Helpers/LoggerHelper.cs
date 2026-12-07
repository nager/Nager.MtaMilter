using Microsoft.Extensions.Logging;
using Moq;
using System.Diagnostics;

namespace Nager.MtaMilter.UnitTest.Helpers
{
    public static class LoggerHelper
    {
        public static Mock<ILogger<T>> GetLogger<T>()
        {
            var logger = new Mock<ILogger<T>>();

            logger.Setup(x => x.Log(
                It.IsAny<LogLevel>(),
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception>(),
                (Func<It.IsAnyType, Exception?, string>)It.IsAny<object>()))
                .Callback(new InvocationAction(invocation =>
                {
                    var logLevel = (LogLevel)invocation.Arguments[0]!;
                    var state = invocation.Arguments[2];
                    var exception = invocation.Arguments[3] as Exception;
                    var formatter = invocation.Arguments[4];

                    var invokeMethod = formatter?.GetType().GetMethod("Invoke");
                    var logMessage = (string?)invokeMethod?.Invoke(formatter, [state, exception]);

                    Trace.WriteLine($"{logLevel} - {logMessage}");
                }));

            return logger;
        }
    }
}
