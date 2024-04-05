using GameBoySharp.Emu;
using NAudio.Wave;

namespace GameBoySharpWinForms
{
    internal class ApuBufferReader : ISampleProvider
    {
        private WaveFormat format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        private APU apu;

        public WaveFormat WaveFormat => format;

        public ApuBufferReader(APU apu)
        {
            this.apu = apu;
        }

        public int Read(float[] buffer, int offset, int count)
        {           
            int read = 0;
            int len = apu.BufferRight.ReadableLength();

            for(int i = offset; i < count; i += 2)
            {
                if (len > 0)
                {
                    buffer[i] = apu.BufferLeft.Read();
                    buffer[i + 1] = apu.BufferRight.Read();
                    len--;
                }
                else break;
                read += 2;
            }

            return read;
        }
    }
}
