namespace RTCMLogger
{
    using System;
    using System.Collections.Generic;

    // ---- platform independent input model (filled from Android classes by AndroidGnssAdapter) ----

    public enum GnssConstellation
    {
        Unknown = 0,
        Gps = 1,
        Sbas = 2,
        Glonass = 3,
        Qzss = 4,
        Beidou = 5,
        Galileo = 6,
        Irnss = 7
    }

    public sealed class RawClock
    {
        public long TimeNanos;
        public bool HasFullBias; public long FullBiasNanos;
        public bool HasBias; public double BiasNanos;
        public bool HasLeapSecond; public int LeapSecond;
    }

    public sealed class RawMeasurement
    {
        public int Svid;
        public GnssConstellation Constellation;
        public double TimeOffsetNanos;
        public int State;                          // GnssMeasurementState bit mask
        public long ReceivedSvTimeNanos;
        public double ReceivedSvTimeUncertaintyNanos;
        public double Cn0DbHz;
        public double PseudorangeRateMps;
        public int AdrState;                       // GnssAccumulatedDeltaRangeState bit mask
        public double AdrMeters;
        public double AdrUncertaintyMeters;
        public bool HasCarrierFrequency; public double CarrierFrequencyHz;
        public string CodeType;                    // API 29+, may be null ("C","Q","I","X",...)
    }

    public readonly struct EpochData
    {
        public readonly int Week; public readonly long TowMs; public readonly double DtSeconds; public readonly RtkwMeas[] Meas;
        public EpochData(int week, long towMs, double dt, RtkwMeas[] meas)
        {
            Week = week;
            TowMs = towMs;
            DtSeconds = dt;
            Meas = meas;
        }
    }

    public sealed class ConverterOptions
    {
        public double MaxSvTimeUncertaintyNs = 500;   // drop code measurements worse than this
        public double MaxAdrUncertaintyM = 0.15;      // drop phase worse than this (0 = no check)
        public double MinCn0DbHz = 15;
        public int DefaultLeapSeconds = 18;           // GPST-UTC, used if the clock does not report it
        /// <summary>Android ADR sign vs RTKLIB (phase increases with range). VERIFY on your device:
        /// P - ADR must stay (nearly) constant in time; if it drifts linearly set -1.</summary>
        public double AdrSign = 1.0;
        public bool UseGps = true, UseGlonass = true, UseGalileo = true, UseQzss = true, UseBeidou = true;
    }

    /// <summary>GnssClock + GnssMeasurement[] -> RTKLIB-style observations at a common GPST epoch.</summary>
    public sealed class GnssRawConverter
    {
        // GnssMeasurementState bits
        const int ST_CODE_LOCK = 1, ST_TOW_DECODED = 8, ST_GLO_TOD_DECODED = 128, ST_GAL_E1BC_CODE_LOCK = 1024,
                  ST_TOW_KNOWN = 16384, ST_GLO_TOD_KNOWN = 32768;
        // GnssAccumulatedDeltaRangeState bits
        const int ADR_VALID = 1, ADR_RESET = 2, ADR_CYCLE_SLIP = 4, ADR_HALF_RESOLVED = 8, ADR_HALF_REPORTED = 16;

        const long NS_SEC = 1_000_000_000L, NS_WEEK = 604_800L * NS_SEC, NS_DAY = 86_400L * NS_SEC;
        const long BDT_OFFSET_NS = 14L * NS_SEC;      // GPST - BDT
        const long GLO_UTC_OFFSET_NS = 3L * 3600 * NS_SEC;

        readonly ConverterOptions _o;
        readonly Dictionary<string, long> _stats = new Dictionary<string, long>();
        readonly Dictionary<string, double> _max = new Dictionary<string, double>();
        readonly Dictionary<string, string> _samples = new Dictionary<string, string>();

        public GnssRawConverter(ConverterOptions options = null)
        {
            _o = options ?? new ConverterOptions();
        }

        void Count(string key)
        {
            lock (_stats)
            {
                _stats.TryGetValue(key, out long v);
                _stats[key] = v + 1;
            }
        }

        void Max(string key, double value)
        {
            lock (_stats)
            {
                if (!_max.TryGetValue(key, out double v) || value > v)
                {
                    _max[key] = value;
                }
            }
        }

        bool Reject(string label, string why)
        {
            Count(label + " rej:" + why);

            return false;
        }

