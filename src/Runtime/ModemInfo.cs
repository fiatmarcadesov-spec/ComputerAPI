using I386API;

namespace ComputerAPI
{
    internal sealed class ModemInfo : IModemInfo
    {
        public bool IsAvailable => I386.i386 != null;
        public bool Connected => I386.i386 != null && I386.ModemConnected;
        public bool CordPluggedIn => I386.i386 != null && I386.ModemCord;
        public bool PhoneBillPaid => I386.i386 != null && I386.PhoneBillPaid;
        public float Baud => I386.i386 != null ? I386.Baud : 0f;
        public float BytesPerSecond => I386.i386 != null ? I386.GetBps() : 0f;

        public float GetDownloadTimeSeconds(int bytes)
        {
            if (I386.i386 == null) return 0f;
            return I386.GetDownloadTime(bytes);
        }
    }
}
