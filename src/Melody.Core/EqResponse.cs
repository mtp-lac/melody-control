namespace Melody.Core;

/// <summary>Estimated magnitude of cascaded Audio EQ Cookbook biquads at 48 kHz.</summary>
public sealed class EqResponse(IEnumerable<EqBand> bands, double masterGain)
{
    private const double SampleRate = 48000;
    private readonly Section[] _sections = bands.Select(b => new Section(b)).ToArray();

    public double GainAt(double hz)
    {
        double frequency = Math.Tan(Math.PI * hz / SampleRate);
        double power = 1;
        foreach (var section in _sections) power *= section.Power(frequency);
        return masterGain + 10 * Math.Log10(power);
    }

    // Evaluate squared magnitudes in the bilinear transform's prewarped frequency domain.
    // This keeps the response well-conditioned at low frequencies and high Q.
    private readonly struct Section(EqBand band)
    {
        private readonly int _filter = band.Filter;
        private readonly double _center = Math.Tan(Math.PI * band.Frequency / SampleRate);
        private readonly double _a = Math.Pow(10, band.Gain / 40);
        private readonly double _q = QDisplay.ToDisplay(band.Q, band.Filter, true);
        private static double Square(double x) => x * x;

        public double Power(double frequency)
        {
            double x = Square(frequency / _center);
            double damping = x / Square(_q);
            double real = Square(1 - x);
            return _filter switch
            {
                0 => (real + damping * Square(_a)) / (real + damping / Square(_a)),
                1 => Square(_a) * (Square(_a - x) + _a * damping) / (Square(1 - _a * x) + _a * damping),
                2 => Square(_a) * (Square(1 - _a * x) + _a * damping) / (Square(_a - x) + _a * damping),
                3 => damping / (real + damping), // Band pass with unity peak
                4 => 1 / (real + damping),
                5 => Square(x) / (real + damping),
                6 => 1, // All pass changes phase only
                _ => throw new InvalidDataException("Unknown EQ filter.")
            };
        }
    }
}