        static string Label(RawMeasurement m)
        {
            char c;
            switch (m.Constellation)
            {
                case GnssConstellation.Gps:
                    c = 'G';
                    break;
                case GnssConstellation.Glonass:
                    c = 'R';
                    break;
                case GnssConstellation.Galileo:
                    c = 'E';
                    break;
                case GnssConstellation.Beidou:
                    c = 'C';
                    break;
                case GnssConstellation.Qzss:
                    c = 'J';
                    break;
                case GnssConstellation.Sbas:
                    c = 'S';
                    break;
                default:
                    c = '?';
                    break;
            }

            if (!m.HasCarrierFrequency)
            {
                return c + "-nofreq";
            }

            double f = m.CarrierFrequencyHz / 1e6;
            string band;
            if (f > 1555 && f < 1610)
            {
                band = "L1";
            }
            else if (f > 1164 && f < 1189)
            {
                band = "L5";
            }
            else if (f > 1189 && f < 1215)
            {
                band = "E5b";
            }
            else if (f > 1215 && f < 1260)
            {
                band = "L2";
            }
            else
            {
                band = ((int)f).ToString();
            }

            return c + band;
        }

        /// <summary>Counters per constellation/band: received, accepted, rejected by reason, ADR state statistics.</summary>
        public string DiagText()
        {
            var sb = new System.Text.StringBuilder();
            lock (_stats)
            {
                var keys = new List<string>(_stats.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (string k in keys)
                {
                    sb.AppendLine($"{k} = {_stats[k]}");
                }

                var sk = new List<string>(_samples.Keys);
                sk.Sort(StringComparer.Ordinal);
                foreach (string k in sk)
                {
                    sb.AppendLine($"{k} {_samples[k]}");
                }

                var mk = new List<string>(_max.Keys);
                mk.Sort(StringComparer.Ordinal);
                foreach (string k in mk)
                {
                    sb.AppendLine($"{k} = {_max[k]:G6}");
                }
            }

            return sb.ToString();
        }

        /// <summary>Returns null if the clock has no full bias (no GPS time yet).</summary>
        public EpochData? Convert(RawClock clk, IReadOnlyList<RawMeasurement> meas)
        {
            if (!clk.HasFullBias)
            {
                return null;
            }

            // GPST of the epoch (ns since 1980-01-06), integer part exact, sub-ns part separate
            long tGps = clk.TimeNanos - clk.FullBiasNanos;
            double fracNs = clk.HasBias ? -clk.BiasNanos : 0.0;
            long week = tGps / NS_WEEK;
            long towNs = tGps % NS_WEEK;
            long towMs = (towNs + 500_000L) / 1_000_000L;          // round to ms
            double dt = ((towNs - towMs * 1_000_000L) + fracNs) * 1e-9;  // true - rounded, s
            if (towMs >= 604_800_000L)
            {
                towMs -= 604_800_000L;
                week++;
            }

            int leap = clk.HasLeapSecond ? clk.LeapSecond : _o.DefaultLeapSeconds;
            var list = new List<RtkwMeas>(meas.Count);
            foreach (var m in meas)
            {
                if (TryConvert(m, towNs, fracNs, leap, out var r))
                {
                    list.Add(r);
                }
            }

            CheckBandOffsets(list);

            return new EpochData((int)week, towMs, dt, list.ToArray());
        }

        void CheckBandOffsets(List<RtkwMeas> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                RtkwMeas a = list[i];
                if (a.Band != (byte)'5')
                {
                    continue;
                }

                for (int j = 0; j < list.Count; j++)
                {
                    RtkwMeas b = list[j];
                    if (b.Sys == a.Sys && b.Prn == a.Prn && b.Band == (byte)'1')
                    {
                        double d = Math.Abs(a.PrM - b.PrM);
                        lock (_stats)
                        {
                            string sc = a.Sys == RtkwMeas.SysGps ? "G" : a.Sys == RtkwMeas.SysGal ? "E" : a.Sys == RtkwMeas.SysCmp ? "C" : "?";
                            _samples["L5-L1 " + sc + a.Prn.ToString("00")] = $"= {a.PrM - b.PrM:F1} m (prr5-prr1 {a.PrrMps - b.PrrMps:F2} m/s)";
                        }

                        Count("dPR L5-L1 pairs");
                        Max("dPR L5-L1 max abs (m)", d);
                        if (d > 250.0)
                        {
                            Count("dPR L5-L1 > 250 m (encoder drops L5 range)");
                        }

                        break;
                    }
                }
            }
        }

