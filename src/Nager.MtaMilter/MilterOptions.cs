namespace Nager.MtaMilter
{
    /// <summary>
    /// Options for <see cref="MilterSession"/> and <see cref="MilterServer"/>
    /// </summary>
    public sealed class MilterOptions
    {
        /// <summary>
        /// Largest accepted frame (command + payload). Protects against
        /// huge allocations caused by a broken or malicious peer. Default 1 MiB.
        /// </summary>
        public int MaxFrameSize { get; set; } = 1024 * 1024;

        /// <summary>
        /// Close the connection if the MTA sends nothing for this time. Default 10 minutes, null = no timeout.
        /// </summary>
        public TimeSpan? ReadTimeout { get; set; } = TimeSpan.FromMinutes(10);

        /// <summary>
        /// Result sent to the MTA when a handler callback throws. Default: temporary failure.
        /// </summary>
        public MilterResult HandlerErrorResult { get; set; } = MilterResult.TempFail;

        /// <summary>
        /// Maximum number of concurrent MTA connections (server only). Default 256.
        /// </summary>
        public int MaxConcurrentConnections { get; set; } = 256;
    }
}
