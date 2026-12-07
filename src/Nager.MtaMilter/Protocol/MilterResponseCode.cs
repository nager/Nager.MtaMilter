namespace Nager.MtaMilter.Protocol
{
    /// <summary>
    /// Response codes sent by the milter to the MTA (SMFIR_*)
    /// </summary>
    public static class MilterResponseCode
    {
        /// <summary>Add recipient (end of message only)</summary>
        public const byte AddRecipient = (byte)'+';

        /// <summary>Remove recipient (end of message only)</summary>
        public const byte DeleteRecipient = (byte)'-';

        /// <summary>Accept the message, no further milter callbacks for this message/connection</summary>
        public const byte Accept = (byte)'a';

        /// <summary>Replace body chunk (end of message only)</summary>
        public const byte ReplaceBody = (byte)'b';

        /// <summary>Continue processing</summary>
        public const byte Continue = (byte)'c';

        /// <summary>Silently discard the message</summary>
        public const byte Discard = (byte)'d';

        /// <summary>Change the envelope sender (end of message only)</summary>
        public const byte ChangeFrom = (byte)'e';

        /// <summary>Add header (end of message only)</summary>
        public const byte AddHeader = (byte)'h';

        /// <summary>Insert header at index (end of message only)</summary>
        public const byte InsertHeader = (byte)'i';

        /// <summary>Change or delete header (end of message only)</summary>
        public const byte ChangeHeader = (byte)'m';

        /// <summary>Progress, resets the MTA timeout</summary>
        public const byte Progress = (byte)'p';

        /// <summary>Quarantine the message (end of message only)</summary>
        public const byte Quarantine = (byte)'q';

        /// <summary>Reject the command/recipient/message with a 5xx code</summary>
        public const byte Reject = (byte)'r';

        /// <summary>Skip further body chunks</summary>
        public const byte Skip = (byte)'s';

        /// <summary>Temporarily reject with a 4xx code</summary>
        public const byte TempFail = (byte)'t';

        /// <summary>Reply with a custom SMTP code and text</summary>
        public const byte ReplyCode = (byte)'y';

        /// <summary>Option negotiation response</summary>
        public const byte OptionNegotiation = (byte)'O';
    }
}
