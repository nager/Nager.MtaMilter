namespace Nager.MtaMilter
{
    /// <summary>
    /// Kind of decision returned to the MTA
    /// </summary>
    public enum MilterResultKind
    {
        /// <summary>Continue processing</summary>
        Continue,

        /// <summary>Accept, no further callbacks for this message (or connection when returned from connect/helo)</summary>
        Accept,

        /// <summary>Reject with a permanent error (5xx)</summary>
        Reject,

        /// <summary>Reject with a temporary error (4xx)</summary>
        TempFail,

        /// <summary>Accept but silently discard the message</summary>
        Discard,

        /// <summary>Skip the remaining body chunks (only valid for body chunks)</summary>
        Skip,

        /// <summary>Reply with a custom SMTP code and text</summary>
        Reply,
    }

    /// <summary>
    /// Decision of a <see cref="MilterHandler"/> callback
    /// </summary>
    public sealed class MilterResult
    {
        /// <summary>Continue processing</summary>
        public static readonly MilterResult Continue = new(MilterResultKind.Continue);

        /// <summary>Accept, no further callbacks for this message</summary>
        public static readonly MilterResult Accept = new(MilterResultKind.Accept);

        /// <summary>Reject with the default permanent error of the MTA</summary>
        public static readonly MilterResult Reject = new(MilterResultKind.Reject);

        /// <summary>Reject with the default temporary error of the MTA</summary>
        public static readonly MilterResult TempFail = new(MilterResultKind.TempFail);

        /// <summary>Accept but silently discard the message</summary>
        public static readonly MilterResult Discard = new(MilterResultKind.Discard);

        /// <summary>Skip the remaining body chunks, falls back to continue if the MTA does not support it</summary>
        public static readonly MilterResult Skip = new(MilterResultKind.Skip);

        private MilterResult(MilterResultKind kind, string? replyText = null)
        {
            this.Kind = kind;
            this.ReplyText = replyText;
        }

        /// <summary>
        /// Kind of decision
        /// </summary>
        public MilterResultKind Kind { get; }

        /// <summary>
        /// Full SMTP reply line (only for <see cref="MilterResultKind.Reply"/>), e.g. <c>550 5.7.1 Rejected</c>
        /// </summary>
        public string? ReplyText { get; }

        /// <summary>
        /// Reply with a custom SMTP code (4xx = temporary, 5xx = permanent)
        /// </summary>
        /// <param name="smtpCode">SMTP code between 400 and 599</param>
        /// <param name="text">Reply text, must not contain line breaks</param>
        /// <param name="enhancedStatusCode">Optional enhanced status code, e.g. <c>5.7.1</c></param>
        public static MilterResult Reply(int smtpCode, string text, string? enhancedStatusCode = null)
        {
            if (smtpCode < 400 || smtpCode > 599)
            {
                throw new ArgumentOutOfRangeException(nameof(smtpCode), smtpCode, "Only 4xx and 5xx codes are allowed");
            }

            if (enhancedStatusCode is not null && enhancedStatusCode.Length > 0 && enhancedStatusCode[0] != (char)('0' + smtpCode / 100))
            {
                throw new ArgumentException("The enhanced status code class must match the SMTP code", nameof(enhancedStatusCode));
            }

            // Line breaks would break the SMTP dialog, '%' is interpreted as format character by the MTA
            var sanitizedText = text
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal)
                .Replace("%", "%%", StringComparison.Ordinal);

            var replyText = string.IsNullOrEmpty(enhancedStatusCode)
                ? $"{smtpCode} {sanitizedText}"
                : $"{smtpCode} {enhancedStatusCode} {sanitizedText}";

            return new MilterResult(MilterResultKind.Reply, replyText);
        }

        /// <summary>
        /// Permanent rejection with a custom text (<c>550 5.7.1 text</c>)
        /// </summary>
        public static MilterResult RejectWith(string text) => Reply(550, text, "5.7.1");

        /// <summary>
        /// Temporary rejection with a custom text (<c>451 4.7.1 text</c>)
        /// </summary>
        public static MilterResult TempFailWith(string text) => Reply(451, text, "4.7.1");

        /// <inheritdoc/>
        public override string ToString() => this.ReplyText is null ? this.Kind.ToString() : $"{this.Kind} ({this.ReplyText})";
    }
}
