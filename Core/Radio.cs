using System;
using System.Runtime.InteropServices;

namespace SignalStrength
{
    public static class Radio
    {
        // NTIA TR-82-100 nominal atmosphere and average ground. Antenna heights
        // are above local ground. The terrain profile contains elevations above sea level.
        public static double PathLoss(double[] pfl, double frequencyMHz, double txHeightMeters, double rxHeightMeters)
        {
            int warningFlags;
            return PathLoss(pfl, frequencyMHz, txHeightMeters, rxHeightMeters, out warningFlags);
        }

        public static double PathLoss(double[] pfl, double frequencyMHz, double txHeightMeters, double rxHeightMeters,
            out int warningFlags)
        {
            return PathLoss(pfl, frequencyMHz, txHeightMeters, rxHeightMeters,
                climate: 5, refractivity: 301.0, polarization: 1,
                permittivity: 15.0, conductivity: 0.005, variabilityMode: 1,
                timePercent: 50.0, locationPercent: 50.0, situationPercent: 50.0, warningFlags: out warningFlags);
        }

        internal static double PathLoss(double[] pfl, double frequencyMHz, double txHeightMeters, double rxHeightMeters,
            int climate, double refractivity, int polarization, double permittivity, double conductivity,
            int variabilityMode, double timePercent, double locationPercent, double situationPercent, out int warningFlags)
        {
            warningFlags = 0;
            if (!ValidProfile(pfl) || !Finite(frequencyMHz) || !Finite(txHeightMeters) || !Finite(rxHeightMeters))
                return double.NaN;

            double loss;
            int status = NativePathLoss(txHeightMeters, rxHeightMeters, pfl, climate, refractivity, frequencyMHz,
                polarization, permittivity, conductivity, variabilityMode, timePercent, locationPercent,
                situationPercent, out loss, out warningFlags);

            // NTIA returns 0 for success and 1 for a usable prediction with advisory flags.
            return (status == 0 || status == 1) && Finite(loss) ? loss : double.NaN;
        }

        public static double ReceivedPower(double watts, double txGain, double txLoss, double rxGain, double rxLoss, double pathLoss)
        {
            if (!(watts > 0) || !Finite(watts) || !Finite(txGain) || !Finite(rxGain) ||
                !Finite(txLoss) || txLoss < 0 || !Finite(rxLoss) || rxLoss < 0 || !Finite(pathLoss))
                return double.NaN;

            double transmitterDbm = 30.0 + 10.0 * Math.Log10(watts);
            double receivedDbm = transmitterDbm + txGain - txLoss - pathLoss + rxGain - rxLoss;
            return Finite(receivedDbm) ? receivedDbm : double.NaN;
        }

        private static bool ValidProfile(double[] pfl)
        {
            // ITM reads exactly intervalCount + 1 heights through an unmanaged pointer.
            if (pfl == null || pfl.Length < 4 || pfl[0] != pfl.Length - 3 || !Finite(pfl[1]) || pfl[1] <= 0)
                return false;

            double distanceMeters = pfl[0] * pfl[1];
            if (distanceMeters < 1000.0 || distanceMeters > 2000000.0)
                return false;

            for (int i = 2; i < pfl.Length; i++)
            {
                if (!Finite(pfl[i]))
                    return false;
            }
            return true;
        }

        private static bool Finite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        // Windows C long is 32 bits, including on x64.
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        [DllImport("itm.dll", EntryPoint = "ITM_P2P_TLS", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int NativePathLoss(double txHeight, double rxHeight, [In] double[] profile,
            int climate, double refractivity, double frequencyMHz, int polarization, double permittivity,
            double conductivity, int variabilityMode, double timePercent, double locationPercent,
            double situationPercent, out double basicLoss, out int warningFlags);
    }
}
