using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Melody.Control;
using Melody.Core;

public static class PresetValidationChecks
{
    public static void Run(Action<string, Action> check)
    {
        check("wire precision rejects extra gain and native Q digits", () =>
        {
            Throws<InvalidDataException>(() => new EqBand(0, 1000, .15, 1, 0).Validate());
            Throws<InvalidDataException>(() => new EqBand(0, 1000, 0, 1.415, 0).Validate());
            Throws<InvalidDataException>(() => Protocol.BandPayload(new(0, 1000, 0, 1.415, 0)));
            Throws<ArgumentException>(() => Protocol.GainPayload(.15));
            Throws<ArgumentException>(() => (ValidPreset() with { MasterGain = .15 }).Validate());
        });
        check("representable gain and Q tolerate binary floating-point noise", () =>
        {
            new EqBand(0, 1000, .1 + .2, 1.41 + 1e-12, 0).Validate();
            Assert(Protocol.GainValue(Protocol.GainPayload(.1 + .2)) == .3);
            for (int gain = -120; gain <= 120; gain++)
                Assert(Protocol.GainValue(Protocol.GainPayload(gain / 10.0)) == gain / 10.0);
            for (int q = 25; q <= 800; q++)
            {
                var band = new EqBand(0, 1000, 0, q / 100.0, 1);
                Assert(Protocol.BandValue(Protocol.BandPayload(band), 0) == band);
            }
        });
        check("null EQ band and slot-name members are rejected clearly", () =>
        {
            var preset = ValidPreset();
            var bands = preset.Bands!.ToArray();
            bands[4] = null!;
            Throws<InvalidDataException>(() => (preset with { Bands = bands }).Validate());
            Throws<ArgumentException>(() => (preset with { SlotNames = new() { [160] = null! } }).Validate());
            Throws<ArgumentException>(() => Protocol.NamePayload(160, null!));
        });
        check("presets explicitly reject foreign or absent-value Q units", () =>
        {
            foreach (var units in new[] { "EqualizerAPO", "APO", "", null })
                Throws<InvalidDataException>(() => (ValidPreset() with { QUnits = units! }).Validate());
        });
        check("older presets without QUnits load as FiiO device units", () =>
        {
            var path = Path.Combine(Path.GetTempPath(), "melody-legacy-preset-" + Guid.NewGuid() + ".json");
            try
            {
                var json = JsonSerializer.SerializeToNode(ValidPreset(), PresetDocument.JsonOptions)!.AsObject();
                Assert(json.Remove("QUnits"));
                File.WriteAllText(path, json.ToJsonString());
                var loaded = PresetDocument.Load(path);
                Assert(loaded.QUnits == "FiiO" && loaded.Bands![0].Q == 1.41);
                Assert(loaded.EqPreset == 0, "Factory snapshots remain valid preset documents.");
            }
            finally { File.Delete(path); }
        });
        check("invalid Q text leaves canonical device Q unchanged", () =>
        {
            var row = new EqBandRow(0);
            row.Read(new EqBand(0, 1000, 0, 1.41, 0));
            row.SetConvention(true);
            row.QText = "1.415";
            Assert(!row.TryBuild(out _, out _), "Invalid peaking Q text was accepted");
            row.Filter = 1;
            Assert(row.TryBuild(out var band, out _) && band!.Q == 1.41, "Invalid text changed canonical Q before the filter switch");
            row.Filter = 0;
            row.QText = "9";
            Assert(!row.TryBuild(out _, out _), "Out-of-range APO Q text was accepted");
            row.Filter = 1;
            Assert(row.TryBuild(out band, out _) && band!.Q == 1.41, "Out-of-range text changed canonical Q");
            row.SetConvention(false);
            row.Read(new EqBand(0, 1000, 0, 1.41, 1));
            row.QText = "1.234";
            Assert(!row.TryBuild(out _, out _), "Invalid native shelf Q text was accepted");
            row.SetConvention(true);
            Assert(row.TryBuild(out band, out _) && band!.Q == 1.41, "Switching to APO mode did not preserve canonical shelf Q");
        });
    }

    private static PresetDocument ValidPreset() => new(1, DeviceProfile.Model, "Validation fixture", [], 0, -2,
        Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, -.3, 1.41, 1)).ToArray(), new() { [160] = "USER1" });
    private static void Assert(bool condition, string message = "Assertion failed")
    {
        if (!condition) throw new Exception(message);
    }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
}
