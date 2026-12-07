using System.Buffers.Binary;
using System.Text;

namespace Nager.MtaMilter.Protocol
{
    /// <summary>
    /// Sequential reader for milter command payloads (big endian integers, NUL terminated strings)
    /// </summary>
    internal ref struct MilterPayloadReader
    {
        private static readonly Encoding TextEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

        private ReadOnlySpan<byte> _remaining;

        public MilterPayloadReader(ReadOnlySpan<byte> payload)
        {
            this._remaining = payload;
        }

        public readonly bool IsEmpty => this._remaining.IsEmpty;

        public byte ReadByte()
        {
            this.EnsureAvailable(1);
            var value = this._remaining[0];
            this._remaining = this._remaining[1..];
            return value;
        }

        public ushort ReadUInt16()
        {
            this.EnsureAvailable(2);
            var value = BinaryPrimitives.ReadUInt16BigEndian(this._remaining);
            this._remaining = this._remaining[2..];
            return value;
        }

        public uint ReadUInt32()
        {
            this.EnsureAvailable(4);
            var value = BinaryPrimitives.ReadUInt32BigEndian(this._remaining);
            this._remaining = this._remaining[4..];
            return value;
        }

        /// <summary>
        /// Reads a NUL terminated string. A missing terminator at the end of the payload is tolerated.
        /// </summary>
        public string ReadString()
        {
            var terminatorIndex = this._remaining.IndexOf((byte)0x00);
            if (terminatorIndex < 0)
            {
                var rest = TextEncoding.GetString(this._remaining);
                this._remaining = default;
                return rest;
            }

            var value = TextEncoding.GetString(this._remaining[..terminatorIndex]);
            this._remaining = this._remaining[(terminatorIndex + 1)..];
            return value;
        }

        public readonly ReadOnlySpan<byte> Remaining => this._remaining;

        private readonly void EnsureAvailable(int count)
        {
            if (this._remaining.Length < count)
            {
                throw new MilterProtocolException($"Payload too short, expected {count} more bytes but only {this._remaining.Length} available");
            }
        }

        internal static string Decode(ReadOnlySpan<byte> data) => TextEncoding.GetString(data);

        internal static int GetByteCount(string value) => TextEncoding.GetByteCount(value);

        internal static int Encode(string value, Span<byte> destination) => TextEncoding.GetBytes(value, destination);
    }
}
