namespace RTCMLogger
{
    using System;
    using System.Runtime.InteropServices;
    using System.Text;

    /// <summary>Layout must match rtkw_solution_t in native/rtkw_rtk.h (280 bytes).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RtkwSolution
    {
        public int Stat, Ns, Week, Running;
        public double Tow, Lat, Lon, Height, X, Y, Z, Sde, Sdn, Sdu, Age, Ratio, Baseline;
        public int RovState, BaseState;
        public uint RovBytes, BaseBytes;
        public int RovObs, BaseObs, NavMsgs, Pad;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
        public byte[] Msg;

        public string StatText
        {
            get
            {
                switch (Stat)
                {
                    case 1:
                        return "FIX";
                    case 2:
                        return "FLOAT";
                    case 3:
                        return "SBAS";
                    case 4:
                        return "DGPS";
                    case 5:
                        return "SINGLE";
                    case 6:
                        return "PPP";
                    default:
                        return "NONE";
                }
            }
        }

        public string MsgText
        {
            get
            {
                if (Msg == null)
                {
                    return string.Empty;
                }

                int n = Array.IndexOf(Msg, (byte)0);
                if (n < 0)
                {
                    n = Msg.Length;
                }

                return Encoding.ASCII.GetString(Msg, 0, n);
            }
        }
    }

    internal static class RtkNative
    {
        const string Lib = "rtklib_enc";   // the same librtklib_enc.so

        [DllImport(Lib)]
        public static extern IntPtr rtkw_rtk_create();

        [DllImport(Lib)]
        public static extern void rtkw_rtk_destroy(IntPtr h);

        [DllImport(Lib)]
        public static extern int rtkw_rtk_start(IntPtr h, string confPath, int roverPort, string basePath, string ephPath, int dgnss,
                                                [Out] byte[] err, int errCap);

        [DllImport(Lib)]
        public static extern void rtkw_rtk_stop(IntPtr h);

        [DllImport(Lib)]
        public static extern int rtkw_rtk_set_position(IntPtr h, double latDeg, double lonDeg, double heightM);

        [DllImport(Lib)]
        public static extern int rtkw_rtk_get_solution(IntPtr h, IntPtr outSol);
    }

    /// <summary>
    /// Embedded RTKLIB rtksvr: rover = RTCM3 over 127.0.0.1:roverPort, base = NTRIP client handled natively.
    /// Thread safe: Start/Stop/Dispose/GetSolution are serialized.
    /// </summary>
    public sealed class RtkEngine : IDisposable
    {
        readonly object _gate = new object();
        IntPtr _h;
        bool _running;

        public bool IsRunning
        {
            get
            {
                lock (_gate)
                {
                    return _running;
                }
            }
        }

        /// <param name="basePath">"user:pass@host:port/mount", or "tcp:host:port" / "file:path" for tests.</param>
        /// <param name="dgnss">Code-only differential positioning (use when the phone reports no carrier phase).</param>
        /// <param name="confPath">RTKLIB .conf file or null for the built-in phone defaults.</param>
        public void Start(string confPath, int roverPort, string basePath, string ephPath = null, bool dgnss = false)
        {
            lock (_gate)
            {
                if (_running)
                {
                    return;
                }

                if (_h == IntPtr.Zero)
                {
                    _h = RtkNative.rtkw_rtk_create();
                    if (_h == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("rtkw_rtk_create failed");
                    }
                }

                byte[] err = new byte[256];
                int ok = RtkNative.rtkw_rtk_start(_h, confPath ?? string.Empty, roverPort, basePath ?? string.Empty, ephPath ?? string.Empty, dgnss ? 1 : 0, err, err.Length);
                if (ok == 0)
                {
                    int n = Array.IndexOf(err, (byte)0);
                    if (n < 0)
                    {
                        n = err.Length;
                    }

                    throw new InvalidOperationException("RTK start: " + Encoding.ASCII.GetString(err, 0, n));
                }

                _running = true;
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                if (_h != IntPtr.Zero && _running)
                {
                    RtkNative.rtkw_rtk_stop(_h);
                }

                _running = false;
            }
        }

        /// <summary>Sends the position to the NTRIP caster (GGA) - needed by VRS / nearest-base mountpoints.</summary>
        public void SetPosition(double latDeg, double lonDeg, double heightM)
        {
            lock (_gate)
            {
                if (_h != IntPtr.Zero && _running)
                {
                    RtkNative.rtkw_rtk_set_position(_h, latDeg, lonDeg, heightM);
                }
            }
        }

        public bool TryGetSolution(out RtkwSolution sol)
        {
            sol = default(RtkwSolution);

            lock (_gate)
            {
                if (_h == IntPtr.Zero)
                {
                    return false;
                }

                IntPtr buf = Marshal.AllocHGlobal(Marshal.SizeOf<RtkwSolution>());
                try
                {
                    if (RtkNative.rtkw_rtk_get_solution(_h, buf) == 0)
                    {
                        return false;
                    }

                    sol = Marshal.PtrToStructure<RtkwSolution>(buf);

                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_h != IntPtr.Zero)
                {
                    if (_running)
                    {
                        RtkNative.rtkw_rtk_stop(_h);
                    }

                    RtkNative.rtkw_rtk_destroy(_h);
                    _h = IntPtr.Zero;
                }

                _running = false;
            }
        }
    }
}
