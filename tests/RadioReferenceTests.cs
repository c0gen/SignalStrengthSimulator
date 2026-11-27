using System;
using System.Globalization;
using System.IO;
using System.Linq;
using SignalStrength;

internal static class RadioReferenceTests
{
    private const double FrequencyMHz = 146.52;

    private static void Main()
    {
        CheckNtiaExamples();
        CheckColoradoPath();
        CheckTerrain();
        CheckInputHandling();
        CheckLinkBudget();
        Console.WriteLine("All RF propagation checks passed.");
    }

    private static void CheckColoradoPath()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "fixtures", "usgs-path", "profile.csv");
        double[] profile = ParseRow(File.ReadAllText(path));
        int warnings;
        double loss = Radio.PathLoss(profile, FrequencyMHz, 9.144, 1.524, out warnings);

        // NTIA ITMDrvr v1.4 prints tenths of a decibel. See the adjoining driver-output.txt.
        CheckNear(loss, 128.2, 0.050001, "Colorado USGS profile with the production model settings");
        Check(warnings == 0, "The Colorado path must reproduce the driver's advisory flags.");
        Console.WriteLine("Colorado USGS path: {0:F4} dB (standalone NTIA driver 128.2 dB, flags 0x{1:X}).", loss, warnings);
    }

    private static void CheckNtiaExamples()
    {
        string fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "ntia-itm");
        string[] cases = File.ReadAllLines(Path.Combine(fixtures, "p2p.csv")).Skip(1).ToArray();
        string[] profiles = File.ReadAllLines(Path.Combine(fixtures, "pfls.csv"));
        Check(cases.Length == 5 && profiles.Length == cases.Length, "Expected five paired NTIA examples.");

        for (int i = 0; i < cases.Length; i++)
        {
            double[] c = ParseRow(cases[i]);
            double[] profile = ParseRow(profiles[i]);
            int warnings;
            double loss = Radio.PathLoss(profile, c[5], c[0], c[1], climate: (int)c[7], refractivity: c[4],
                polarization: (int)c[6], permittivity: c[2], conductivity: c[3], variabilityMode: (int)c[11],
                timePercent: c[8], locationPercent: c[9], situationPercent: c[10], warningFlags: out warnings);

            // NTIA publishes the expected loss rounded to hundredths of a decibel.
            CheckNear(loss, c[12], 0.005001, "Reference path " + (i + 1));
            Console.WriteLine("NTIA path {0}: {1:F4} dB (expected {2:F2} dB, flags 0x{3:X}).", i + 1, loss, c[12], warnings);
        }
    }

    private static void CheckTerrain()
    {
        // Compare two 20 km paths with the same endpoints. Insert a tall ridge halfway along one path.
        double[] flat = Enumerable.Repeat(100.0, 103).ToArray();
        flat[0] = 100;
        flat[1] = 200;
        double[] ridge = (double[])flat.Clone();
        ridge[52] = 1000;
        double flatLoss = Radio.PathLoss(flat, FrequencyMHz, 10, 1.5);
        double ridgeLoss = Radio.PathLoss(ridge, FrequencyMHz, 10, 1.5);
        Check(ridgeLoss > flatLoss, "The ridge should increase path loss with unchanged endpoints.");

        int warnings;
        double lowReceiverLoss = Radio.PathLoss(flat, FrequencyMHz, 10, 0.75, out warnings);
        Check(!double.IsNaN(lowReceiverLoss) && (warnings & 0x0002) != 0, "NTIA's low receiver warning should accompany a usable estimate.");
    }

    private static void CheckInputHandling()
    {
        double[] profile = { 2, 1000, -40, -35, -30 };
        Check(!double.IsNaN(Radio.PathLoss(profile, FrequencyMHz, 10, 1.5)), "Below-sea-level land must remain valid.");
        Check(double.IsNaN(Radio.PathLoss(profile, FrequencyMHz, 10, 0)), "NTIA must reject zero antenna height.");
        Check(double.IsNaN(Radio.PathLoss(profile, 10.0, 10, 1.5)), "NTIA must reject frequencies below 20 MHz.");
        Check(double.IsNaN(Radio.PathLoss(null, FrequencyMHz, 10, 1.5)), "Missing profiles must stay unmodeled.");

        profile[0] = 10;
        Check(double.IsNaN(Radio.PathLoss(profile, FrequencyMHz, 10, 1.5)), "An invalid profile count must be rejected before the native call.");
        profile[0] = 2;
        profile[3] = double.NaN;
        Check(double.IsNaN(Radio.PathLoss(profile, FrequencyMHz, 10, 1.5)), "A gap in the path must stay unmodeled.");
    }

    private static void CheckLinkBudget()
    {
        CheckNear(Radio.ReceivedPower(10, 2, 1, 0, 0, 130), -89.0, 1e-9, "10 W reference link budget");
        CheckNear(Radio.ReceivedPower(5, 2, 1, 0, 0, 130), -92.01, 0.005, "5 W reference link budget");
        double oneWatt = Radio.ReceivedPower(1, 3, 1, 2, 0.5, 120);
        double twoWatts = Radio.ReceivedPower(2, 3, 1, 2, 0.5, 120);
        CheckNear(oneWatt, -86.5, 1e-9, "Power at radio connector in dBm");
        CheckNear(twoWatts - oneWatt, 3.0102999566, 1e-9, "Doubling transmitter power");
        Check(double.IsNaN(Radio.ReceivedPower(0, 0, 0, 0, 0, 110)), "Nonpositive transmitter power must be rejected.");
    }

    private static double[] ParseRow(string row)
    {
        return row.Split(',').Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
    }

    private static void CheckNear(double actual, double expected, double tolerance, string label)
    {
        Check(Math.Abs(actual - expected) <= tolerance, label + " expected " + expected + ", received " + actual + ".");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
