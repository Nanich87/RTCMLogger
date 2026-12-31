namespace RTCMLogger
{
    using Android;
    using Android.Content;
    using Android.Content.PM;
    using Android.Graphics.Drawables;
    using Android.Locations;
    using Android.OS;
    using Android.Runtime;
    using Android.Views;
    using Android.Widget;

    [Activity(MainLauncher = true, Theme = "@style/AppTheme", LaunchMode = LaunchMode.SingleTop, WindowSoftInputMode = SoftInput.AdjustResize,
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
    public class MainActivity : Activity, ILocationListener
    {
        const int ReqLocation = 1;

        // free public caster of the Centipede RTK network; its login is public
        const string DefaultEphHost = "caster.centipede.fr";
        const string DefaultEphPort = "2101";
        const string DefaultEphMount = "AGROEKIP";
        const string DefaultEphLogin = "centipede";
        const int TcpPort = 5000;

        TextView _state;
        TextView _fix;
        TextView _errors;
        TextView _valSats, _valRatio, _valAge, _valEpochs, _valSignals, _valClients;
        TextView _position;
        TextView _stream;
        TextView _diag;
        Button _toggle;
        Handler _ui;
        LocationManager _lm;
        AndroidGnssAdapter _adapter;
        DiagGnssSource _diagSource;      // null when the measurements come from the Android API
        bool _hasPhoneFix;
        RtcmStreamServer _server;
        RtkEngine _rtk;
        CompoundButton _chkRtk;
        CompoundButton _chkDgnss;
        CompoundButton _chkMock;
        CompoundButton _chkMockRtk;
        CompoundButton _chkDiagSource;
        CompoundButton _chkStatic;
        MockLocationPublisher _mock;
        EditText _edHost;
        EditText _edPort;
        EditText _edMount;
        EditText _edEph;
        CompoundButton _chkEphServer;
        EditText _edEphHost;
        EditText _edEphPort;
        EditText _edEphUser;
        EditText _edEphPass;
        EditText _edUser;
        EditText _edPass;
        string _rtkError;
        int _tickCount;
        string _conf;
        string _path;
        long _bytes;
        string _lastFix = "-";
        bool _running;
        bool _waiting;
        string _error;

        protected override void OnCreate(Bundle savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            SetContentView(Resource.Layout.activity_main);
            Window.AddFlags(WindowManagerFlags.KeepScreenOn);

            _state = FindViewById<TextView>(Resource.Id.txtState);
            _fix = FindViewById<TextView>(Resource.Id.txtFix);
            _errors = FindViewById<TextView>(Resource.Id.txtErrors);
            _valSats = FindViewById<TextView>(Resource.Id.valSats);
            _valRatio = FindViewById<TextView>(Resource.Id.valRatio);
            _valAge = FindViewById<TextView>(Resource.Id.valAge);
            _valEpochs = FindViewById<TextView>(Resource.Id.valEpochs);
            _valSignals = FindViewById<TextView>(Resource.Id.valSignals);
            _valClients = FindViewById<TextView>(Resource.Id.valClients);
            _position = FindViewById<TextView>(Resource.Id.txtPosition);
            _stream = FindViewById<TextView>(Resource.Id.txtStream);
            _diag = FindViewById<TextView>(Resource.Id.txtDiag);
            _toggle = FindViewById<Button>(Resource.Id.btnToggle);
            _chkRtk = FindViewById<CompoundButton>(Resource.Id.chkRtk);
            _chkDgnss = FindViewById<CompoundButton>(Resource.Id.chkDgnss);
            _chkMock = FindViewById<CompoundButton>(Resource.Id.chkMock);
            _chkMockRtk = FindViewById<CompoundButton>(Resource.Id.chkMockRtk);
            _chkDiagSource = FindViewById<CompoundButton>(Resource.Id.chkDiagSource);
            _chkStatic = FindViewById<CompoundButton>(Resource.Id.chkStatic);
            SetupCollapsible(Resource.Id.hdrDiag, _diag);
            SetupCollapsible(Resource.Id.hdrHelp, FindViewById<TextView>(Resource.Id.txtHelp));
            _edHost = FindViewById<EditText>(Resource.Id.edHost);
            _edPort = FindViewById<EditText>(Resource.Id.edPort);
            _edMount = FindViewById<EditText>(Resource.Id.edMount);
            _edEph = FindViewById<EditText>(Resource.Id.edEph);
            _edUser = FindViewById<EditText>(Resource.Id.edUser);
            _edPass = FindViewById<EditText>(Resource.Id.edPass);
            _chkEphServer = FindViewById<CompoundButton>(Resource.Id.chkEphServer);
            _edEphHost = FindViewById<EditText>(Resource.Id.edEphHost);
            _edEphPort = FindViewById<EditText>(Resource.Id.edEphPort);
            _edEphUser = FindViewById<EditText>(Resource.Id.edEphUser);
            _edEphPass = FindViewById<EditText>(Resource.Id.edEphPass);
            MockLocationPublisher.RemoveLeftover((LocationManager)GetSystemService(LocationService));
            LoadPrefs();
            ApplyEphServer(_chkEphServer.Checked);
            _chkEphServer.CheckedChange += (s, e) => ApplyEphServer(e.IsChecked);
            _ui = new Handler(Looper.MainLooper);
            _toggle.Click += (s, e) =>
            {
                if (_running)
                {
                    Stop();
                }
                else
                {
                    Start();
                }
            };

            Render();
        }

        void LoadPrefs()
        {
            ISharedPreferences p = GetSharedPreferences("rtk", FileCreationMode.Private);
            _chkRtk.Checked = p.GetBoolean("enabled", false);
            _chkDgnss.Checked = p.GetBoolean("dgnss", true);
            _chkMock.Checked = p.GetBoolean("mock", false);
            _chkMockRtk.Checked = p.GetBoolean("mockRtk", false);
            _chkDiagSource.Checked = p.GetBoolean("diagSource", false);
            _chkStatic.Checked = p.GetBoolean("static", false);
            _edHost.Text = p.GetString("host", string.Empty);
            _edPort.Text = p.GetString("port", "2101");
            _edMount.Text = p.GetString("mount", string.Empty);
            _edEph.Text = p.GetString("eph", string.Empty);
            _edUser.Text = p.GetString("user", string.Empty);
            _edPass.Text = p.GetString("pass", string.Empty);
            _chkEphServer.Checked = p.GetBoolean("ephServer", true);
            _edEphHost.Text = p.GetString("ephHost", string.Empty);
            _edEphPort.Text = p.GetString("ephPort", "2101");
            _edEphUser.Text = p.GetString("ephUser", string.Empty);
            _edEphPass.Text = p.GetString("ephPass", string.Empty);
        }

        void ApplyEphServer(bool show)
        {
            if (show && string.IsNullOrWhiteSpace(_edEphHost.Text))
            {
                _edEphHost.Text = DefaultEphHost;
                _edEphPort.Text = DefaultEphPort;
                _edEph.Text = DefaultEphMount;
                _edEphUser.Text = DefaultEphLogin;
                _edEphPass.Text = DefaultEphLogin;
            }
            else if (!show && _edEph.Text == DefaultEphMount)
            {
                // the field now means a mountpoint on the base caster, which has no such stream
                _edEph.Text = string.Empty;
            }
            else if (show && string.IsNullOrWhiteSpace(_edEph.Text) && _edEphHost.Text == DefaultEphHost)
            {
                _edEph.Text = DefaultEphMount;
            }

            ViewStates v = show ? ViewStates.Visible : ViewStates.Gone;
            FindViewById<View>(Resource.Id.grpEphHost).Visibility = v;
            FindViewById<View>(Resource.Id.grpEphLogin).Visibility = v;
            _edEph.Hint = show ? "MOUNT" : "optional, same caster";
        }

        void SavePrefs()
        {
            ISharedPreferencesEditor e = GetSharedPreferences("rtk", FileCreationMode.Private).Edit();
            e.PutBoolean("enabled", _chkRtk.Checked);
            e.PutBoolean("dgnss", _chkDgnss.Checked);
            e.PutBoolean("mock", _chkMock.Checked);
            e.PutBoolean("mockRtk", _chkMockRtk.Checked);
            e.PutBoolean("diagSource", _chkDiagSource.Checked);
            e.PutBoolean("static", _chkStatic.Checked);
            e.PutString("host", _edHost.Text);
            e.PutString("port", _edPort.Text);
            e.PutString("mount", _edMount.Text);
            e.PutString("eph", _edEph.Text);
            e.PutString("user", _edUser.Text);
            e.PutString("pass", _edPass.Text);
            e.PutBoolean("ephServer", _chkEphServer.Checked);
            e.PutString("ephHost", _edEphHost.Text);
            e.PutString("ephPort", _edEphPort.Text);
            e.PutString("ephUser", _edEphUser.Text);
            e.PutString("ephPass", _edEphPass.Text);
            e.Apply();
        }

        /// <summary>Ephemeris stream path, or null when no ephemeris stream is configured.</summary>
        string BuildEphPath()
        {
            if (_chkEphServer.Checked)
            {
                // own login only: the base credentials must not be sent to another server
                return BuildNtripPath("Ephemeris server", _edEphHost, _edEphPort, _edEph, _edEphUser, _edEphPass);
            }

            return string.IsNullOrWhiteSpace(_edEph.Text) ? null : BuildNtripPath("NTRIP", _edHost, _edPort, _edEph, _edUser, _edPass);
        }

        static string BuildNtripPath(string name, EditText edHost, EditText edPort, EditText edMount, EditText edUser, EditText edPass)
        {
            string host = (edHost.Text ?? string.Empty).Trim();
            string port = (edPort.Text ?? string.Empty).Trim();
            string mount = (edMount.Text ?? string.Empty).Trim().TrimStart('/');
            string user = (edUser.Text ?? string.Empty).Trim();
            string pass = edPass.Text ?? string.Empty;

            if (host.Length == 0 || mount.Length == 0)
            {
                throw new InvalidOperationException(name + " host and mountpoint are required");
            }

            if (port.Length == 0)
            {
                port = "2101";
            }

            // RTKLIB path syntax: user:password@host:port/mountpoint  (do not use '@' or ':' in user/password)
            return $"{user}:{pass}@{host}:{port}/{mount}";
        }

        void StartRtk(string dir)
        {
            _rtkError = null;
            _conf = null;

            if (!_chkRtk.Checked)
            {
                return;
            }

            try
            {
                SavePrefs();
                string conf = Path.Combine(dir, "rtk.conf");
                if (File.Exists(conf))
                {
                    _conf = conf;
                }
                else if (_chkDiagSource.Checked || _chkStatic.Checked)
                {
                    _conf = Path.Combine(FilesDir.AbsolutePath, "rtk_auto.conf");
                    File.WriteAllText(_conf, RtkConfig.Build(_chkDiagSource.Checked, _chkStatic.Checked, _chkDgnss.Checked));
                }

                _rtk = new RtkEngine();
                string basePath = BuildNtripPath("NTRIP", _edHost, _edPort, _edMount, _edUser, _edPass);
                _rtk.Start(_conf, TcpPort, basePath, BuildEphPath(), _chkDgnss.Checked);
            }
            catch (Exception ex)
            {
                _rtkError = ex.GetType().Name + ": " + ex.Message;

                try
                {
                    _rtk?.Dispose();
                }
                catch
                {
                }

                _rtk = null;
            }
        }

        void Start()
        {
            if (CheckSelfPermission(Manifest.Permission.AccessFineLocation) != Permission.Granted)
            {
                // Android 12+ ignores a request for FINE alone: both must be requested together
                _error = null;
                _waiting = true;
                Render();
                var wanted = new List<string> { Manifest.Permission.AccessFineLocation, Manifest.Permission.AccessCoarseLocation };
                if (OperatingSystem.IsAndroidVersionAtLeast(33))
                {
                    // only shows the "running" notification; the session works without it
                    wanted.Add(Manifest.Permission.PostNotifications);
                }

                RequestPermissions(wanted.ToArray(), ReqLocation);
                return;
            }

            try
            {
                string dir = GetExternalFilesDir(null)?.AbsolutePath ?? FilesDir.AbsolutePath;
                _path = Path.Combine(dir, $"rover_{DateTime.Now:yyyyMMdd_HHmmss}.rtcm3");
                _bytes = 0; _error = null;

                _server = new RtcmStreamServer(TcpPort, _path);
                StartRtk(dir);
                _mock = _chkMock.Checked ? new MockLocationPublisher((LocationManager)GetSystemService(LocationService), _chkMockRtk.Checked) : null;
                _hasPhoneFix = false;
                SavePrefs();
                SessionService.Start(this);
                _adapter = new AndroidGnssAdapter();
                RtcmStreamServer server = _server;
                Action<byte[]> send = data =>
                {
                    Interlocked.Add(ref _bytes, data.Length);
                    server.Send(data);
                };

                if (_chkDiagSource.Checked)
                {
                    // the Android request below still runs: it keeps the receiver in full tracking
                    _diagSource = new DiagGnssSource(this);
                    _diagSource.RtcmReady += send;
                    _diagSource.Start();
                }
                else
                {
                    _adapter.RtcmReady += send;
                }

                _lm = (LocationManager)GetSystemService(LocationService);
                // keep the GNSS engine running (like Google's GnssLogger) and show the phone's own fix for comparison
                _lm.RequestLocationUpdates(LocationManager.GpsProvider, 1000, 0, this);
                AndroidGnssAdapter.Register(_lm, _adapter);

                _running = true;
                _ui.PostDelayed(Tick, 1000);
            }
            catch (Exception ex)
            {
                _error = ex.GetType().Name + ": " + ex.Message;
                Stop();
            }

            Render();
        }

        void Stop()
        {
            SaveDiag();

            try
            {
                _mock?.Stop();
            }
            catch
            {
            }

            _mock = null;

            try
            {
                _rtk?.Dispose();
            }
            catch
            {
            }

            _rtk = null;

            try
            {
                if (_adapter != null)
                {
                    _lm?.UnregisterGnssMeasurementsCallback(_adapter);
                }
            }
            catch
            {
            }

            try
            {
                _lm?.RemoveUpdates(this);
            }
            catch
            {
            }

            try
            {
                _adapter?.Dispose();
            }
            catch
            {
            }

            try
            {
                _diagSource?.Dispose();
            }
            catch
            {
            }

            _diagSource = null;

            try
            {
                SessionService.Stop(this);
            }
            catch
            {
            }

            try
            {
                _server?.Dispose();
            }
            catch
            {
            }

            _adapter = null; _server = null;
            _running = false;
            Render();
        }

        void Tick()
        {
            if (!_running)
            {
                return;
            }

            if (_mock != null && _rtk != null && _rtk.TryGetSolution(out RtkwSolution ms))
            {
                // a VRS caster needs the phone's own position before it can send anything
                _mock.Update(ms, _hasPhoneFix);
            }

            Render();
            _tickCount++;
            if (_tickCount % 10 == 0)
            {
                SaveDiag();
            }

            _ui.PostDelayed(Tick, 1000);
        }

        string SourceMode => _diagSource != null ? _diagSource.Status + "; Android: " + _adapter.RegisterMode : _adapter.RegisterMode;

        string SourceDiag => _diagSource != null ? _diagSource.Diag : _adapter.Diag;

        void SaveDiag()
        {
            try
            {
                if (_adapter != null && _path != null)
                {
                    File.WriteAllText(_path + ".diag.txt", "mode: " + SourceMode + "\n" + SourceDiag);
                }
            }
            catch
            {
            }
        }

        void SetupCollapsible(int headerId, View body)
        {
            TextView header = FindViewById<TextView>(headerId);
            string title = header.Text.Substring(1).TrimStart();
            header.Click += (s, e) =>
            {
                bool show = body.Visibility != ViewStates.Visible;
                body.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
                header.Text = (show ? "▾  " : "▸  ") + title;
                Render();
            };
        }

        static string FormatBytes(long b)
        {
            if (b < 1024)
            {
                return b + " B";
            }

            if (b < 1024 * 1024)
            {
                return (b / 1024.0).ToString("F1") + " KB";
            }

            return (b / (1024.0 * 1024.0)).ToString("F2") + " MB";
        }

        int FixColor(int stat)
        {
            int id;
            switch (stat)
            {
                case 1: id = Resource.Color.fix_fix; break;
                case 2: id = Resource.Color.fix_float; break;
                case 3:
                case 4: id = Resource.Color.fix_dgps; break;
                case 5:
                case 6: id = Resource.Color.fix_single; break;
                default: id = Resource.Color.fix_none; break;
            }

            return GetColor(id);
        }

        void SetBadge(string text, int color)
        {
            _fix.Text = text;
            (_fix.Background.Mutate() as GradientDrawable)?.SetColor(color);
        }

        void Render()
        {
            // header + primary button
            _state.Text = _running ? "Running" : (_waiting ? "Waiting for location permission…" : "Stopped");
            _toggle.Text = _running ? "Stop" : "Start";
            (_toggle.Background.Mutate() as RippleDrawable)?.GetDrawable(0)?.Mutate().SetTint(GetColor(_running ? Resource.Color.stop : Resource.Color.start));

            // settings can't change while a session runs
            foreach (View v in new View[] { _edHost, _edPort, _edMount, _edEph, _edUser, _edPass, _chkEphServer, _edEphHost, _edEphPort, _edEphUser, _edEphPass, _chkRtk, _chkDgnss, _chkMock, _chkMockRtk, _chkDiagSource, _chkStatic })
            {
                v.Enabled = !_running;
                v.Alpha = _running ? 0.55f : 1f;
            }

            // errors
            var err = new System.Text.StringBuilder();
            if (_error != null)
            {
                err.AppendLine(_error);
            }

            if (_rtkError != null)
            {
                err.AppendLine("RTK: " + _rtkError);
            }

            if (_adapter?.LastError != null)
            {
                err.AppendLine("GNSS: " + _adapter.LastError);
            }

            if (_diagSource?.LastError != null)
            {
                err.AppendLine("DIAG: " + _diagSource.LastError);
            }

            RtkwSolution r = default;
            bool hasSol = _rtk != null && _rtk.TryGetSolution(out r);
            if (hasSol && r.BaseObs > 0 && r.NavMsgs == 0)
            {
                bool ephSet = _chkEphServer.Checked || !string.IsNullOrWhiteSpace(_edEph.Text);
                err.AppendLine(ephSet
                    ? "No ephemeris received yet (RTCM 1019/1020/1045/1046) – no solution is possible. If this persists, check the ephemeris settings."
                    : "Base mountpoint sends no ephemeris (RTCM 1019/1020/1045/1046) – no solution is possible. Set an ephemeris mountpoint or server.");
            }

            // a base sends its position every 5-30 s; without it only the phone's own solution is possible
            if (hasSol && r.BaseObs > 45 && r.NavMsgs > 0 && r.Baseline == 0 && (r.Stat == 0 || r.Stat == 5))
            {
                err.AppendLine("The base sends no position (RTCM 1005/1006) – no RTK solution is possible.");
            }

            _errors.Text = err.ToString().TrimEnd();
            _errors.Visibility = err.Length > 0 ? ViewStates.Visible : ViewStates.Gone;

            RenderPosition(hasSol, r);
            RenderStream();
            RenderDiag(hasSol, r);
        }

        void RenderPosition(bool hasSol, RtkwSolution r)
        {
            if (!hasSol)
            {
                SetBadge(_running && _rtk == null ? "RTK OFF" : "NO FIX", GetColor(Resource.Color.fix_none));
                _valSats.Text = _valRatio.Text = _valAge.Text = "-";
                _position.Text = "phone   " + _lastFix;
                return;
            }

            SetBadge(r.StatText, FixColor(r.Stat));
            _valSats.Text = r.Ns.ToString();
            _valRatio.Text = r.Ratio.ToString("F1");
            _valAge.Text = r.Age.ToString("F1");

            var sb = new System.Text.StringBuilder();
            if (r.Stat != 0)
            {
                sb.AppendLine($"lat     {r.Lat:F9}");
                sb.AppendLine($"lon     {r.Lon:F9}");
                sb.AppendLine($"height  {r.Height:F3} m");
                sb.AppendLine($"σ E/N/U {r.Sde:F3} / {r.Sdn:F3} / {r.Sdu:F3} m");
                sb.AppendLine($"base    {r.Baseline / 1000.0:F3} km");
            }
            else
            {
                sb.AppendLine("No solution yet");
            }

            sb.Append("phone   " + _lastFix);
            _position.Text = sb.ToString();
        }

        void RenderStream()
        {
            if (_adapter == null)
            {
                _valEpochs.Text = _valSignals.Text = _valClients.Text = "-";
                _stream.Text = _path != null ? "last file\n" + _path : "Press Start to begin logging";
                return;
            }

            _valEpochs.Text = (_diagSource != null ? _diagSource.EpochsSent : _adapter.EpochsSent).ToString();
            _valSignals.Text = (_diagSource != null ? _diagSource.LastSignalCount : _adapter.LastSignalCount).ToString();
            _valClients.Text = (_server?.ClientCount ?? 0).ToString();

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"logged  {FormatBytes(Interlocked.Read(ref _bytes))}");
            sb.AppendLine($"tcp     port {TcpPort}");
            sb.AppendLine($"gnss    {SourceMode}");
            if (_mock != null)
            {
                sb.AppendLine($"mock    {_mock.Status}");
            }

            sb.Append($"file    {Path.GetFileName(_path)}");
            _stream.Text = sb.ToString();
        }

        void RenderDiag(bool hasSol, RtkwSolution r)
        {
            if (_diag.Visibility != ViewStates.Visible)
            {
                return;
            }

            var sb = new System.Text.StringBuilder();
            if (hasSol)
            {
                sb.AppendLine($"rover  state {r.RovState}  {r.RovBytes} B  obs {r.RovObs}");
                sb.AppendLine($"base   state {r.BaseState}  {r.BaseBytes} B  obs {r.BaseObs}");
                sb.AppendLine($"nav    {r.NavMsgs} messages");
                sb.AppendLine($"time   week {r.Week}  tow {r.Tow:F1}");
                if (r.MsgText.Length > 0)
                {
                    sb.AppendLine("streams " + r.MsgText);
                }

                if (_conf != null)
                {
                    sb.AppendLine("conf   " + _conf);
                }

                sb.AppendLine();
            }

            if (_adapter != null)
            {
                sb.Append(SourceDiag);
            }

            if (_path != null)
            {
                sb.AppendLine();
                sb.Append(_path);
            }

            _diag.Text = sb.Length > 0 ? sb.ToString().TrimEnd() : "No data";
        }

        public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] Permission[] grantResults)
        {
            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
            _waiting = false;
            if (requestCode != ReqLocation)
            {
                return;
            }

            if (CheckSelfPermission(Manifest.Permission.AccessFineLocation) == Permission.Granted)
            {
                Start();
            }
            else if (CheckSelfPermission(Manifest.Permission.AccessCoarseLocation) == Permission.Granted)
            {
                _error = "only APPROXIMATE location was granted - choose 'Precise' (or enable it in the app's settings)";
                Render();
            }
            else
            {
                _error = "location permission denied (Settings > Apps > RTCMLogger > Permissions)";
                Render();
            }
        }

        protected override void OnDestroy()
        {
            if (_running)
            {
                Stop();
            }

            base.OnDestroy();
        }

        // ILocationListener
        public void OnLocationChanged(Location location)
        {
            if (!location.IsFromMockProvider)
            {
                _hasPhoneFix = true;
                _lastFix = $"{location.Latitude:F6}, {location.Longitude:F6}  ±{location.Accuracy:F1} m";
            }

            // the NTRIP caster (VRS / nearest base) drops clients that never report a position
            try
            {
                _rtk?.SetPosition(location.Latitude, location.Longitude, location.HasAltitude ? location.Altitude : 0.0);
            }
            catch
            {
            }
        }

        public void OnProviderDisabled(string provider)
        {
        }

        public void OnProviderEnabled(string provider)
        {
        }

        public void OnStatusChanged(string provider, [GeneratedEnum] Availability status, Bundle extras)
        {
        }
    }
}
