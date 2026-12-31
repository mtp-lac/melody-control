using System.IO;
using Melody.Core;

internal static class EqualizerChecks
{
    public static void Run(Action<string, Action> check)
    {
        static void Assert(bool condition, string reason)
        {
            if (!condition) throw new Exception(reason);
        }
        static void Near(double actual, double expected) => Assert(Math.Abs(actual - expected) < 1e-6, $"{actual} != {expected}");
        static EqResponse Response(int type, double q = 1) => new([new EqBand(0, 1000, 6, q, type)], 0);
        check("peaking response respects Q, overlapping filters and master gain", () =>
        {
            Near(Response(0).GainAt(1000), 6);
            Assert(Response(0, .25).GainAt(500) > Response(0, 8).GainAt(500), "Q did not narrow the peak");
            var b = new EqBand(0, 1000, 8, 1, 0);
            Near(new EqResponse([b, b with { Index = 1 }], -2).GainAt(1000), 14);
            Near(new EqResponse(EqBand.FlatCurve(), -5.5).GainAt(18422), -5.5);
        });
        check("shelves have opposite plateaus and half gain at Fc", () =>
        {
            var low = Response(1);
            var high = Response(2);
            Near(low.GainAt(1000), 3);
            Near(high.GainAt(1000), 3);
            Assert(low.GainAt(20) > 5.99 && low.GainAt(20000) < .01, "Low shelf shape");
            Assert(high.GainAt(20) < .01 && high.GainAt(20000) > 5.99, "High shelf shape");
            Assert(Response(1, 4).GainAt(700) > low.GainAt(700), "Shelf Q ignored");
        });
        check("pass filters have distinct cutoff behavior and ignore gain", () =>
        {
            var bp = Response(3);
            Near(bp.GainAt(1000), 0);
            Assert(bp.GainAt(20) < -30 && bp.GainAt(20000) < -30, "Band pass shape");
            Assert(Response(4).GainAt(20) > -0.1 && Response(4).GainAt(20000) < -50, "Low pass shape");
            Assert(Response(5).GainAt(20) < -50 && Response(5).GainAt(20000) > -0.1, "High pass shape");
            foreach (int hz in new[] { 20, 1000, 20000 }) Near(Response(6).GainAt(hz), 0);
        });
        check("AutoEQ file maps preamp, shelves, comments, disabled filters and neutral padding", () =>
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, """
                    # Parametric EQ
                    Preamp: -5.1 dB
                    Filter 1: ON LSC Fc 105 Hz Gain 4.0 dB Q 0.71
                    Filter 2: OFF None
                    Filter 3: ON PK Fc 1300 Hz Gain -4.5 dB Q 1.42 # midrange
                    Filter 4: ON HSC Fc 10000 Hz Gain 2.0 dB Q 0.7
                    """, System.Text.Encoding.UTF8);
                var eq = EqImport.Load(path);
                Assert(eq.ActiveCount == 3 && eq.SkippedCount == 1 && !eq.HasLimits, "Counts");
                Near(eq.MasterGain, -5.1);
                Assert(eq.Bands[0] == new EqBand(0, 105, 4, 1, 1), "Low shelf Q");
                Assert(eq.Bands[1] == new EqBand(1, 1300, -4.5, 1.42, 0), "Peak");
                Assert(eq.Bands[2] == new EqBand(2, 10000, 2, .99, 2), "High shelf Q");
                Assert(eq.Bands.Skip(3).SequenceEqual(EqBand.FlatCurve().Skip(3)), "Padding");
            }
            finally { File.Delete(path); }
        });
        check("Equalizer APO aliases, pass filters, default Q and missing preamp", () =>
        {
            var eq = EqImport.Parse("""
                filter: on peq Fc 31.0 Hz gain +1dB Q 1.41
                Filter: ON LS Fc 90 Hz Gain -2 dB
                Filter: ON HS Fc 5500 Hz Gain 3 dB Q 1
                Filter: ON BP Fc 1000 Hz Q .9
                Filter: ON LPQ Fc 18000 Hz Q 1
                Filter: ON HP Fc 25 Hz
                Filter: ON AP Fc 2000 Hz Q .707
                """);
            Near(eq.MasterGain, 0);
            Assert(eq.Bands.Take(7).Select(b => b.Filter).SequenceEqual(Enumerable.Range(0, 7)), "Filter mapping");
            Near(eq.Bands[1].Q, 1);
            Near(eq.Bands[2].Q, 1.41);
            Near(eq.Bands[5].Q, .71);
        });
        check("capping and rounding are reported in native precision", () =>
        {
            var eq = EqImport.Parse("""
                Preamp: -15 dB
                Filter: ON PK Fc 1 Hz Gain 18 dB Q .001
                Filter: ON HSC Fc 22050 Hz Gain -20 dB Q 6
                Filter: ON PK Fc 1000.5 Hz Gain -1.25 dB Q 1.234
                """);
            Near(eq.MasterGain, -12);
            Assert(eq.HasLimits && eq.Adjustments.Count == 10, "Missing adjustments");
            Assert(eq.Bands[0] == new EqBand(0, 20, 12, .25, 0), "Low limit");
            Assert(eq.Bands[1] == new EqBand(1, 20000, -12, 8, 2), "High limit");
            Assert(eq.Bands[2] == new EqBand(2, 1001, -1.3, 1.23, 0), "Rounding");
        });
        check("malformed and unsupported filters block the entire import", () =>
        {
            const string peak = "Filter 1: ON PK Fc 200 Hz Gain 3 dB Q 1\n";
            string ten = string.Concat(Enumerable.Repeat(peak, 10));
            Assert(EqImport.Parse(ten).ActiveCount == 10, "Ten filters should fit");
            foreach (string invalid in new[] { "", "Filter 1: OFF None", peak + "GraphicEQ: 10 0; 20 0", peak + ten,
                peak + "Include: other.txt", peak + "Preamp: -2 dB\nPreamp: 1 dB", peak + "Filter: ON NO Fc 300 Hz",
                peak + "Filter: ON PK Fc 200 Hz Gain 4 dB", peak + "Filter: ON PK Fc NaN Hz Gain 1 dB Q 1",
                peak + "Filter: ON LP Fc 50 Hz Gain 1 dB Q 1", peak + "Filter: ON AP Fc 500 Hz", peak + "Channel: L" })
            {
                try { EqImport.Parse(invalid); }
                catch (InvalidDataException) { continue; }
                throw new Exception("Unexpectedly accepted " + invalid);
            }
        });
    }
}
