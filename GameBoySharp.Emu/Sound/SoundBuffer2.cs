using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GameBoySharp.Emu.Sound
{
    public class SoundBuffer2
    {

        private float[] buffer;
        private int writePosition = 0;
        private int readPosition = 0;
        private bool bufferFull = false;

        public SoundBuffer2(int size)
        {
            buffer = new float[size];
        }

        public int Capacity => buffer.Length;

        public bool IsEmpty => !bufferFull & (writePosition == readPosition);

        public bool IsFull => bufferFull;

        public void Write(float value)
        {
            buffer[writePosition] = value;
            writePosition = (writePosition + 1) % Capacity;
            if (writePosition == readPosition)
            {
                bufferFull = true;
            }
        }

        public float Read()
        {
            if (IsEmpty)
            {
                throw new InvalidOperationException("Sound Buffer is empty.");
            }
            var result = buffer[readPosition];
            readPosition = (readPosition + 1) % Capacity;

            if (bufferFull)
            {
                bufferFull = false;
            }

            return result;
        }

        public Span<float> Read(int length)
        {
            var len = Math.Min(length, ReadableLength());

            if (len == 0) return Span<float>.Empty;

            var span = buffer.AsSpan();

            if (writePosition >= readPosition)
            {
                return span.Slice(readPosition, len);
            }

            var part1 = span.Slice(readPosition, buffer.Length - readPosition);
            var part2 = span.Slice(0, writePosition - 1);

            var bytes = new float[len];

            Array.Copy(part1.ToArray(), 0, bytes, 0, part1.Length);
            Array.Copy(part2.ToArray(), 0, bytes, part1.Length, part2.Length);

            return bytes.AsSpan();
        }

        public int ReadableLength()
        {
            if (bufferFull) return Capacity;
            if (writePosition >= readPosition)
            {
                return writePosition - readPosition;
            }
            return Capacity - readPosition + writePosition;
        }

    }
}
