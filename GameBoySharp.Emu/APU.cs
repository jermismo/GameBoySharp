// https://gbdev.gg8.se/wiki/articles/Gameboy_sound_hardware

using GameBoySharp.Emu.Core;
using GameBoySharp.Emu.Sound;
using GameBoySharp.Emu.Utils;
using System.Diagnostics;

namespace GameBoySharp.Emu
{
    /// <summary>
    /// Audio Processing Unit
    /// </summary>
    [DebuggerDisplay("APU on:{SoundEnabled} Volume:{VolumeLeft}/{VolumeRight}")]
    public class APU
    {
        /// <summary>
        /// The Audio output rate in Hz.
        /// </summary>
        public const int SampleRate = 44100;
        public const int NativeSampleRate = 4296600; // 465 * 154 * 60
        public const int NativeSampleRatio = 4;

        const int SequencerRate = 8230; // NativeSampleRate / 8 / 64
        const int BufferLength = 0xFFFF; //0x8000;
        const int MaxVolume = 16;
        const int FilterOrder = 63;

        private MMU mmu;

        private SquareWaveGenerator channel1;
        private SquareWaveGenerator channel2;
        private WaveTableGenerator channel3;
        private NoiseGenerator channel4;
        private LowPassFilter filterRight;
        private LowPassFilter filterLeft;

        int currentCycle = 0;
        int subCycles = SequencerRate;
        int sampleCounter;
        float sampleSync;
        float sampleStepSize = SampleRate * NativeSampleRatio;
        float[] samples = new float[4];

        float sampleRight, sampleLeft, smplRightPrev, smplLeftPrev;
        float? t;

        int cycleSkip = NativeSampleRatio;

        public float ch1vol = 1;
        public float ch2vol = 1;
        public float ch3vol = 1;
        public float ch4vol = 1;

        public SoundBuffer BufferRight { get; set; }
        public SoundBuffer BufferLeft { get; set; }

        #region Channel 1 (Square 1) Registers

        /// <summary>
        /// Square 1 Sweep, Period, Negate, Shift
        /// </summary>
        /// <remarks>
        /// Bits: -PPP NSSS
        /// </remarks>
        public const ushort NR10 = 0xFF10;

        /// <summary>
        /// Square 1 Duty, Length Load
        /// </summary>
        /// <remarks>
        /// Bits: DDLL LLLL
        /// </remarks>
        public const ushort NR11 = 0xFF11;

        /// <summary>
        /// Square 1 Starting volume, envelope add mode, period
        /// </summary>
        /// <remarks>
        /// Bits: VVVV APPP
        /// </remarks>
        public const ushort NR12 = 0xFF12;

        /// <summary>
        /// Square 1 Frequency LSB
        /// </summary>
        /// <remarks>
        /// Bits: FFFF FFFF
        /// </remarks>
        public const ushort NR13 = 0xFF13;

        /// <summary>
        /// Square 1 Trigger, Length enable, Frequency MSB
        /// </summary>
        /// <remarks>
        /// Bits: TL-- -FFF
        /// </remarks>
        public const ushort NR14 = 0xFF14;

        #endregion

        #region Channel 2 (Square 2) Registers

        /// <summary>
        /// Square 2 Duty, Length Load
        /// </summary>
        /// <remarks>
        /// Bits: DDLL LLLL
        /// </remarks>
        public const ushort NR21 = 0xFF16;

        /// <summary>
        /// Square 2 Starting volume, envelope add mode, period
        /// </summary>
        /// <remarks>
        /// Bits: VVVV APPP
        /// </remarks>
        public const ushort NR22 = 0xFF17;

        /// <summary>
        /// Square 2 Frequency LSB
        /// </summary>
        /// <remarks>
        /// Bits: FFFF FFFF
        /// </remarks>
        public const ushort NR23 = 0xFF18;

        /// <summary>
        /// Square 2 Trigger, Length enable, Frequency MSB
        /// </summary>
        /// <remarks>
        /// Bits: TL-- -FFF
        /// </remarks>
        public const ushort NR24 = 0xFF19;

        #endregion

        #region Channel 3 (Wave) Registers

