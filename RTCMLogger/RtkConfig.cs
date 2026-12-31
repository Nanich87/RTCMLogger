namespace RTCMLogger
{
    using System.Text;

    /// <summary>RTKLIB options for the cases the built-in phone defaults do not cover.</summary>
    public static class RtkConfig
    {
        public static string Build(bool diag, bool still, bool dgnss)
        {
            var sb = new StringBuilder();
            sb.AppendLine("pos1-posmode=" + (dgnss ? "dgps" : still ? "static" : "kinematic"));
            sb.AppendLine("pos1-frequency=" + (diag || dgnss ? "l1" : "l1+l2"));
            sb.AppendLine("pos1-soltype=forward");
            sb.AppendLine("pos1-elmask=15");
            sb.AppendLine("pos1-ionoopt=brdc");
            sb.AppendLine("pos1-tropopt=saas");
            sb.AppendLine("pos1-sateph=brdc");
            // DIAG: GPS and BeiDou, the systems with a usable phase and no channel biases
            sb.AppendLine("pos1-navsys=" + (diag ? "33" : "57"));
            // DIAG: the fixes seen so far were false and jumped by decimetres, FLOAT moves smoothly
            sb.AppendLine("pos2-armode=" + (dgnss || diag ? "off" : "continuous"));
            sb.AppendLine("pos2-gloarmode=off");
            sb.AppendLine("pos2-bdsarmode=on");
            sb.AppendLine("pos2-arthres=3");
            sb.AppendLine("pos2-arlockcnt=5");
            sb.AppendLine("pos2-maxage=30");
            // the DIAG code is thousands of times noisier than its phase
            sb.AppendLine("stats-eratio1=" + (diag ? "3000" : "300"));
            sb.AppendLine("ant2-postype=rtcm");
            // show that the receiver works while RTK is not possible yet
            sb.AppendLine("out-outsingle=on");
            return sb.ToString();
        }
    }
}
