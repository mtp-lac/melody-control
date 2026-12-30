using System.ComponentModel;
using System.IO;
using System.Globalization;
using System.Runtime.CompilerServices;
using Melody.Core;

namespace Melody.Control;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}

public sealed class SettingRow(SettingDefinition definition) : Observable
{
    public SettingDefinition Definition { get; } = definition;
    private int _value;
    private int? _original;
    private string _status = "Not read";
    public string Name => Definition.Name;
    public string Description => Definition.Description;
    public Choice[] Options => Definition.Choices;
    public bool IsNumeric => Definition.IsNumeric;
    public bool IsChoice => !IsNumeric;
    public bool Supported { get; private set; }
    public int? Original => _original;
    public int Value { get => _value; set { _value = value; Notify(); Notify(nameof(IsDirty)); Notify(nameof(ValueStatus)); Changed?.Invoke(); } }
    public bool IsDirty => Supported && _original != _value;
    public string ValueStatus => IsDirty ? $"Pending · device: {Format(_original!.Value)}" : _status;
    public event Action? Changed;
    private string Format(int value) => Options.FirstOrDefault(o => o.Value == value)?.Label ?? value.ToString(CultureInfo.InvariantCulture);
    public void Read(int value)
    {
        _original = _value = value; Supported = true; _status = $"Read from device · {Format(value)}"; Update();
    }
    public void Unavailable(string reason) { Supported = false; _original = null; _status = reason; Update(); }
    public void Revert() { if (_original.HasValue) Value = _original.Value; }
    private void Update() { Notify(nameof(Value)); Notify(nameof(Supported)); Notify(nameof(IsDirty)); Notify(nameof(ValueStatus)); Changed?.Invoke(); }
}

public sealed class EqBandRow(int index) : Observable
{
    private int _frequency = 1000, _filter;
    private double _gain, _rawQ = 1;
    private string _qText = "1.00";
    private bool _apo;
    private EqBand? _original;
    public int Index { get; } = index;
    public int Number => Index + 1;
    public Choice[] Filters => DeviceProfile.EqFilters;
    public bool Available { get; private set; }
    public int Frequency { get => _frequency; set { _frequency = value; Touch(); } }
    public double Gain { get => _gain; set { _gain = value; Touch(); } }
    public int Filter { get => _filter; set { _filter = value; SetQText(); Touch(); } }
    public string QText
    {
        get => _qText;
        set
        {
            _qText = value;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed)) _rawQ = QDisplay.ToDevice(parsed, _filter, _apo);
            Touch();
        }
    }
    public string DeviceQ => $"Device Q {_rawQ:0.00}";
    public bool IsDirty => Available && (!TryBuild(out var value, out _) || _original != value);
    public event Action? Changed;
    public bool TryBuild(out EqBand? value, out string error)
    {
        value = null;
        try
        {
            if (!double.TryParse(_qText, NumberStyles.Float, CultureInfo.InvariantCulture, out var q) || !double.IsFinite(q)) throw new InvalidDataException("Enter a valid Q value.");
            if ((!_apo || _filter is not (1 or 2)) && Math.Abs(q * 100 - Math.Round(q * 100)) > 1e-8)
                throw new InvalidDataException("Enter device Q in steps of 0.01.");
            value = new(Index, _frequency, _gain, _rawQ, _filter);
            value.Validate();
            value = value with { Gain = Math.Round(_gain, 1, MidpointRounding.AwayFromZero), Q = Math.Round(_rawQ, 2, MidpointRounding.AwayFromZero) };
            error = ""; return true;
        }
        catch (Exception e) { error = e.Message; return false; }
    }
    public void Read(EqBand band) { _original = band; Set(band); }
    public void Stage(EqBand band) { Set(band); }
    private void Set(EqBand band)
    {
        _frequency = band.Frequency; _gain = band.Gain; _rawQ = band.Q; _filter = band.Filter; Available = true;
        SetQText(); Notify(nameof(Frequency)); Notify(nameof(Gain)); Notify(nameof(Filter)); Notify(nameof(Available)); Touch();
    }
    public void Unavailable() { Available = false; _original = null; Notify(nameof(Available)); Touch(); }
    public void Revert() { if (_original is not null) Set(_original); else Unavailable(); }
    public void SetConvention(bool apo) { _apo = apo; SetQText(); }
    private void SetQText() { _qText = QDisplay.ToDisplay(_rawQ, _filter, _apo).ToString(_apo && _filter is 1 or 2 ? "0.000" : "0.00", CultureInfo.InvariantCulture); Notify(nameof(QText)); Notify(nameof(DeviceQ)); }
    private void Touch() { Notify(nameof(IsDirty)); Notify(nameof(DeviceQ)); Notify(nameof(Frequency)); Notify(nameof(Gain)); Notify(nameof(Filter)); Notify(nameof(QText)); Changed?.Invoke(); }
}

public sealed class SlotNameRow(byte slot) : Observable
{
    private string _name = "", _original = "";
    public byte Slot { get; } = slot;
    public string Label => $"USER{Slot - 159}";
    public bool Supported { get; private set; }
    public string Name { get => _name; set { _name = value; Notify(); Notify(nameof(IsDirty)); Changed?.Invoke(); } }
    public bool IsDirty => Supported && _name != _original;
    public event Action? Changed;
    public void Read(string value) { _name = _original = value; Supported = true; Notify(nameof(Name)); Notify(nameof(Supported)); Notify(nameof(IsDirty)); Changed?.Invoke(); }
    public void Unavailable() { Supported = false; Notify(nameof(Supported)); }
    public void Revert() => Name = _original;
}