        /// <summary>
        /// Wave DAC Power
        /// </summary>
        /// <remarks>
        /// Bits: E--- ----
        /// </remarks>
        public const ushort NR30 = 0xFF1A;

        /// <summary>
        /// Wave Length Load
        /// </summary>
        /// <remarks>
        /// Bits: LLLL LLLL
        /// </remarks>
        public const ushort NR31 = 0xFF1B;

        /// <summary>
        /// Wave Volume Code (00=0%, 01=100%, 10=50%, 11=25%
        /// </summary>
        /// <remarks>
        /// Bits: -VV- ----
        /// </remarks>
        public const ushort NR32 = 0xFF1C;

        /// <summary>
        /// Wave Frequency LSB
        /// </summary>
        /// <remarks>
        /// Bits: FFFF FFFF
        /// </remarks>
        public const ushort NR33 = 0xFF1D;

        /// <summary>
        /// Wave Trigger, Length Enable, Frequency MSB
        /// </summary>
        /// <remarks>
        /// Bits: TL-- -FFF
        /// </remarks>
        public const ushort NR34 = 0xFF1E;

        #endregion

        #region Channel 4 (Noise) Registers

        /// <summary>
        /// Noise Length Load
        /// </summary>
        /// <remarks>
        /// Bits: --LL LLLL
        /// </remarks>
        public const ushort NR41 = 0xFF20;

        /// <summary>
        /// Noise Starting volume, envelope add mode, period
        /// </summary>
        /// <remarks>
        /// Bits: VVVV-APPP
        /// </remarks>
        public const ushort NR42 = 0xFF21;

        /// <summary>
        /// Noise Clock shift, width mode of LFSR, divisor code
        /// </summary>
        /// <remarks>
        /// Bits: SSSS WDDD
        /// </remarks>
        public const ushort NR43 = 0xFF22;

        /// <summary>
        /// Noise Tigger, length enable
        /// </summary>
        /// <remarks>
        /// Bits: TL-- ----
        /// </remarks>
        public const ushort NR44 = 0xFF23;

        #endregion

        #region Control / Status Registers

        /// <summary>
        /// Vin Left enable, left volume, vin right enable, right volume
        /// </summary>
        /// <remarks>
        /// Bits: ALLLBRRR
        /// </remarks>
        public const ushort NR50 = 0xFF24;

        /// <summary>
        /// Left enables, right enables
        /// </summary>
        /// <remarks>
        /// Bits: NW21 NW21
        /// </remarks>
        public const ushort NR51 = 0xFF25;

        /// <summary>
        /// Power control / status, channel length statuses
        /// </summary>
        /// <remarks>
        /// Bits: P--- NW21
        /// </remarks>
        public const ushort NR52 = 0xFF26;

        public int VolumeRight => (mmu.ReadIO(NR50) & 0x7) + 1;
        public int VolumeLeft => ((mmu.ReadIO(NR50) >> 4) & 0x7) + 1;

        public bool Channel1_Left_On => BitOps.IsBitSet(0, mmu.ReadIO(NR51));
        public bool Channel2_Left_On => BitOps.IsBitSet(1, mmu.ReadIO(NR51));
        public bool Channel3_Left_On => BitOps.IsBitSet(2, mmu.ReadIO(NR51));
        public bool Channel4_Left_On => BitOps.IsBitSet(3, mmu.ReadIO(NR51));
        public bool Channel1_Right_On => BitOps.IsBitSet(4, mmu.ReadIO(NR51));
        public bool Channel2_Right_On => BitOps.IsBitSet(5, mmu.ReadIO(NR51));
        public bool Channel3_Right_On => BitOps.IsBitSet(6, mmu.ReadIO(NR51));
        public bool Channel4_Right_On => BitOps.IsBitSet(7, mmu.ReadIO(NR51));

        public bool SoundEnabled => BitOps.IsBitSet(7, mmu.ReadIO(NR52));

        #endregion

        public APU(MMU mmu)
        {
            this.mmu = mmu;
            mmu.IODataWrite += Mmu_IODataWrite;
            Reset();
        }

