namespace RTCMLogger
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>Layout must match rtkw_meas_t in native/rtkw_encoder.h (56 bytes).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RtkwMeas
    {
        public int Sys, Prn, Fcn, Flags;
        public byte Band, Attr, Lli, Pad;
        public double PrM, AdrM, PrrMps, Cn0;

        public const int SysGps = 0, SysGlo = 1, SysGal = 2, SysQzs = 3, SysCmp = 4;
        public const int FPr = 1, FAdr = 2, FPrr = 4;
        public const byte LliSlip = 1, LliHalf = 2;
    }

    internal static class Native
    {
        const string Lib = "rtklib_enc";   // librtklib_enc.so

        [DllImport(Lib)] public static extern IntPtr rtkw_enc_create(int staid);
        [DllImport(Lib)] public static extern void rtkw_enc_destroy(IntPtr h);
        [DllImport(Lib)] public static extern int rtkw_enc_epoch(IntPtr h, int week, long towMs, double dtS,
                            [In] RtkwMeas[] m, int n, [Out] byte[] outBuf, int cap);
        [DllImport(Lib)] public static extern int rtkw_enc_last_dropped(IntPtr h);
    }

    sealed class EncHandle : SafeHandle
    {
        public EncHandle(IntPtr p) : base(IntPtr.Zero, true)
        {
            SetHandle(p);
        }

        public override bool IsInvalid => handle == IntPtr.Zero;
        protected override bool ReleaseHandle()
        {
            Native.rtkw_enc_destroy(handle);
            return true;
        }
    }

    /// <summary>Managed wrapper: one instance = one RTCM stream (keeps lock-time state). Not thread safe.</summary>
    public sealed class RtcmEncoder : IDisposable
    {
        readonly EncHandle _h;
        readonly byte[] _buf = new byte[16384];

        public RtcmEncoder(int stationId = 0)
        {
            var p = Native.rtkw_enc_create(stationId);
            if (p == IntPtr.Zero)
            {
                throw new InvalidOperationException("rtkw_enc_create failed");
            }

            _h = new EncHandle(p);
        }

        /// <summary>Signals the native side refused in the last call (unsupported by MSM, no wavelength...).</summary>
        public int LastDropped => Native.rtkw_enc_last_dropped(_h.DangerousGetHandle());

        /// <summary>Encodes one epoch; returns concatenated RTCM3 frames (empty array if nothing to send).</summary>
        public byte[] Encode(in EpochData e)
        {
            if (e.Meas.Length == 0)
            {
                return Array.Empty<byte>();
            }

            int n = Native.rtkw_enc_epoch(_h.DangerousGetHandle(), e.Week, e.TowMs, e.DtSeconds,
                                          e.Meas, e.Meas.Length, _buf, _buf.Length);
            if (n < 0)
            {
                throw new InvalidOperationException("rtkw_enc_epoch error " + n);
            }

            var r = new byte[n];
            Buffer.BlockCopy(_buf, 0, r, 0, n);
            return r;
        }

        public void Dispose() => _h.Dispose();
    }
}
