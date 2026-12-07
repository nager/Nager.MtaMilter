namespace Nager.MtaMilter.Protocol
{
    /// <summary>
    /// Command codes sent by the MTA to the milter (SMFIC_*)
    /// </summary>
    public static class MilterCommand
    {
        /// <summary>
        /// Abort the current message transaction (no response)
        /// </summary>
        public const byte Abort = (byte)'A';

        /// <summary>
        /// Body chunk
        /// </summary>
        public const byte Body = (byte)'B';

        /// <summary>
        /// Connection information
        /// </summary>
        public const byte Connect = (byte)'C';

        /// <summary>
        /// Macro definitions for the following command (no response)
        /// </summary>
        public const byte Macro = (byte)'D';

        /// <summary>
        /// End of body, the final decision for the message is expected
        /// </summary>
        public const byte EndOfBody = (byte)'E';

        /// <summary>
        /// HELO/EHLO name
        /// </summary>
        public const byte Helo = (byte)'H';

        /// <summary>
        /// Quit, but a new connection follows on the same socket (no response)
        /// </summary>
        public const byte QuitNewConnection = (byte)'K';

        /// <summary>
        /// Message header
        /// </summary>
        public const byte Header = (byte)'L';

        /// <summary>
        /// MAIL FROM
        /// </summary>
        public const byte Mail = (byte)'M';

        /// <summary>
        /// End of headers
        /// </summary>
        public const byte EndOfHeaders = (byte)'N';

        /// <summary>
        /// Option negotiation
        /// </summary>
        public const byte OptionNegotiation = (byte)'O';

        /// <summary>
        /// Quit, close the connection (no response)
        /// </summary>
        public const byte Quit = (byte)'Q';

        /// <summary>
        /// RCPT TO
        /// </summary>
        public const byte Rcpt = (byte)'R';

        /// <summary>
        /// DATA command (start of message content)
        /// </summary>
        public const byte Data = (byte)'T';

        /// <summary>
        /// Unknown or unimplemented SMTP command
        /// </summary>
        public const byte Unknown = (byte)'U';
    }
}