        public void Reset()
        {
            BufferLeft = new SoundBuffer(BufferLength);
            BufferRight = new SoundBuffer(BufferLength);

            channel1 = new SquareWaveGenerator();
            channel2 = new SquareWaveGenerator() { IgnoreSweep = true };
            channel3 = new WaveTableGenerator();
            channel4 = new NoiseGenerator();

            filterRight = new LowPassFilter(NativeSampleRate / NativeSampleRatio, SampleRate, FilterOrder);
            filterLeft = new LowPassFilter(NativeSampleRate / NativeSampleRatio, SampleRate, FilterOrder);
        }

        private void Mmu_IODataWrite(object? sender, MmuDataArgs e)
        {
            // APU IO Addresses
            if (e.Address is >= NR10 and <= NR50)
            {
                switch (e.Address)
                {
                    // channel 1
                    case NR10:
                        if (SoundEnabled) channel1.SetSweep(e.Data); 
                        break;
                    case NR11:
                        channel1.SetDuty(e.Data); 
                        break;
                    case NR12:
                        if (SoundEnabled) channel1.SetEnvelope(e.Data); 
                        break;
                    case NR13:
                        if (SoundEnabled) channel1.BaseFrequency = (channel1.BaseFrequency & 0x700) | e.Data;
                        break;
                    case NR14:
                        if (SoundEnabled)
                        {
                            channel1.BaseFrequency = (channel1.BaseFrequency & 0xFF) | ((e.Data & 0x7) << 8);
                            channel1.Repeat = !BitOps.IsBitSet(6, e.Data);
                            if (BitOps.IsBitSet(7, e.Data))
                            {
                                channel1.Reset();
                            }
                        }
                        break;
                    // channel 2
                    case NR21:
                        channel2.SetDuty(e.Data); 
                        break;
                    case NR22:
                        if (SoundEnabled) channel2.SetEnvelope(e.Data);
                        break;
                    case NR23:
                        if (SoundEnabled) channel2.BaseFrequency = (channel2.BaseFrequency & 0x700) | e.Data;
                        break;
                    case NR24:
                        if (SoundEnabled)
                        {
                            channel2.BaseFrequency = (channel2.BaseFrequency & 0xFF) | ((e.Data & 0x7) << 8);
                            channel2.Repeat = !BitOps.IsBitSet(6, e.Data);
                            if (BitOps.IsBitSet(7, e.Data))
                            {
                                channel2.Reset();
                            }
                        }
                        break;
                    // channel 3
                    case NR30:
                        if (SoundEnabled) channel3.CanPlay = BitOps.IsBitSet(7, e.Data);
                        break;
                    case NR31:
                        channel3.Length = e.Data;
                        break;
                    case NR32:
                        if (SoundEnabled) channel3.SetOutput(e.Data);
                        break;
                    case NR33:
                        if (SoundEnabled) channel3.Frequency = (channel3.Frequency & 0x700) | e.Data;
                        break;
                    case NR34:
                        if (SoundEnabled)
                        {
                            channel3.Frequency = (channel3.Frequency & 0xFF) | ((e.Data & 0x7) << 8);
                            channel3.Repeat = !BitOps.IsBitSet(6, e.Data);
                            if (BitOps.IsBitSet(7, e.Data))
                            {
                                channel3.Reset();
                            }
                        }
                        break;
                    case NR41:
                        channel4.Length = e.Data & 0x3F;
                        break;
                    case NR42:
                        if (SoundEnabled) channel4.SetEnvelope(e.Data);
                        break;
                    case NR43:
                        if (SoundEnabled) channel4.SetPolynomial(e.Data);
                        break;
                    case NR44:
                        if (SoundEnabled)
                        {
                            channel4.Repeat = !BitOps.IsBitSet(6, e.Data);
                            if (BitOps.IsBitSet(7, e.Data))
                            {
                                channel4.Reset();
                            }
                        }
                        break;
                }
            }
            else if (e.Address >= 0xFF30 && e.Address <= 0xFF3F)
            {
                // Wave Table data
                int a = (e.Address - 0xFF30) * 2;
                channel3.WaveData[a] = (byte)((e.Data & 0xF0) >> 4);
                channel3.WaveData[a + 1] = (byte)(e.Data & 0xF);
            }
        }

