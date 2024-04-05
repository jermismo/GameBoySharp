using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

// building this based on https://github.com/mpostaire/gbmulator/blob/master/src/core/apu.c 

namespace GameBoySharp.Emu
{
    public class ApuChannel
    {
        public byte Id { get; set; }
        public byte WavePosition { get; set; }
        public byte DutyPosition { get; set; }
        public byte Duty { get; set; }
        public int FreqencyTimer { get; set; }
        public int LengthCounter { get; set; }
        public int EnvelopePeriod { get; set; }
        public byte EnvelopeVolume { get; set; }
        public int SweepTimer { get; set; }
        public int SweepFrequency { get; set; }
        public byte SweepEnabled { get; set; }
        // Registers
        public byte NRx0 { get; set; }
        public byte NRx1 { get; set; }
        public byte NRx2 { get; set; }
        public byte NRx3 { get; set; }
        public byte NRx4 { get; set; }
        public short LFSR { get; set; }

        public ApuChannel(byte id)
        {
            this.Id = id;
        }
    }

    public class APU2
    {
        uint takeSampleCyclesCount;
        uint dynamicSamplingRate;
        byte frameSequencer;
        uint FrameSequencerCyclesCount;

        ApuChannel channel1 = new ApuChannel(1);
        ApuChannel channel2 = new ApuChannel(2);
        ApuChannel channel3 = new ApuChannel(3);
        ApuChannel channel4 = new ApuChannel(4);

        static readonly byte[][] dutyCycles = new byte[][] {
            new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 },
            new byte[] { 1, 0, 0, 0, 0, 0, 0, 1 },
            new byte[] { 1, 0, 0, 0, 0, 1, 1, 1 },
            new byte[] { 0, 1, 1, 1, 1, 1, 1, 0 }
        };

        #region APU Register Defs

        // channel 1                // channel 2                // channel 3                // channel 4
        const int NR10 = 0xFF10;                                const int NR30 = 0xFF1A;
        const int NR11 = 0xFF11;    const int NR21 = 0xFF16;    const int NR31 = 0xFF1B;    const int NR41 = 0xFF20;
        const int NR12 = 0xFF12;    const int NR22 = 0xFF17;    const int NR32 = 0xFF1C;    const int NR42 = 0xFF21;
        const int NR13 = 0xFF13;    const int NR23 = 0xFF18;    const int NR33 = 0xFF1D;    const int NR43 = 0xFF22;
        const int NR14 = 0xFF14;    const int NR24 = 0xFF19;    const int NR34 = 0xFF1E;    const int NR44 = 0xFF23;

        // control and status
        const int NR50 = 0xFF24;
        const int NR51 = 0xFF25;
        const int NR52 = 0xFF26;

        #endregion

        MMU mmu;

        public APU2(MMU mmu)
        {
            this.mmu = mmu;
        }

        public bool IsApuEnabled()
        {
            return Utils.BitOps.IsBitSet(7, mmu.ReadByte(NR52));
        }

        public bool IsChannelEnabled(byte channelId)
        {
            return Utils.BitOps.IsBitSet(channelId, mmu.ReadByte(NR52));
        }

        public void EnableChannel(byte channelId)
        {
            var val = mmu.ReadByte(NR52);
            mmu.WriteByte(NR52, Utils.BitOps.BitSet(channelId, val));
        }

        public void DisableChannel(byte channelId)
        {
            var val = mmu.ReadByte(NR52);
            mmu.WriteByte(NR52, Utils.BitOps.BitClear(channelId, val));
        }

        public void ChannelStep(ApuChannel c)
        {
            c.FreqencyTimer--;
            if (c.FreqencyTimer <= 0)
            {
                if (c.Id == 4) // channel 4
                {
                    int divisor = c.NRx3 & 0x07;
                    c.FreqencyTimer = divisor == 0 ? 8 : divisor << 4;
                    c.FreqencyTimer <<= (c.NRx3 >> 4);
                    int xor_ret = (c.LFSR & 0x01) ^ (c.LFSR & 0x02) >> 1;
                    c.LFSR = (short)((c.LFSR >> 1) | (xor_ret << 14));
                    if (((c.NRx3 >> 3) & 0x01) != 0)
                    {
                        c.LFSR = Utils.BitOps.BitClear(c.LFSR, 6);
                        c.LFSR |= (short)(xor_ret << 6);
                    }
                    return;
                }
                // else
                var freq = ((c.NRx4 & 0x07) << 8) | c.NRx3;
                if (c.Id == 3) // channel 3
                {
                    c.FreqencyTimer = (2048 - freq) * 2;
                    c.WavePosition = (byte)((c.WavePosition + 1) % 32);
                    return;
                }
                c.FreqencyTimer = (2048 - freq) * 4;
                c.DutyPosition = (byte)((c.DutyPosition + 1) % 8);
            }
        }

        public void ChannelLength(ApuChannel c)
        {
            // is length enabled?
            if (!Utils.BitOps.IsBitSet(6, c.NRx4)) return;

            c.LengthCounter--;
            if (c.LengthCounter <= 0)
            {
                DisableChannel(c.Id);
            }
        }

        public int CalculateSweepFrequency(ApuChannel c)
        {
            var freq = c.SweepFrequency >> (c.NRx0 & 0x70);
            if ((c.NRx0 & 0x08) >> 3 != 0)
            {
                freq = c.SweepFrequency - freq;
            }
            else
            {
                freq = c.SweepFrequency + freq;
            }

            if (freq > 2047) DisableChannel(c.Id);
            return freq;
        }

