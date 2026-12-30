namespace RTCMLogger
{
    using System;
    using System.Collections.Generic;
    using Android.Content;
    using Android.Locations;
    using Android.OS;

    /// <summary>
    /// Listens to raw GNSS measurements, converts them to RTCM3 MSM7 and hands the bytes to <see cref="RtcmReady"/>.
    /// Needs ACCESS_FINE_LOCATION and API 24+. Disable "GNSS duty cycling" in developer options for full data.
    /// </summary>
    public sealed class AndroidGnssAdapter : GnssMeasurementsEvent.Callback
    {
        readonly GnssRawConverter _conv;
        readonly RtcmEncoder _enc;
        public event Action<byte[]> RtcmReady;
        public int EpochsSent { get; private set; }
        public int LastSignalCount { get; private set; }
        public string LastError { get; private set; }
        readonly object _gate = new object();
        bool _disposed;
        HandlerThread _thread;
        public string Diag => _conv.DiagText();
        public string RegisterMode { get; private set; } = "-";
        Java.Util.Concurrent.IExecutorService _executor;

        public AndroidGnssAdapter(ConverterOptions options = null, int stationId = 0)
        {
            _conv = new GnssRawConverter(options);
            _enc = new RtcmEncoder(stationId);
        }

        public static AndroidGnssAdapter Register(LocationManager lm, AndroidGnssAdapter a, Handler handler = null)
        {
            if (handler == null)   // keep encoding off the UI thread
            {
                var ht = new HandlerThread("gnss-raw");
                ht.Start();
                a._thread = ht;
                handler = new Handler(ht.Looper);
            }

            bool ok = false;

            // Android 12+: ask for full tracking, otherwise the receiver may duty-cycle (no carrier phase, few L5)
            if ((int)Build.VERSION.SdkInt >= 31)
            {
                try
                {
                    var req = new GnssMeasurementRequest.Builder().SetFullTracking(true).Build();
                    a._executor = Java.Util.Concurrent.Executors.NewSingleThreadExecutor();
                    ok = lm.RegisterGnssMeasurementsCallback(req, a._executor, a);
                    a.RegisterMode = ok ? "full tracking (API 31)" : "refused";
                }
                catch (Exception ex)
                {
                    a.RegisterMode = "full tracking failed: " + ex.GetType().Name;
                    ok = false;
                }
            }

            if (!ok)
            {
                ok = lm.RegisterGnssMeasurementsCallback(a, handler);
                a.RegisterMode = "default (duty cycling may apply)";
            }

            if (!ok)
            {
                throw new InvalidOperationException("RegisterGnssMeasurementsCallback refused (permission / unsupported)");
            }

            return a;
        }

        public override void OnGnssMeasurementsReceived(GnssMeasurementsEvent e)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                try
                {
                    Process(e);
                }
                catch (Exception ex)
                {
                    LastError = ex.GetType().Name + ": " + ex.Message;
                }
            }
        }

        void Process(GnssMeasurementsEvent e)
        {
            var c = e.Clock;
            var clk = new RawClock
            {
                TimeNanos = c.TimeNanos,
                HasFullBias = c.HasFullBiasNanos,
                FullBiasNanos = c.FullBiasNanos,
                HasBias = c.HasBiasNanos,
                BiasNanos = c.BiasNanos,
                HasLeapSecond = c.HasLeapSecond,
                LeapSecond = c.HasLeapSecond ? c.LeapSecond : 0
            };

            bool hasCode = (int)Build.VERSION.SdkInt >= 29;
            var raw = new List<RawMeasurement>();
            foreach (var m in e.Measurements)
            {
                raw.Add(new RawMeasurement
                {
                    Svid = m.Svid,
                    Constellation = (GnssConstellation)(int)m.ConstellationType,   // Android GnssType ids match
                    TimeOffsetNanos = m.TimeOffsetNanos,
                    State = (int)m.State,
                    ReceivedSvTimeNanos = m.ReceivedSvTimeNanos,
                    ReceivedSvTimeUncertaintyNanos = m.ReceivedSvTimeUncertaintyNanos,
                    Cn0DbHz = m.Cn0DbHz,
                    PseudorangeRateMps = m.PseudorangeRateMetersPerSecond,
                    AdrState = (int)m.AccumulatedDeltaRangeState,
                    AdrMeters = m.AccumulatedDeltaRangeMeters,
                    AdrUncertaintyMeters = m.AccumulatedDeltaRangeUncertaintyMeters,
                    HasCarrierFrequency = m.HasCarrierFrequencyHz,
                    CarrierFrequencyHz = m.HasCarrierFrequencyHz ? m.CarrierFrequencyHz : 0,
                    CodeType = hasCode && m.HasCodeType ? m.CodeType : null
                });
            }

            var epoch = _conv.Convert(clk, raw);
            if (epoch == null)
            {
                return;
            }

            LastSignalCount = epoch.Value.Meas.Length;
            var bytes = _enc.Encode(epoch.Value);
            if (bytes.Length == 0)
            {
                return;
            }

            EpochsSent++;
            RtcmReady?.Invoke(bytes);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_gate)
                {
                    _disposed = true;
                    _enc.Dispose();
                }

                try
                {
                    _executor?.Shutdown();
                }
                catch
                {
                }

                try
                {
                    _thread?.QuitSafely();
                }
                catch
                {
                }
            }

            base.Dispose(disposing);
        }
    }
}