        public void Update(int cycles)
        {
            while(cycles > 0)
            {
                var runTo = Math.Min(Math.Max(subCycles, 1), cycles);
                cycles -= runTo;
                for (int i = 0; i < runTo; i++)
                {
                    GenerateSample();
                }
                subCycles -= runTo;
                while (subCycles < 0)
                {
                    subCycles += SequencerRate;
                    RunCycle();
                }
            }
        }

        private void RunCycle()
        {
            switch(currentCycle)
            {
                case 0: LengthClock(); break;
                case 2: LengthClock(); SweepClock(); break;
                case 4: LengthClock(); break;
                case 6: LengthClock(); SweepClock(); break;
                case 7: EnvelopeClock(); currentCycle = 0; return;
            }
            currentCycle++;
        }

        private void LengthClock()
        {
            channel1.LengthClock();
            channel2.LengthClock();
            channel3.LengthClock();
            channel4.LengthClock();
        }

        private void SweepClock()
        {
            channel1.SweepClock();
        }

        private void EnvelopeClock()
        {
            channel1.EnvelopeClock();
            channel2.EnvelopeClock();
            channel4.EnvelopeClock();
        }

        private void GenerateSample()
        {
            sampleCounter++;
            if (sampleCounter >= cycleSkip)
            {
                sampleCounter -= cycleSkip;
                sampleSync += sampleStepSize;

                if (SoundEnabled)
                {
                    GetSoundOutRight();
                    GetSoundOutLeft();
                }
                else
                {
                    sampleRight = sampleLeft = 0;
                }

                filterRight.AddSample(sampleRight);
                filterLeft.AddSample(sampleLeft);

                if (NativeSampleRate - sampleSync < sampleStepSize)
                {
                    if (t == null)
                    {
                        smplRightPrev = filterRight.GetSample();
                        smplLeftPrev = filterLeft.GetSample();
                        t = (NativeSampleRate - sampleSync) / sampleStepSize;
                    }
                    else
                    {
                        var fRSmple = filterRight.GetSample();
                        var fLSmple = filterLeft.GetSample();

                        var lerpLeft = Num.Lerp(smplRightPrev, fRSmple, t.Value);
                        var lefpRight = Num.Lerp(smplLeftPrev, fLSmple, t.Value);

                        BufferLeft.Push(lerpLeft / MaxVolume);
                        BufferRight.Push(lefpRight / MaxVolume);
                        sampleSync -= NativeSampleRate;
                        t = null;
                    }
                }
            }
        }

        private void GetSoundOutRight()
        {
            sampleRight = 0;

            if (Channel1_Right_On)
            {
                samples[0] = channel1.Play(1) * ch1vol;
                sampleRight += samples[0];
            }
            if (Channel2_Right_On)
            {
                samples[1] = channel2.Play(1) * ch2vol;
                sampleRight += samples[1];
            }
            if (Channel3_Right_On)
            {
                samples[2] = channel3.Play(1) * ch3vol;
                sampleRight += samples[2];
            }
            if (Channel4_Right_On)
            {
                samples[3] = channel4.Play(1) * ch4vol;
                sampleRight += samples[3];
            }

            sampleRight *= VolumeRight;
        }

        private void GetSoundOutLeft()
        {
            sampleLeft = 0;

            if (Channel1_Left_On)
            {
                sampleLeft += Channel1_Right_On ? samples[0] : channel1.Play(1) * ch1vol;
            }
            if (Channel2_Left_On)
            {
                sampleLeft += Channel1_Right_On ? samples[1] : channel2.Play(1) * ch2vol;
            }
            if (Channel3_Left_On)
            {
                sampleLeft += Channel1_Right_On ? samples[2] : channel3.Play(1) * ch3vol;
            }
            if (Channel4_Left_On)
            {
                sampleLeft += Channel1_Right_On ? samples[3] : channel4.Play(1) * ch4vol;
            }

            sampleLeft *= VolumeLeft;
        }

    }
}