        bool TryConvert(RawMeasurement m, long towNs, double fracNs, int leap, out RtkwMeas r)
        {
            r = default;
            string lbl = Label(m);
            Count(lbl + " rx");
            Count(lbl + " adrstate=" + m.AdrState);
            Max(lbl + " adr unc max (m)", m.AdrUncertaintyMeters);
            if (m.Cn0DbHz < _o.MinCn0DbHz)
            {
                return Reject(lbl, "cn0");
            }

            if (m.ReceivedSvTimeUncertaintyNanos > _o.MaxSvTimeUncertaintyNs)
            {
                return Reject(lbl, "svtime-unc");
            }

            if (!MapSignal(m, out int sys, out int prn, out int fcn, out char band, out char attr))
            {
                return Reject(lbl, "map");
            }

            // ---- validity of the transmit time for this system ----
            bool codeLock = (m.State & ST_CODE_LOCK) != 0;
            bool towOk = (m.State & (ST_TOW_DECODED | ST_TOW_KNOWN)) != 0;
            long tRxSys, period;
            switch (sys)
            {
                case RtkwMeas.SysGps:
                case RtkwMeas.SysQzs:
                    if (!(codeLock && towOk))
                    {
                        return Reject(lbl, "state:" + m.State);
                    }

                    tRxSys = towNs; period = NS_WEEK; break;
                case RtkwMeas.SysGal:   // E1C 2nd-code-only (100 ms ambiguity) is rejected on purpose
                    if (!((codeLock || (m.State & ST_GAL_E1BC_CODE_LOCK) != 0) && towOk))
                    {
                        return Reject(lbl, "state:" + m.State);
                    }

                    tRxSys = towNs; period = NS_WEEK; break;
                case RtkwMeas.SysCmp:
                    if (!(codeLock && towOk))
                    {
                        return Reject(lbl, "state:" + m.State);
                    }

                    tRxSys = ((towNs - BDT_OFFSET_NS) % NS_WEEK + NS_WEEK) % NS_WEEK; period = NS_WEEK; break;
                case RtkwMeas.SysGlo:
                    if (!(codeLock && (m.State & (ST_GLO_TOD_DECODED | ST_GLO_TOD_KNOWN)) != 0))
                    {
                        return Reject(lbl, "state:" + m.State);
                    }

                    tRxSys = (((towNs - leap * NS_SEC + GLO_UTC_OFFSET_NS) % NS_DAY) + NS_DAY) % NS_DAY; period = NS_DAY; break;
                default: return Reject(lbl, "state:" + m.State);
            }

            // ---- pseudorange: (tRx - tTx) in the system's own time scale ----
            double offNs = m.TimeOffsetNanos;
            long d = tRxSys - m.ReceivedSvTimeNanos;                      // exact integer part
            d -= (long)Math.Round((double)d / period) * period;          // wrap to nearest period
            double dtNs = d + fracNs + offNs;
            if (dtNs < 0 || dtNs > 300e6) // 0..300 ms is physical
            {
                return Reject(lbl, "range");
            }

            double pr = dtNs * 1e-9 * Cn.C;

            // bring the measurement from its own time (TimeNanos+offset) to the common epoch using the Doppler
            double offS = offNs * 1e-9;
            double prr = m.PseudorangeRateMps;
            bool prrOk = !double.IsNaN(prr) && Math.Abs(prr) < 1e5;
            if (prrOk)
            {
                pr -= prr * offS;
            }

            Count(lbl + " ok");
            int flags = RtkwMeas.FPr;
            double adr = 0; byte lli = 0;
            if ((m.AdrState & ADR_VALID) != 0 && m.AdrMeters != 0 && prrOk &&
                (_o.MaxAdrUncertaintyM <= 0 || m.AdrUncertaintyMeters <= 0 || m.AdrUncertaintyMeters <= _o.MaxAdrUncertaintyM))
            {
                adr = _o.AdrSign * m.AdrMeters - prr * offS;   // RTKLIB convention: ADR rate == pseudorange rate
                flags |= RtkwMeas.FAdr;
                Count(lbl + " adr-ok");
                if ((m.AdrState & (ADR_RESET | ADR_CYCLE_SLIP)) != 0)
                {
                    lli |= RtkwMeas.LliSlip;
                }

                if ((m.AdrState & ADR_HALF_REPORTED) != 0 && (m.AdrState & ADR_HALF_RESOLVED) == 0)
                {
                    lli |= RtkwMeas.LliHalf;
                }
            }

            if ((flags & RtkwMeas.FAdr) == 0)
            {
                Count(lbl + " adr-dropped(valid=" + ((m.AdrState & ADR_VALID) != 0 ? 1 : 0) + " zero=" + (m.AdrMeters == 0 ? 1 : 0) + " unc>lim=" + (m.AdrUncertaintyMeters > _o.MaxAdrUncertaintyM ? 1 : 0) + ")");
            }

            if (prrOk)
            {
                flags |= RtkwMeas.FPrr;
            }

            r = new RtkwMeas
            {
                Sys = sys, Prn = prn, Fcn = fcn, Flags = flags, Band = (byte)band, Attr = (byte)attr, Lli = lli,
                PrM = pr, AdrM = adr, PrrMps = prrOk ? prr : 0, Cn0 = m.Cn0DbHz
            };

            return true;
        }

