namespace RTCMLogger
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    /// <summary>Splits the modem's diagnostic byte stream into log packets (HDLC framing, CRC-16).</summary>
    public sealed class DiagFramer
    {
        const int MaxFrame = 65536;

        readonly byte[] _buf = new byte[MaxFrame];
        int _len;
        bool _escape;
        bool _overflow;

        public long BadFrames { get; private set; }

        /// <summary>Log code and payload; the payload is only valid during the call.</summary>
        public delegate void PacketHandler(int code, ReadOnlySpan<byte> payload);

        public void Feed(ReadOnlySpan<byte> data, PacketHandler handler)
        {
            foreach (byte b in data)
            {
                if (b == 0x7e)
                {
                    Finish(handler);
                }
                else if (b == 0x7d)
                {
                    _escape = true;
                }
                else if (_len >= MaxFrame)
                {
                    _overflow = true;
                }
                else
                {
                    _buf[_len++] = _escape ? (byte)(b ^ 0x20) : b;
                    _escape = false;
                }
            }
        }

        void Finish(PacketHandler handler)
        {
            int n = _len;
            bool ok = !_overflow;
            _len = 0;
            _escape = false;
            _overflow = false;

            // 0x10 = log packet: 16 bytes of header, payload, CRC
            if (n < 18 || _buf[0] != 0x10)
            {
                return;
            }

            if (!ok || Crc16(_buf.AsSpan(0, n - 2)) != (_buf[n - 2] | _buf[n - 1] << 8))
            {
                BadFrames++;
                return;
            }

            handler(_buf[6] | _buf[7] << 8, _buf.AsSpan(16, n - 18));
        }

        static int Crc16(ReadOnlySpan<byte> data)
        {
            int c = 0xffff;
            foreach (byte b in data)
            {
                c ^= b;
                for (int i = 0; i < 8; i++)
                {
                    c = (c & 1) != 0 ? (c >> 1) ^ 0x8408 : c >> 1;
                }
            }

            return c ^ 0xffff;
        }
    }

    /// <summary>
    /// Measurement logs of a Qualcomm modem (0x1477 GPS, 0x1480 GLONASS, 0x1756 BeiDou, 0x1886 Galileo)
    /// -> RTKLIB-style observations. The record layout and the timing were worked out on a Sony Xperia
    /// XZ Premium (MSM8998) against a UM982 base; other modems may differ.
    /// Not thread safe.
    /// </summary>
    public sealed class DiagConverter
    {
        /// <summary>The phase belongs to this long before the bit edge of the code measurement (20.4-21.3 ms in three sessions).</summary>
        const double PhaseDelayMs = 21.0;

        // 20 ms intervals added up by the modem: 47 of 50 in a normal second
        const int IntervalsPerSecond = 50;
        const int UsualIntervals = 47;
        const double SpeedOfLight = 299792458.0;

        const int StateTracking = 5;
        const uint StatusTimeOk = 0x1f;
        const uint StatusPolarityKnown = 0x40;
        const uint StatusPolarityPositive = 0x80;
        const uint StatusFresh = 0x8000000;

        const int TailSize = 63;
        const double MaxGapS = 1.5;             // a longer break starts a new phase arc
        const int MinSatsForSlipTest = 5;

        // slip limits, cycles
        const double SlipLimit = 0.30;
        const double SlipLimitCounter = 0.15;   // when the modem's own slip counter has moved
        const double SlipLimitDoppler = 1.5;    // moving receiver or no history: only Doppler is available
        const double WeakCn0 = 27;              // below this the modem's counter alone is believed

        sealed class Observation
        {
            public int Sys;
            public int Prn;
            public int Fcn;
            public double Wavelength;
            public double CodeM;
            public double PhaseM;
            public bool HasPhase;
            public double SpeedMps;
            public double Cn0;
            public bool PolarityKnown;
            public bool PolarityPositive;
            public byte SlipCounter;
        }

        sealed class Track
        {
            public long Count;
            public double PhaseM;
            public double SpeedMps;
            public byte SlipCounter;
            public bool HasRate;
            public double Rate;                 // m/s, from the last phase step
            public double Accel;                // m/s2 against the other satellites
            public int AccelN;
            public int SlipsInRow;
            public bool HasPolarity;
            public bool Positive;
            public bool SlipPending;            // not yet reported to the encoder

            // work values of the current epoch
            public double Step;                 // m/s
            public double Dt;
            public double Second;               // m, second difference without the satellite's own acceleration
            public double DopplerMisfit;        // m
        }

        readonly Dictionary<int, Observation> _now = new Dictionary<int, Observation>();
        readonly Dictionary<int, Track> _tracks = new Dictionary<int, Track>();
        readonly SortedDictionary<string, long> _stats = new SortedDictionary<string, long>(StringComparer.Ordinal);
        readonly object _statsGate = new object();
        long _count = -1;
        int _systems;                           // bit mask of the logs received for the current epoch
        int _expected;
        bool _hasTime;
        bool _done;
        int _week;
        long _towMs;

        public event Action<EpochData> EpochReady;

        static bool Describe(int code, out int sys, out int header, out int start, out int offset)
        {
            switch (code)
            {
                case 0x1477:
                    sys = RtkwMeas.SysGps; header = 28; start = 7; offset = 0;
                    return true;
                case 0x1480:
                    sys = RtkwMeas.SysGlo; header = 29; start = 7; offset = 64;
                    return true;
                case 0x1756:
                    sys = RtkwMeas.SysCmp; header = 30; start = 7; offset = 200;
                    return true;
                case 0x1886:
                    sys = RtkwMeas.SysGal; header = 30; start = 8; offset = 44;
                    return true;
                default:
                    sys = header = start = offset = 0;
                    return false;
            }
        }

        public void OnPacket(int code, ReadOnlySpan<byte> b)
        {
            if (!Describe(code, out int sys, out int header, out int start, out int offset))
            {
                return;
            }

            int n = b.Length > header ? b[header - 1] : 0;
            if (b.Length < header || b.Length < header + n * (start + TailSize))
            {
                Count("short packet");
                return;
            }

            bool shortHeader = sys == RtkwMeas.SysGps || sys == RtkwMeas.SysGlo;
            long count = U32(b, shortHeader ? 1 : 3);
            uint ms = U32(b, header - 21);
            double bias = F32(b, header - 17);

            // the modem's millisecond counter is common to all systems of one epoch
            if (count != _count)
            {
                Emit();
                _now.Clear();
                _count = count;
                _systems = 0;
                _hasTime = false;
                _done = false;
            }

            if (_done)
            {
                Count("late packet");
                return;
            }

            if (sys == RtkwMeas.SysGps)
            {
                _week = U16(b, header - 23);
                _towMs = ms;
                _hasTime = _week > 2000 && ms < 604_800_000;
            }

            for (int i = 0; i < n; i++)
            {
                ReadSatellite(b.Slice(header + i * (start + TailSize), start + TailSize), sys, start, offset, ms, bias);
            }

            _systems |= 1 << sys;
            if (_hasTime && _expected != 0 && (_systems & _expected) == _expected)
            {
                Emit();
            }
        }

        void ReadSatellite(ReadOnlySpan<byte> r, int sys, int start, int offset, uint ms, double bias)
        {
            ReadOnlySpan<byte> q = r.Slice(start);
            bool channelField = sys == RtkwMeas.SysGlo || sys == RtkwMeas.SysGal;
            int state = channelField ? r[2] : r[1];
            uint status = U32(q, 27);
            if (state != StateTracking || (status & StatusFresh) == 0 || (status & StatusTimeOk) != StatusTimeOk)
            {
                return;
            }

            double latencyMs = I16(q, 2);
            double bitFracMs = F32(q, 11);
            double speed = F32(q, 19);
            double travelMs = (double)ms - U32(q, 7) - bitFracMs - latencyMs;
            if (!(travelMs > 55 && travelMs < 150) || !(Math.Abs(speed) < 1e5))
            {
                Count(Name(sys) + " rejected: travel time");
                return;
            }

            int prn = r[0] - offset;
            int fcn = sys == RtkwMeas.SysGlo ? (sbyte)r[1] : 0;
            double f = sys == RtkwMeas.SysGlo ? 1602e6 + 562500.0 * fcn : sys == RtkwMeas.SysCmp ? 1561.098e6 : 1575.42e6;
            var o = new Observation
            {
                Sys = sys,
                Prn = prn,
                Fcn = fcn,
                Wavelength = SpeedOfLight / f,
                // measured latencyMs before the epoch; the clock bias is inside the code only
                CodeM = (travelMs - bias) * 1e-3 * SpeedOfLight + speed * latencyMs * 1e-3,
                SpeedMps = speed,
                Cn0 = U16(q, 0) / 100.0,
                PolarityKnown = (status & StatusPolarityKnown) != 0,
                PolarityPositive = (status & StatusPolarityPositive) != 0,
                SlipCounter = q[58]
            };

            // sign and magnitude: the fraction follows the sign of the whole part
            int whole = I32(q, 44);
            double frac = U16(q, 48) / 65536.0;
            double cycles = whole < 0 ? whole - frac : whole + frac;

            // the Galileo phase still jumps, so it is not used
            if (whole != 0 && sys != RtkwMeas.SysGal)
            {
                // The code moves to another half of the 20 ms bit in steps of 10 ms and one interval more or
                // less than usual; the phase stays where it was.
                int extraIntervals = U16(q, 5) % IntervalsPerSecond - UsualIntervals;
                double phaseLatencyMs = Math.Abs(extraIntervals) == 1 ? latencyMs - 10 * extraIntervals : latencyMs;
                o.HasPhase = true;
                o.PhaseM = -cycles * o.Wavelength + speed * (phaseLatencyMs + bitFracMs + PhaseDelayMs) * 1e-3;
            }

            Count(Name(sys) + " received");
            _now[sys << 16 | prn] = o;
        }

        void Emit()
        {
            if (_done || _systems == 0)
            {
                return;
            }

            _done = true;
            _expected = _systems;
            if (!_hasTime)
            {
                Count("epochs without GPS time");
                return;
            }

            HashSet<int> slips = FindSlips();
            var list = new List<RtkwMeas>(_now.Count);
            foreach (KeyValuePair<int, Observation> p in _now)
            {
                list.Add(ToMeas(p.Key, p.Value, slips.Contains(p.Key)));
            }

            Count("epochs");
            EpochReady?.Invoke(new EpochData(_week, _towMs, 0.0, list.ToArray()));
        }

        RtkwMeas ToMeas(int key, Observation o, bool slip)
        {
            var m = new RtkwMeas
            {
                Sys = o.Sys,
                Prn = o.Prn,
                Fcn = o.Fcn,
                Flags = RtkwMeas.FPr | RtkwMeas.FPrr,
                Band = (byte)(o.Sys == RtkwMeas.SysCmp ? '2' : '1'),
                Attr = (byte)(o.Sys == RtkwMeas.SysCmp ? 'I' : 'C'),
                PrM = o.CodeM,
                PrrMps = o.SpeedMps,
                Cn0 = o.Cn0
            };

            if (!o.HasPhase)
            {
                return m;
            }

            Track t = _tracks[key];
            if (o.PolarityKnown && t.HasPolarity && t.Positive != o.PolarityPositive)
            {
                slip = true;
            }

            if (slip)
            {
                Count(Name(o.Sys) + " phase breaks");
                t.SlipPending = true;
                t.HasPolarity = false;
            }

            if (o.PolarityKnown)
            {
                t.HasPolarity = true;
                t.Positive = o.PolarityPositive;
            }

            // with unknown polarity the phase may be half a cycle off
            if (!t.HasPolarity)
            {
                Count(Name(o.Sys) + " phase left out: polarity");
                return m;
            }

            m.AdrM = o.PhaseM + (t.Positive ? 0.0 : 0.5 * o.Wavelength);
            m.Flags |= RtkwMeas.FAdr;
            if (t.SlipPending)
            {
                m.Lli = RtkwMeas.LliSlip;
                t.SlipPending = false;
            }

            Count(Name(o.Sys) + " phase");
            return m;
        }

        /// <summary>
        /// Finds satellites whose phase does not continue smoothly. The phase rate of a satellite changes
        /// slowly and the receiver clock is common to all, so for a phone at rest a jump of half a cycle
        /// stands out. When many satellites disagree the phone is moving and only Doppler is used.
        /// </summary>
        HashSet<int> FindSlips()
        {
            var slips = new HashSet<int>();
            var stepped = new List<int>();
            var second = new List<double>();
            var doppler = new List<double>();
            foreach (KeyValuePair<int, Observation> p in _now)
            {
                Observation o = p.Value;
                if (!o.HasPhase)
                {
                    continue;
                }

                bool known = _tracks.TryGetValue(p.Key, out Track t);
                double dt = known ? (uint)(_count - t.Count) * 1e-3 : 0;
                if (!known || dt <= 0 || dt > MaxGapS)
                {
                    _tracks[p.Key] = new Track { Count = _count, PhaseM = o.PhaseM, SpeedMps = o.SpeedMps, SlipCounter = o.SlipCounter };
                    slips.Add(p.Key);
                    continue;
                }

                t.Dt = dt;
                t.Step = (o.PhaseM - t.PhaseM) / dt;
                t.DopplerMisfit = o.PhaseM - t.PhaseM - (o.SpeedMps + t.SpeedMps) / 2 * dt;
                doppler.Add(t.DopplerMisfit);
                stepped.Add(p.Key);
                if (t.HasRate)
                {
                    t.Second = (t.Step - t.Rate - t.Accel * dt) * dt;
                    if (t.AccelN >= 3)
                    {
                        second.Add(t.Second);
                    }
                }
            }

            double dopplerMiddle = Median(doppler);
            double secondMiddle = Median(second);
            bool still = second.Count >= MinSatsForSlipTest;
            if (still)
            {
                int far = 0;
                foreach (int key in stepped)
                {
                    Track t = _tracks[key];
                    Observation o = _now[key];
                    if (t.AccelN >= 3 && o.SlipCounter == t.SlipCounter && Math.Abs(t.Second - secondMiddle) > SlipLimit * o.Wavelength)
                    {
                        far++;
                    }
                }

                if (far * 3 > second.Count)
                {
                    still = false;
                    Count("epochs in motion");
                }
            }

            foreach (int key in stepped)
            {
                Track t = _tracks[key];
                Observation o = _now[key];
                bool counter = o.SlipCounter != t.SlipCounter;
                double misfit = Math.Abs(t.Second - secondMiddle) / o.Wavelength;
                bool slip;
                if (still && t.HasRate && t.AccelN >= 3)
                {
                    slip = misfit > (counter ? SlipLimitCounter : SlipLimit) || counter && o.Cn0 < WeakCn0;
                }
                else
                {
                    slip = counter || Math.Abs(t.DopplerMisfit - dopplerMiddle) > SlipLimitDoppler * o.Wavelength;
                }

                if (slip)
                {
                    slips.Add(key);
                    t.SlipsInRow++;
                    if (t.SlipsInRow >= 3)
                    {
                        // more likely a wrong prediction than a new slip every second: learn it again
                        t.SlipsInRow = 0;
                        t.HasRate = false;
                        t.Accel = 0;
                        t.AccelN = 0;
                    }
                    else if (still && t.HasRate)
                    {
                        // the rate itself is not affected: predict it, so the next epoch can be tested too
                        t.Rate += t.Accel * t.Dt + secondMiddle / t.Dt;
                    }
                    else
                    {
                        t.HasRate = false;
                    }
                }
                else
                {
                    t.SlipsInRow = 0;
                    if (t.HasRate && second.Count >= MinSatsForSlipTest - 1)
                    {
                        t.AccelN++;
                        t.Accel += (t.Second - secondMiddle) / (t.Dt * t.Dt) / Math.Min(t.AccelN, 15);
                    }
                    else if (t.HasRate)
                    {
                        // start-up: no satellite has a reference yet, the common part cancels later
                        t.AccelN++;
                        t.Accel += t.Second / (t.Dt * t.Dt) / Math.Min(t.AccelN, 15);
                    }

                    t.Rate = t.Step;
                    t.HasRate = true;
                }

                t.Count = _count;
                t.PhaseM = o.PhaseM;
                t.SpeedMps = o.SpeedMps;
                t.SlipCounter = o.SlipCounter;
            }

            return slips;
        }

        static double Median(List<double> v)
        {
            if (v.Count == 0)
            {
                return 0;
            }

            v.Sort();
            int k = v.Count / 2;
            return v.Count % 2 == 1 ? v[k] : (v[k - 1] + v[k]) / 2;
        }

        static string Name(int sys)
        {
            switch (sys)
            {
                case RtkwMeas.SysGps:
                    return "GPS";
                case RtkwMeas.SysGlo:
                    return "GLONASS";
                case RtkwMeas.SysGal:
                    return "Galileo";
                default:
                    return "BeiDou";
            }
        }

        void Count(string key)
        {
            lock (_statsGate)
            {
                _stats.TryGetValue(key, out long v);
                _stats[key] = v + 1;
            }
        }

        public string DiagText()
        {
            var sb = new StringBuilder();
            lock (_statsGate)
            {
                foreach (KeyValuePair<string, long> p in _stats)
                {
                    sb.AppendLine($"{p.Key} = {p.Value}");
                }
            }

            return sb.ToString();
        }

        static ushort U16(ReadOnlySpan<byte> b, int i) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(i));
        static short I16(ReadOnlySpan<byte> b, int i) => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(b.Slice(i));
        static uint U32(ReadOnlySpan<byte> b, int i) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(i));
        static int I32(ReadOnlySpan<byte> b, int i) => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(b.Slice(i));
        static float F32(ReadOnlySpan<byte> b, int i) => System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(b.Slice(i));
    }
}
