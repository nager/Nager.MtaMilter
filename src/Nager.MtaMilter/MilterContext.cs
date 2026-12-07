using Nager.MtaMilter.Models;
using Nager.MtaMilter.Protocol;

namespace Nager.MtaMilter
{
    /// <summary>
    /// State of one milter connection: negotiated options, macros, envelope, headers
    /// and the modifications requested during end of message.
    /// </summary>
    public sealed class MilterContext
    {
        private const int MaxBodyChunkSize = 65535;

        /// <summary>
        /// Macro stages, most recent first. Used to resolve a macro name.
        /// </summary>
        private static readonly byte[] MacroLookupOrder =
        [
            MilterCommand.EndOfBody,
            MilterCommand.EndOfHeaders,
            MilterCommand.Header,
            MilterCommand.Data,
            MilterCommand.Rcpt,
            MilterCommand.Mail,
            MilterCommand.Helo,
            MilterCommand.Connect,
        ];

        private readonly Dictionary<byte, Dictionary<string, string>> _macros = [];
        private readonly List<MilterEnvelopeAddress> _recipients = [];
        private readonly List<MilterHeader> _headers = [];
        private readonly List<Action<MilterResponseWriter>> _modifications = [];
        private bool _modificationsAllowed;

        /// <summary>
        /// Negotiated milter protocol version
        /// </summary>
        public uint ProtocolVersion { get; internal set; }

        /// <summary>
        /// Modification actions the MTA allows for this connection
        /// </summary>
        public MilterActions NegotiatedActions { get; internal set; }

        /// <summary>
        /// Negotiated protocol options
        /// </summary>
        public MilterProtocolOptions NegotiatedProtocolOptions { get; internal set; }

        /// <summary>
        /// SMTP client connection information
        /// </summary>
        public MilterConnectInfo? Connection { get; internal set; }

        /// <summary>
        /// HELO/EHLO name of the SMTP client
        /// </summary>
        public string? Helo { get; internal set; }

        /// <summary>
        /// Envelope sender of the current transaction
        /// </summary>
        public MilterEnvelopeAddress? Sender { get; private set; }

        /// <summary>
        /// Accepted envelope recipients of the current transaction
        /// </summary>
        public IReadOnlyList<MilterEnvelopeAddress> Recipients => this._recipients;

        /// <summary>
        /// Headers of the current message (in order of arrival)
        /// </summary>
        public IReadOnlyList<MilterHeader> Headers => this._headers;

        /// <summary>
        /// Number of body bytes received for the current message
        /// </summary>
        public long BodyLength { get; internal set; }

        /// <summary>
        /// Resolves a macro, e.g. <c>i</c> (queue id), <c>{auth_authen}</c> or <c>auth_authen</c>.
        /// The most recently defined value wins.
        /// </summary>
        public string? GetMacro(string name)
        {
            var key = NormalizeMacroName(name);

            foreach (var stage in MacroLookupOrder)
            {
                if (this._macros.TryGetValue(stage, out var stageMacros) && stageMacros.TryGetValue(key, out var value))
                {
                    return value;
                }
            }

            return null;
        }

        /// <summary>
        /// Macros the MTA sent for a specific command (<see cref="MilterCommand"/>)
        /// </summary>
        public IReadOnlyDictionary<string, string> GetMacros(byte command)
        {
            return this._macros.TryGetValue(command, out var stageMacros)
                ? stageMacros
                : new Dictionary<string, string>();
        }

        #region Modifications (end of message only)

        /// <summary>
        /// Append a header to the message
        /// </summary>
        public void AddHeader(string name, string value)
        {
            this.EnsureModification(MilterActions.AddHeaders);
            this._modifications.Add(writer => writer.WriteStrings(MilterResponseCode.AddHeader, name, value));
        }

        /// <summary>
        /// Insert a header at a specific position (0 = first header)
        /// </summary>
        public void InsertHeader(uint index, string name, string value)
        {
            this.EnsureModification(MilterActions.AddHeaders);
            this._modifications.Add(writer => writer.WriteIndexedStrings(MilterResponseCode.InsertHeader, index, name, value));
        }

        /// <summary>
        /// Change the n-th occurrence (1 based) of a header
        /// </summary>
        public void ChangeHeader(string name, string value, uint occurrence = 1)
        {
            this.EnsureModification(MilterActions.ChangeHeaders);
            this._modifications.Add(writer => writer.WriteIndexedStrings(MilterResponseCode.ChangeHeader, occurrence, name, value));
        }

        /// <summary>
        /// Delete the n-th occurrence (1 based) of a header
        /// </summary>
        public void DeleteHeader(string name, uint occurrence = 1)
        {
            this.ChangeHeader(name, string.Empty, occurrence);
        }

