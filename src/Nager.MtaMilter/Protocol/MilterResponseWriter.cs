using System.Buffers;
using System.Buffers.Binary;

namespace Nager.MtaMilter.Protocol
{
    /// <summary>
    /// Builds milter response frames (4 byte big endian length, 1 byte code, payload)
    /// into a single buffer so that all responses of one command are sent with one write.
    /// </summary>
    internal sealed class MilterResponseWriter
    {
        private readonly ArrayBufferWriter<byte> _buffer = new(256);

        public ReadOnlyMemory<byte> WrittenMemory => this._buffer.WrittenMemory;

        public int Count { get; private set; }

        public void Clear()
        {
            this._buffer.Clear();
            this.Count = 0;
        }

        public void Write(byte code)
        {
            this.BeginFrame(code, 0);
        }

        public void Write(byte code, ReadOnlySpan<byte> payload)
        {
            var span = this.BeginFrame(code, payload.Length);
            payload.CopyTo(span);
        }

        /// <summary>
        /// Writes a frame whose payload consists of NUL terminated strings
        /// </summary>
        public void WriteStrings(byte code, params string[] values)
        {
            this.WriteStringsCore(code, null, values);
        }

        /// <summary>
        /// Writes a frame with an optional leading big endian uint32 followed by NUL terminated strings
        /// </summary>
        public void WriteIndexedStrings(byte code, uint index, params string[] values)
        {
            this.WriteStringsCore(code, index, values);
        }

        private void WriteStringsCore(byte code, uint? prefix, string[] values)
        {
            var length = prefix.HasValue ? 4 : 0;
            foreach (var value in values)
            {
                length += MilterPayloadReader.GetByteCount(value) + 1;
            }

            var span = this.BeginFrame(code, length);
            if (prefix.HasValue)
            {
                BinaryPrimitives.WriteUInt32BigEndian(span, prefix.Value);
                span = span[4..];
            }

            foreach (var value in values)
            {
                var written = MilterPayloadReader.Encode(value, span);
                span[written] = 0x00;
                span = span[(written + 1)..];
            }
        }

        public void WriteOptionNegotiation(uint version, MilterActions actions, MilterProtocolOptions protocol)
        {
            var span = this.BeginFrame(MilterResponseCode.OptionNegotiation, 12);
            BinaryPrimitives.WriteUInt32BigEndian(span, version);
            BinaryPrimitives.WriteUInt32BigEndian(span[4..], (uint)actions);
            BinaryPrimitives.WriteUInt32BigEndian(span[8..], (uint)protocol);
        }

        private Span<byte> BeginFrame(byte code, int payloadLength)
        {
            var frameLength = payloadLength + 1;
            var span = this._buffer.GetSpan(4 + frameLength);
            BinaryPrimitives.WriteUInt32BigEndian(span, (uint)frameLength);
            span[4] = code;
            this._buffer.Advance(4 + frameLength);
            this.Count++;

            return span.Slice(5, payloadLength);
        }
    }
}