        // ---- constellation / carrier frequency / CodeType -> RINEX-style code + PRN ----
        bool MapSignal(RawMeasurement m, out int sys, out int prn, out int fcn, out char band, out char attr)
        {
            sys = prn = fcn = 0; band = attr = '\0';
            double f = m.HasCarrierFrequency ? m.CarrierFrequencyHz / 1e6 : 0;
            char ct = !string.IsNullOrEmpty(m.CodeType) ? char.ToUpperInvariant(m.CodeType[0]) : '\0';
            bool Near(double x, double tol = 3.0) => Math.Abs(f - x) < tol;

            switch (m.Constellation)
            {
                case GnssConstellation.Gps:
                    if (!_o.UseGps || m.Svid < 1 || m.Svid > 32)
                    {
                        return false;
                    }

                    sys = RtkwMeas.SysGps; prn = m.Svid;
                    if (f == 0 || Near(1575.42))
                    {
                        band = '1';
                        attr = Pick(ct, "CPWSLX", 'C');
                    }
                    else if (Near(1227.60))
                    {
                        band = '2';
                        attr = Pick(ct, "CPWSLX", 'C');
                    }
                    else if (Near(1176.45))
                    {
                        band = '5';
                        attr = Pick(ct, "IQX", 'Q');
                    }
                    else
                    {
                        return false;
                    }

                    return true;

                case GnssConstellation.Qzss:
                    if (!_o.UseQzss || m.Svid < 193 || m.Svid > 202)
                    {
                        return false;
                    }

                    sys = RtkwMeas.SysQzs; prn = m.Svid;
                    if (f == 0 || Near(1575.42))
                    {
                        band = '1';
                        attr = Pick(ct, "CSLX", 'C');
                    }
                    else if (Near(1176.45))
                    {
                        band = '5';
                        attr = Pick(ct, "IQX", 'Q');
                    }
                    else
                    {
                        return false;
                    }

                    return true;

                case GnssConstellation.Galileo:
                    if (!_o.UseGalileo || m.Svid < 1 || m.Svid > 36)
                    {
                        return false;
                    }

                    sys = RtkwMeas.SysGal; prn = m.Svid;
                    if (f == 0 || Near(1575.42))
                    {
                        band = '1';
                        attr = Pick(ct, "CABXZ", 'C');
                    }
                    else if (Near(1176.45))
                    {
                        band = '5';
                        attr = Pick(ct, "IQX", 'Q');
                    }
                    else if (Near(1207.14))
                    {
                        band = '7';
                        attr = Pick(ct, "IQX", 'Q');
                    }
                    else
                    {
                        return false;
                    }

                    return true;

                case GnssConstellation.Beidou:
                    // b34 MSM tables know only B1I/B2I (B2a is dropped natively); RTKLIB-EX also encodes B2a ('5P').
                    // B1C (1575.42) is never emitted: in EX it maps to frequency slot 4 (> NFREQ=3)
                    if (!_o.UseBeidou || m.Svid < 1 || m.Svid > 63)
                    {
                        return false;
                    }

                    sys = RtkwMeas.SysCmp; prn = m.Svid;
                    if (Near(1561.098))
                    {
                        band = '1';
                        attr = 'I';
                    }
                    else if (Near(1207.14))
                    {
                        band = '7';
                        attr = 'I';
                    }
                    else if (Near(1176.45))
                    {
                        band = '5';
                        attr = Pick(ct, "DPX", 'P');
                    }
                    else
                    {
                        return false;
                    }

                    return true;

                case GnssConstellation.Glonass:
                    if (!_o.UseGlonass || m.Svid < 1 || m.Svid > 24 || f == 0)
                    {
                        return false;
                    }

                    sys = RtkwMeas.SysGlo; prn = m.Svid;
                    if (f > 1590 && f < 1615)
                    {
                        band = '1';
                        attr = 'C';
                        fcn = (int)Math.Round((m.CarrierFrequencyHz - 1602e6) / 562500.0);
                    }
                    else if (f > 1235 && f < 1255)
                    {
                        band = '2';
                        attr = 'C';
                        fcn = (int)Math.Round((m.CarrierFrequencyHz - 1246e6) / 437500.0);
                    }
                    else
                    {
                        return false;
                    }

                    return fcn >= -7 && fcn <= 6;
            }

            return false;
        }

        static char Pick(char ct, string allowed, char fallback) => ct != '\0' && allowed.IndexOf(ct) >= 0 ? ct : fallback;

        static class Cn
        {
            public const double C = 299792458.0;
        }
    }
}
