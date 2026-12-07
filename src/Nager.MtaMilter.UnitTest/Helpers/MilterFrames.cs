using System.Buffers.Binary;
using System.Text;

namespace Nager.MtaMilter.UnitTest.Helpers
{
    internal sealed record MilterFrame(char Code, byte[] Payload)
    {
        public string PayloadText => Encoding.UTF8.GetString(this.Payload);
    }

    internal static class MilterFrames
    {
        public static byte[] Build(char command, params string[] nulTerminatedStrings)
        {
            var payload = new List<byte>();
            foreach (var value in nulTerminatedStrings)
            {
                payload.AddRange(Encoding.UTF8.GetBytes(value));
                payload.Add(0x00);
            }

            return Build(command, payload.ToArray());
        }

        public static byte[] Build(char command, byte[] payload)
        {
            var frame = new byte[4 + 1 + payload.Length];
            BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)(payload.Length + 1));
            frame[4] = (byte)command;
            payload.CopyTo(frame, 5);
            return frame;
        }

        public static byte[] OptionNegotiation(uint version = 6, uint actions = 0x1FF, uint protocol = 0x1FFFFF)
        {
            var payload = new byte[12];
            BinaryPrimitives.WriteUInt32BigEndian(payload, version);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4), actions);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(8), protocol);
            return Build('O', payload);
        }

        public static List<MilterFrame> Parse(ReadOnlySpan<byte> data)
        {
            var frames = new List<MilterFrame>();
            while (!data.IsEmpty)
            {
                var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data);
                frames.Add(new MilterFrame((char)data[4], data.Slice(5, length - 1).ToArray()));
                data = data[(4 + length)..];
            }

            return frames;
        }
    }

    /// <summary>
    /// Stream that returns the input in small pieces (simulates TCP fragmentation) and records the output
    /// </summary>
    internal sealed class ChunkedDuplexStream : Stream
    {
        private readonly byte[] _input;
        private readonly int _chunkSize;
        private int _position;

        public ChunkedDuplexStream(byte[] input, int chunkSize)
        {
            this._input = input;
            this._chunkSize = chunkSize;
        }

        public MemoryStream Output { get; } = new();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var length = Math.Min(Math.Min(count, this._chunkSize), this._input.Length - this._position);
            Array.Copy(this._input, this._position, buffer, offset, length);
            this._position += length;
            return length;
        }

        public override void Write(byte[] buffer, int offset, int count) => this.Output.Write(buffer, offset, count);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