        public void ChannelSweep(ApuChannel c)
        {
            c.SweepTimer--;
            if (c.SweepTimer <= 0)
            {
                var sweepPeriod = (c.NRx0 & 0x70) >> 4;
                c.SweepTimer = sweepPeriod > 0 ? sweepPeriod : 8;
                if (c.SweepEnabled != 0 && sweepPeriod > 0)
                {
                    var sweepShift = c.NRx0 & 0x07;
                    var newFreq = CalculateSweepFrequency(c);
                    if (newFreq < 2048 && sweepShift > 0)
                    {
                        c.SweepFrequency = newFreq;
                        c.NRx3 = (byte)(newFreq & 0xFF);
                        c.NRx4 = (byte)((newFreq >> 8) & 0x07);
                        // TODO: for overflow check? is this nessecary here
                        //       or shoud we just check to disable the channel?
                        CalculateSweepFrequency(c);
                    }
                }
            }
        }

        public void ChannelEnvelope(ApuChannel c)
        {
            if ((c.NRx2 & 0x07) == 0) return;
            c.EnvelopePeriod--;
            if (c.EnvelopePeriod <= 0)
            {
                c.EnvelopePeriod = c.NRx2 & 0x07;
                var direction = (c.NRx2 & 0x08) >> 3;
                if (c.EnvelopeVolume < 0x0F && direction != 0)
                {
                    c.EnvelopeVolume++;
                }
                else if (c.EnvelopeVolume > 0x00 && direction == 0)
                {
                    c.EnvelopeVolume--;
                }
            }
        }

        public void ApuChannelTrigger(ApuChannel c)
        {
            EnableChannel(c.Id);
            if (c.LengthCounter <= 0) c.LengthCounter = c.Id == 3 ? 265 : 64;

            // [JC] from original C code, todo in place
            // TODO find out if this should really be done
            // byte_t freq = ((*c->NRx4 & 0x03) << 8) | *c->NRx3;
            // if (c->id == CHANNEL_3) {
            //     c->freq_timer = ((2048 - freq) * 2);
            //     c->wave_position = 0;
            // } else {
            //     c->freq_timer = ((2048 - freq) * 4);
            // }

            if (c.Id != 3)
            {
                c.EnvelopePeriod = c.NRx2 & 0x07;
                c.EnvelopeVolume = (byte)(c.NRx2 >> 4);
            }

            if (c.Id == 1)
            {
                c.SweepFrequency = ((c.NRx4 & 0x07) << 8) | c.NRx3;
                var sweepPeriod = (c.NRx0 & 0x70) >> 4;
                c.SweepTimer = sweepPeriod > 0 ? sweepPeriod : 8;
                var sweepShift = c.NRx0 & 0x07;
                c.SweepEnabled = (sweepPeriod > 0 || sweepShift > 0) ? (byte)1 : (byte)0;
                if (sweepShift > 0) CalculateSweepFrequency(c);
            }

            if (c.Id == 4)
            {
                c.LFSR = 0x7FFF;
            }

            if ((c.Id == 3 && !Utils.BitOps.IsBitSet(7, c.NRx0)) || ((c.Id != 3) && (c.NRx2 >> 3 == 0)))
            {
                DisableChannel(c.Id);
            }
        }

        public float ChannelDac(ApuChannel c)
        {
            switch (c.Id)
            {
                case 1:
                case 2:
                    if (c.NRx2 >> 3 != 0 && IsChannelEnabled(c.Id))
                        return -(((c.Duty * c.EnvelopeVolume) / 7.5f) - 1.0f);
                    break;
                case 3:
                    // TODO: from original code, channel 3 enabled might not be working
                    if (c.NRx0 >> 7 != 0 /* && IsChannelEnabled(c.Id) */)
                    {
                        var sample = mmu.ReadByte((ushort)(0xFF30 + (c.WavePosition / 2)));
                        if (c.WavePosition % 2 == 0) sample >>= 4;
                        sample &= 0x0F;
                        switch((mmu.ReadByte(NR32) >> 5) & 0x03)
                        {
                            case 0: sample >>= 4; break; // mute
                            case 2: sample >>= 1; break; // 50% volume
                            case 3: sample >>= 2; break; // 25% volume
                        }
                        return -((sample / 7.5f) - 1.0f);
                    }
                    break;
                case 4:
                    if (c.NRx2 >> 3 != 0 && IsChannelEnabled(4))
                    {
                        var val = (c.LFSR & 0x01) == 0 ? 1 : 0;
                        return -(((val * c.EnvelopeVolume) / 7.5f) / 1.0f);
                    }
                    break;
            }
            return 0.0f;
        }

        public void ApuStep()
        {
            if (!IsApuEnabled()) return;

            for(int cycles = 0; cycles < 4; cycles++)
            {
                FrameSequencerCyclesCount++;
                if (FrameSequencerCyclesCount >= 8192) // 512 Hz
                {
                    FrameSequencerCyclesCount = 0;
                    switch (frameSequencer)
                    {
                        case 0:
                        case 4:
                            ChannelLength(channel1);
                            ChannelLength(channel2);
                            ChannelLength(channel3);
                            ChannelLength(channel4);
                            break;
                        case 2:
                        case 6:
                            ChannelLength(channel1);
                            ChannelSweep(channel1);
                            ChannelLength(channel2);
                            ChannelLength(channel3);
                            ChannelLength(channel4);
                            break;
                        case 7:
                            ChannelEnvelope(channel1);
                            ChannelEnvelope(channel2);
                            ChannelEnvelope(channel4);
                            break;
                    }
                    frameSequencer = (byte)((frameSequencer + 1) % 8);
                }
                ChannelStep(channel1);
                ChannelStep(channel2);
                ChannelStep(channel3);
                ChannelStep(channel4);

                // TODO: skip samples when emulation speed too fast

                takeSampleCyclesCount++;
                // TODO: STOPPED HERE
            }
        }
    }
}
