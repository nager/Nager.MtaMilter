namespace Nager.MtaMilter.Protocol
{
    /// <summary>
    /// Protocol options negotiated with the MTA (SMFIP_*)
    /// </summary>
    [Flags]
    public enum MilterProtocolOptions : uint
    {
        /// <summary>No options, the MTA sends every event</summary>
        None = 0,

        /// <summary>SMFIP_NOCONNECT - Do not send connect information</summary>
        NoConnect = 0x01,

        /// <summary>SMFIP_NOHELO - Do not send HELO/EHLO</summary>
        NoHelo = 0x02,

        /// <summary>SMFIP_NOMAIL - Do not send MAIL FROM</summary>
        NoMail = 0x04,

        /// <summary>SMFIP_NORCPT - Do not send RCPT TO</summary>
        NoRcpt = 0x08,

        /// <summary>SMFIP_NOBODY - Do not send body chunks</summary>
        NoBody = 0x10,

        /// <summary>SMFIP_NOHDRS - Do not send headers</summary>
        NoHeaders = 0x20,

        /// <summary>SMFIP_NOEOH - Do not send end of headers</summary>
        NoEndOfHeaders = 0x40,

        /// <summary>SMFIP_NOUNKNOWN - Do not send unknown SMTP commands</summary>
        NoUnknown = 0x100,

        /// <summary>SMFIP_NODATA - Do not send DATA</summary>
        NoData = 0x200,

        /// <summary>SMFIP_SKIP - The MTA understands the SKIP response for body chunks</summary>
        Skip = 0x400,

        /// <summary>SMFIP_RCPT_REJ - Also send rejected recipients</summary>
        SendRejectedRecipients = 0x800,
    }
}