        /// <summary>
        /// Add an envelope recipient
        /// </summary>
        public void AddRecipient(string address)
        {
            this.EnsureModification(MilterActions.AddRecipient);
            this._modifications.Add(writer => writer.WriteStrings(MilterResponseCode.AddRecipient, WrapAddress(address)));
        }

        /// <summary>
        /// Remove an envelope recipient
        /// </summary>
        public void DeleteRecipient(string address)
        {
            this.EnsureModification(MilterActions.DeleteRecipient);
            this._modifications.Add(writer => writer.WriteStrings(MilterResponseCode.DeleteRecipient, WrapAddress(address)));
        }

        /// <summary>
        /// Change the envelope sender
        /// </summary>
        public void ChangeFrom(string address, string? parameters = null)
        {
            this.EnsureModification(MilterActions.ChangeFrom);
            this._modifications.Add(writer =>
            {
                if (string.IsNullOrEmpty(parameters))
                {
                    writer.WriteStrings(MilterResponseCode.ChangeFrom, WrapAddress(address));
                    return;
                }

                writer.WriteStrings(MilterResponseCode.ChangeFrom, WrapAddress(address), parameters);
            });
        }

        /// <summary>
        /// Replace the complete message body
        /// </summary>
        public void ReplaceBody(ReadOnlyMemory<byte> body)
        {
            this.EnsureModification(MilterActions.ChangeBody);

            var copy = body.ToArray();
            this._modifications.Add(writer =>
            {
                for (var offset = 0; offset < copy.Length; offset += MaxBodyChunkSize)
                {
                    var length = Math.Min(MaxBodyChunkSize, copy.Length - offset);
                    writer.Write(MilterResponseCode.ReplaceBody, copy.AsSpan(offset, length));
                }
            });
        }

        /// <summary>
        /// Put the message into the quarantine of the MTA
        /// </summary>
        public void Quarantine(string reason)
        {
            this.EnsureModification(MilterActions.Quarantine);
            this._modifications.Add(writer => writer.WriteStrings(MilterResponseCode.Quarantine, reason));
        }

        #endregion

        #region Internal state handling

        internal void SetMacros(byte command, Dictionary<string, string> macros)
        {
            this._macros[command] = macros;
        }

        internal void BeginTransaction(MilterEnvelopeAddress sender)
        {
            this.ResetMessageData();
            this.Sender = sender;
        }

        internal void AddAcceptedRecipient(MilterEnvelopeAddress recipient)
        {
            this._recipients.Add(recipient);
        }

        internal void AddReceivedHeader(MilterHeader header)
        {
            this._headers.Add(header);
        }

        internal void BeginModifications()
        {
            this._modifications.Clear();
            this._modificationsAllowed = true;
        }

        internal void EndModifications()
        {
            this._modificationsAllowed = false;
        }

        internal void WriteModifications(MilterResponseWriter writer)
        {
            foreach (var modification in this._modifications)
            {
                modification(writer);
            }

            this._modifications.Clear();
        }

        internal void DiscardModifications()
        {
            this._modifications.Clear();
        }

        /// <summary>
        /// End of message or abort, keeps connection and HELO data
        /// </summary>
        internal void ResetTransaction()
        {
            this.ResetMessageData();
            this.Sender = null;

            foreach (var stage in MacroLookupOrder)
            {
                if (stage is MilterCommand.Connect or MilterCommand.Helo)
                {
                    continue;
                }

                this._macros.Remove(stage);
            }
        }

        /// <summary>
        /// New SMTP connection on the same milter connection (SMFIC_QUIT_NC)
        /// </summary>
        internal void ResetConnection()
        {
            this.ResetTransaction();
            this._macros.Clear();
            this.Connection = null;
            this.Helo = null;
        }

        private void ResetMessageData()
        {
            this._recipients.Clear();
            this._headers.Clear();
            this._modifications.Clear();
            this.BodyLength = 0;
        }

        private void EnsureModification(MilterActions action)
        {
            if (!this._modificationsAllowed)
            {
                throw new InvalidOperationException("Message modifications are only allowed in OnEndOfMessageAsync");
            }

            if (!this.NegotiatedActions.HasFlag(action))
            {
                throw new InvalidOperationException($"The action {action} was not negotiated, add it to MilterHandler.RequestedActions (and check that the MTA allows it)");
            }
        }

        internal static string NormalizeMacroName(string name)
        {
            return name.Length > 2 && name[0] == '{' && name[^1] == '}'
                ? name[1..^1]
                : name;
        }

        private static string WrapAddress(string address)
        {
            return address.StartsWith('<') ? address : $"<{address}>";
        }

        #endregion
    }
}
