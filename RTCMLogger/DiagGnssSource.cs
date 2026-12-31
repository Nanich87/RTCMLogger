namespace RTCMLogger
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Android.Content;
    using Android.OS;

    /// <summary>
    /// Reads the measurements from the modem's diagnostic port with a small root program and converts
    /// them to RTCM3. Needs root (su), an arm64 phone and a kernel with /dev/diag.
    /// The receiver itself is kept running by the normal Android requests of the session.
    /// </summary>
    public sealed class DiagGnssSource : IDisposable
    {
        const string AssetName = "diag_reader_arm64";

        // the port has one user at a time: a new session waits for the old reader to leave
        static Task _closing = Task.CompletedTask;

        readonly DiagFramer _framer = new DiagFramer();
        readonly DiagConverter _converter = new DiagConverter();
        readonly RtcmEncoder _encoder = new RtcmEncoder();
        readonly Context _context;
        readonly object _gate = new object();
        Java.Lang.Process _process;
        Thread _thread;
        bool _stop;
        long _lastEpoch;

        public event Action<byte[]> RtcmReady;

        public int EpochsSent { get; private set; }

        public int LastSignalCount { get; private set; }

        public string LastError { get; private set; }

        public string Diag => _converter.DiagText() + "bad frames = " + _framer.BadFrames;

        public string Status
        {
            get
            {
                if (LastError != null)
                {
                    return "DIAG (root) failed";
                }

                long last = Interlocked.Read(ref _lastEpoch);
                if (last == 0)
                {
                    return "DIAG (root), waiting for data";
                }

                long silence = (SystemClock.ElapsedRealtime() - last) / 1000;
                return silence > 5 ? $"DIAG (root), no data for {silence} s" : "DIAG (root)";
            }
        }

        public DiagGnssSource(Context context)
        {
            _context = context.ApplicationContext;
            _converter.EpochReady += OnEpoch;
        }

        public void Start()
        {
            if (Build.SupportedAbis == null || !Build.SupportedAbis.Contains("arm64-v8a"))
            {
                throw new NotSupportedException("the DIAG source needs an arm64 phone");
            }

            _thread = new Thread(Run) { IsBackground = true, Name = "diag-reader" };
            _thread.Start();
        }

        string InstallReader()
        {
            string path = Path.Combine(_context.FilesDir.AbsolutePath, "diag_reader");
            string temp = path + ".new";
            using (Stream input = _context.Assets.Open(AssetName))
            using (FileStream output = File.Create(temp))
            {
                input.CopyTo(output);
            }

            File.Move(temp, path, true);
            return path;
        }

        void Run()
        {
            try
            {
                _closing.Wait(5000);
                string reader = InstallReader();
                Java.Lang.Process process;
                lock (_gate)
                {
                    if (_stop)
                    {
                        return;
                    }

                    process = new Java.Lang.ProcessBuilder("su", "-c", $"chmod 700 '{reader}' && exec '{reader}'").Start();
                    _process = process;
                }

                byte[] buffer = new byte[16384];
                int n;
                while ((n = process.InputStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    _framer.Feed(buffer.AsSpan(0, n), _converter.OnPacket);
                }

                string message = new StreamReader(process.ErrorStream).ReadToEnd().Trim();
                int code = process.WaitFor();
                if (!_stop)
                {
                    LastError = message.Length > 0 ? message : $"the DIAG reader stopped (code {code}); was root access denied?";
                }
            }
            catch (Exception ex)
            {
                if (!_stop)
                {
                    LastError = ex is Java.IO.IOException ? "root (su) is not available: " + ex.Message : ex.GetType().Name + ": " + ex.Message;
                }
            }
            finally
            {
                _encoder.Dispose();
            }
        }

        void OnEpoch(EpochData epoch)
        {
            if (_stop)
            {
                return;
            }

            LastSignalCount = epoch.Meas.Length;
            byte[] bytes = _encoder.Encode(epoch);
            if (bytes.Length == 0)
            {
                return;
            }

            Interlocked.Exchange(ref _lastEpoch, SystemClock.ElapsedRealtime());
            EpochsSent++;
            RtcmReady?.Invoke(bytes);
        }

        public void Dispose()
        {
            Java.Lang.Process process;
            lock (_gate)
            {
                _stop = true;
                process = _process;
                _process = null;
            }

            if (process == null)
            {
                return;
            }

            // the reader switches the logs off and leaves when its input closes
            _closing = Task.Run(() =>
            {
                try
                {
                    process.OutputStream.Close();
                    if (!process.WaitFor(4, Java.Util.Concurrent.TimeUnit.Seconds))
                    {
                        process.Destroy();
                    }
                }
                catch (Exception)
                {
                    process.Destroy();
                }
            });
        }
    }
}
