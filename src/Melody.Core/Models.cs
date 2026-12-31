using System.Text.Json;

namespace Melody.Core;

public sealed record Choice(int Value, string Label);
public sealed record SettingDefinition(byte Command, string Name, string Description, string Section, Choice[] Choices, int Minimum = 0, int Maximum = 1, bool Disruptive = false)
{
    public bool IsNumeric => Choices.Length == 0;
    public void Validate(int value, int volumeMaximum = 120)
    {
        if (Choices.Length != 0 ? !Choices.Any(c => c.Value == value) : value < Minimum || value > (Command == 2 ? volumeMaximum : Maximum))
            throw new ArgumentOutOfRangeException(nameof(value), $"Invalid value for {Name}.");
    }
}

public static class DeviceProfile
{
    public const string Model = "SNOWSKY Melody";
    private static Choice[] Toggle() => [new(0, "Off"), new(1, "On")];
    public static readonly SettingDefinition[] Settings =
    [
        new(2, "Device volume", "Adjust the output level on Melody.", "Sound", [], 0, 120),
        new(12, "Volume mode", "Choose how many steps the volume control uses.", "Sound", [new(0, "60 steps · A"), new(1, "120 steps · B")]),
        new(4, "Gain", "High gain increases headphone output.", "Sound", [new(0, "High"), new(1, "Low")]),
        new(7, "Channel balance", "Move left or right. Enter 0 to center.", "Sound", [], -12, 12),
        new(3, "DAC filter", "Digital reconstruction filter.", "Sound", [new(0, "Fast roll-off · low latency"), new(1, "Fast roll-off · phase compensated"), new(2, "Slow roll-off · low latency"), new(3, "Slow roll-off · phase compensated"), new(4, "Non-oversampling")]),
        new(5, "DAC operating class", "Class H uses less power.", "Sound", [new(0, "Class AB"), new(1, "Class H")]),
        new(50, "DRE", "Enable dynamic range enhancement.", "Sound", Toggle()),
        new(8, "S/PDIF output", "Send digital audio over coaxial cable.", "Device", Toggle()),
        new(6, "LED", "Control the indicator light on Melody.", "Device", Toggle()),
        new(18, "Microphone detection", "Detect a connected headset microphone.", "Device", Toggle()),
        new(13, "Button mode", "Choose how the hardware buttons behave.", "Device", [new(0, "Mode A"), new(1, "Mode B")]),
        new(32, "USB audio mode", "Changing modes may interrupt playback and reconnect Melody. You’ll be asked to confirm.", "Device", [new(0, "UAC 1.0"), new(1, "UAC 2.0")], Disruptive: true)
    ];
    public static readonly Choice[] EqPresets = [new(240,"EQ off"), new(0,"Jazz"), new(1,"Pop"), new(2,"Rock"), new(3,"Dance"), new(4,"R&B"), new(5,"Classical"), new(6,"Hip-hop"), new(160,"USER1"), new(161,"USER2"), new(162,"USER3")];
    public static readonly Choice[] EqFilters = [new(0,"Peaking"), new(1,"Low shelf"), new(2,"High shelf"), new(3,"Band pass"), new(4,"Low pass"), new(5,"High pass"), new(6,"All pass")];
    public static readonly string[] SampleRates = ["32 kHz", "44.1 kHz", "48 kHz", "88.2 kHz", "96 kHz", "176.4 kHz", "192 kHz", "352.8 kHz", "384 kHz", "705.6 kHz", "768 kHz", "DSD64", "DSD128", "DSD256", "DSD512"];
}

public sealed record EqBand(int Index, int Frequency, double Gain, double Q, int Filter)
{
    public static EqBand[] FlatCurve() => new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }
        .Select((hz, i) => new EqBand(i, hz, 0, 1, 0)).ToArray();

    public void Validate()
    {
        if (Index is < 0 or > 9 || Frequency is < 20 or > 20000 || !double.IsFinite(Gain) || Gain is < -12 or > 12 || !double.IsFinite(Q) || Q is < 0.25 or > 8 || Filter is < 0 or > 6)
            throw new InvalidDataException($"Invalid parameters for EQ band {Index + 1}.");
        if (!Protocol.IsRepresentable(Gain, 10) || !Protocol.IsRepresentable(Q, 100))
            throw new InvalidDataException($"EQ band {Index + 1} requires gain in 0.1 dB steps and Q in 0.01 device-unit steps.");
    }
}

public sealed record PresetDocument(int SchemaVersion, string DeviceModel, string Name, Dictionary<byte, int> Settings, int? EqPreset, double? MasterGain, EqBand[]? Bands, Dictionary<byte, string>? SlotNames, string QUnits = "FiiO")
{
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = false };
    public void Validate()
    {
        if (SchemaVersion != 1 || DeviceModel != DeviceProfile.Model || QUnits != "FiiO" || string.IsNullOrWhiteSpace(Name) || Name.Length > 100 || Settings is null) throw new InvalidDataException("This is not a supported Melody preset in FiiO device units.");
        var volumeMax = Settings.GetValueOrDefault((byte)12, 1) == 0 ? 60 : 120;
        foreach (var (command, value) in Settings)
        {
            var definition = DeviceProfile.Settings.SingleOrDefault(s => s.Command == command) ?? throw new InvalidDataException($"Preset contains unknown setting {command}.");
            definition.Validate(value, volumeMax);
        }
        if (EqPreset.HasValue && !DeviceProfile.EqPresets.Any(x => x.Value == EqPreset.Value)) throw new InvalidDataException("Unknown EQ preset.");
        if (MasterGain.HasValue) Protocol.GainPayload(MasterGain.Value);
        if (Bands is not null)
        {
            if (Bands.Length != 10 || Bands.Any(b => b is null) || Bands.Select(b => b.Index).Distinct().Count() != 10) throw new InvalidDataException("A complete EQ has ten distinct, non-null bands.");
            foreach (var band in Bands) band.Validate();
        }
        if (SlotNames is not null) foreach (var (slot, name) in SlotNames) Protocol.NamePayload(slot, name);
    }
    public static PresetDocument Load(string path)
    {
        if (new FileInfo(path).Length > 1_048_576) throw new InvalidDataException("Preset file is too large.");
        var result = JsonSerializer.Deserialize<PresetDocument>(File.ReadAllText(path), JsonOptions) ?? throw new InvalidDataException("Empty preset file.");
        result.Validate();
        return result;
    }
    public void Save(string path) { Validate(); File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions)); }
}
