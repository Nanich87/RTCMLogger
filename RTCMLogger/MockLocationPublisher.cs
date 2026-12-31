namespace RTCMLogger
{
    using System;
    using Android.Locations;
    using Android.OS;

    /// <summary>
    /// Publishes the RTK/DGNSS solution as the "gps" test provider so other apps (maps) show it.
    /// The app must be selected in Developer options > "Select mock location app".
    /// The test provider replaces the real GPS provider for every app while it exists, so it is only
    /// installed while a fresh solution is available and removed again when the solution goes stale.
    /// </summary>
    public sealed class MockLocationPublisher
    {
        const string Provider = LocationManager.GpsProvider;
        const double StaleSeconds = 5.0;

        readonly LocationManager _lm;
        readonly bool _rtkOnly;
        bool _installed;
        double _lastTow = -1;
        DateTime _lastChange = DateTime.MinValue;
        double _prevLat, _prevLon;
        DateTime _prevTime = DateTime.MinValue;

        public string Status { get; private set; } = "off";

        /// <param name="rtkOnly">Publish only FLOAT and FIX, and keep the phone's own GPS away from other apps in between.</param>
        public MockLocationPublisher(LocationManager lm, bool rtkOnly = false)
        {
            _lm = lm;
            _rtkOnly = rtkOnly;
        }

        /// <summary>
        /// Android keeps a test provider when the app that made it is killed, which would leave the whole
        /// phone without GPS. Called when the app starts.
        /// </summary>
        public static void RemoveLeftover(LocationManager lm)
        {
            try
            {
                lm.RemoveTestProvider(Provider);
            }
            catch (Exception)
            {
                // not the mock location app, or nothing to remove
            }
        }

        /// <param name="mayHold">False while the session still needs the phone's own position.</param>
        public void Update(RtkwSolution s, bool mayHold = true)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                if (s.Stat != 0 && s.Tow != _lastTow)
                {
                    _lastTow = s.Tow;
                    _lastChange = now;
                }

                bool fresh = s.Stat != 0 && (now - _lastChange).TotalSeconds < StaleSeconds;
                if (_rtkOnly && !(fresh && (s.Stat == 1 || s.Stat == 2)))
                {
                    if (mayHold)
                    {
                        Install();
                    }

                    Status = "waiting for FLOAT or FIX";

                    return;
                }

                if (!fresh)
                {
                    Remove();
                    Status = "waiting for solution";

                    return;
                }

                Install();
                Publish(s, now);
                Status = $"publishing ({s.StatText})";
            }
            catch (Java.Lang.SecurityException)
            {
                Status = "NOT ALLOWED: select this app in Developer options > Select mock location app";
                _installed = false;
            }
            catch (Exception ex)
            {
                Status = "error: " + ex.GetType().Name + ": " + ex.Message;
                _installed = false;
            }
        }

        public void Stop()
        {
            Remove();
            Status = "off";
        }

        void Install()
        {
            if (_installed)
            {
                return;
            }

            try
            {
                _lm.RemoveTestProvider(Provider);
            }
            catch
            {
            }

            _lm.AddTestProvider(Provider, false, true, false, false, true, true, true, Power.Low, (Android.Hardware.SensorStatus)1);   // binding types the int accuracy as SensorStatus; 1 = Criteria.ACCURACY_FINE
            _lm.SetTestProviderEnabled(Provider, true);
            _installed = true;
        }

        void Remove()
        {
            if (!_installed)
            {
                return;
            }

            _installed = false;

            try
            {
                _lm.SetTestProviderEnabled(Provider, false);
            }
            catch
            {
            }

            try
            {
                _lm.RemoveTestProvider(Provider);
            }
            catch
            {
            }
        }

        static float HorizontalAccuracy(RtkwSolution s)
        {
            double h = Math.Sqrt(s.Sde * s.Sde + s.Sdn * s.Sdn) * 2.0;
            double floor;
            switch (s.Stat)
            {
                case 1:
                    floor = 0.05;
                    break;
                case 2:
                    floor = 0.5;
                    break;
                case 3:
                case 4:
                    floor = 1.5;
                    break;
                default:
                    floor = 5.0;
                    break;
            }

            return (float)Math.Max(h, floor);
        }

        void Publish(RtkwSolution s, DateTime now)
        {
            var loc = new Location(Provider)
            {
                Latitude = s.Lat,
                Longitude = s.Lon,
                Altitude = s.Height,
                Accuracy = HorizontalAccuracy(s),
                Time = new DateTimeOffset(now).ToUnixTimeMilliseconds(),
                ElapsedRealtimeNanos = SystemClock.ElapsedRealtimeNanos()
            };

            double dt = (now - _prevTime).TotalSeconds;
            if (_prevTime != DateTime.MinValue && dt > 0.2 && dt < 5.0)
            {
                double dLat = (s.Lat - _prevLat) * 111320.0;
                double dLon = (s.Lon - _prevLon) * 111320.0 * Math.Cos(s.Lat * Math.PI / 180.0);
                double speed = Math.Sqrt(dLat * dLat + dLon * dLon) / dt;
                loc.Speed = (float)speed;
                if (speed > 0.5)
                {
                    double bearing = Math.Atan2(dLon, dLat) * 180.0 / Math.PI;
                    loc.Bearing = (float)((bearing + 360.0) % 360.0);
                }
            }

            _prevLat = s.Lat;
            _prevLon = s.Lon;
            _prevTime = now;

            _lm.SetTestProviderLocation(Provider, loc);
        }
    }
}
