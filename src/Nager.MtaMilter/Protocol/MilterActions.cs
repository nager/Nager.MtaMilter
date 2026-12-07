namespace Nager.MtaMilter.Protocol
{
    /// <summary>
    /// Modification actions a milter may perform at end of message (SMFIF_*)
    /// </summary>
    [Flags]
    public enum MilterActions : uint
    {
        /// <summary>No modifications</summary>
        None = 0,

        /// <summary>SMFIF_ADDHDRS - Add (and insert) headers</summary>
        AddHeaders = 0x01,

        /// <summary>SMFIF_CHGBODY - Replace the body</summary>
        ChangeBody = 0x02,

        /// <summary>SMFIF_ADDRCPT - Add recipients</summary>
        AddRecipient = 0x04,

        /// <summary>SMFIF_DELRCPT - Remove recipients</summary>
        DeleteRecipient = 0x08,

        /// <summary>SMFIF_CHGHDRS - Change or delete headers</summary>
        ChangeHeaders = 0x10,

        /// <summary>SMFIF_QUARANTINE - Quarantine the message</summary>
        Quarantine = 0x20,

        /// <summary>SMFIF_CHGFROM - Change the envelope sender</summary>
        ChangeFrom = 0x40,

        /// <summary>SMFIF_ADDRCPT_PAR - Add recipients with ESMTP arguments</summary>
        AddRecipientWithParameters = 0x80,

        /// <summary>SMFIF_SETSYMLIST - Request a specific set of macros</summary>
        SetSymbolList = 0x100,
    }
}
