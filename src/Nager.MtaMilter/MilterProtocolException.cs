namespace Nager.MtaMilter
{
    /// <summary>
    /// Raised when the MTA sends data that violates the milter protocol.
    /// The connection is closed, the MTA then applies its configured default action.
    /// </summary>
    public class MilterProtocolException : Exception
    {
        /// <summary>
        /// Creates a new <see cref="MilterProtocolException"/>
        /// </summary>
        public MilterProtocolException(string message) : base(message)
        {
        }
    }
}
