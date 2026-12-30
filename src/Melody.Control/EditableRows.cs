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
    private string _valueText = "0";
    private int? _original;
    private string _status = "Not read";
    public string Name => Definition.Name;
    public string Description => Definition.Description;
    public Choice[] Options => Definition.Choices;
    public bool IsNumeric => Definition.IsNumeric;
    public bool IsChoice => !IsNumeric;
    public bool Supported { get; private set; }
    public int? Original => _original;
    public int Value { get => _value; set { _value = value; _valueText = value.ToString(CultureInfo.InvariantCulture); Notify(); Notify(nameof(ValueText)); Notify(nameof(IsDirty)); Notify(nameof(ValueStatus)); Changed?.Invoke(); } }
    public string ValueText
    {
        get => _valueText;
        set
        {
            _valueText = value ?? "";
            if (IsNumeric && int.TryParse(_valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) _value = parsed;
            Notify(); Notify(nameof(Value)); Notify(nameof(IsDirty)); Notify(nameof(ValueStatus)); Changed?.Invoke();
        }
    }
    public bool IsDirty => Supported && (!TryBuild(out var value, out _) || _original != value);
    public string ValueStatus => !Supported ? _status : !TryBuild(out var value, out var error) ? error : value != _original ? $"Pending · device: {Format(_original!.Value)}" : _status;
    public event Action? Changed;
    private string Format(int value) => Options.FirstOrDefault(o => o.Value == value)?.Label ?? value.ToString(CultureInfo.InvariantCulture);
    public bool TryBuild(out int value, out string error)
    {
        value = _value; error = "";
        if (!IsNumeric) return true;
        if (!int.TryParse(_valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            error = "Enter a whole number.";
            return false;
        }
        return true;
    }
    public void Read(int value)
    {
        _original = _value = value; _valueText = value.ToString(CultureInfo.InvariantCulture); Supported = true; _status = $"Read from device · {Format(value)}"; Update();
    }
    public void Unavailable(string reason) { Supported = false; _original = null; _status = reason; Update(); }
    public void Revert() { if (_original.HasValue) Value = _original.Value; }
    private void Update() { Notify(nameof(Value)); Notify(nameof(ValueText)); Notify(nameof(Supported)); Notify(nameof(IsDirty)); Notify(nameof(ValueStatus)); Changed?.Invoke(); }
}

public sealed class EqBandRow(int index) : Observable
{
    private int _frequency = 1000, _filter;
    private double _gain, _rawQ = 1;
    private string _frequencyText = "1000", _gainText = "0";
    private string _qText = "1.00";
    private bool _apo;
    private EqBand? _original;
    public int Index { get; } = index;
    public int Number => Index + 1;
    public Choice[] Filters => DeviceProfile.EqFilters;
    public bool Available { get; private set; }
    public int Frequency { get => _frequency; set { _frequency = value; _frequencyText = value.ToString(CultureInfo.InvariantCulture); Touch(); } }
    public double Gain { get => _gain; set { _gain = value; _gainText = value.ToString(CultureInfo.InvariantCulture); Touch(); } }
    public string FrequencyText
    {
        get => _frequencyText;
        set
        {
            _frequencyText = value ?? "";
            if (int.TryParse(_frequencyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) _frequency = parsed;
            Touch();
        }
    }
    public string GainText
    {
        get => _gainText;
        set
        {
            _gainText = value ?? "";
            if (double.TryParse(_gainText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed)) _gain = parsed;
            Touch();
        }
    }
    public int Filter { get => _filter; set { _filter = value; SetQText(); Touch(); } }
    public string QText
    {
        get => _qText;
        set
        {
            _qText = value ?? "";
            if (double.TryParse(_qText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed) && IsValidQInput(parsed, _filter, _apo))
                _rawQ = QDisplay.ToDevice(parsed, _filter, _apo);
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
            if (!int.TryParse(_frequencyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frequency)) throw new InvalidDataException("Enter a valid frequency in Hz.");
            if (!double.TryParse(_gainText, NumberStyles.Float, CultureInfo.InvariantCulture, out var gain) || !double.IsFinite(gain)) throw new InvalidDataException("Enter a valid gain value.");
            if (!double.TryParse(_qText, NumberStyles.Float, CultureInfo.InvariantCulture, out var q) || !double.IsFinite(q)) throw new InvalidDataException("Enter a valid Q value.");
            if ((!_apo || _filter is not (1 or 2)) && Math.Abs(q * 100 - Math.Round(q * 100)) > 1e-8)
                throw new InvalidDataException("Enter device Q in steps of 0.01.");
            value = new(Index, frequency, gain, QDisplay.ToDevice(q, _filter, _apo), _filter);
            value.Validate();
            value = value with { Gain = Math.Round(gain, 1, MidpointRounding.AwayFromZero), Q = Math.Round(value.Q, 2, MidpointRounding.AwayFromZero) };
            error = ""; return true;
        }
        catch (Exception e) { error = e.Message; return false; }
    }
    private static bool IsValidQInput(double displayedQ, int filter, bool apo)
    {
        if ((!apo || filter is not (1 or 2)) && Math.Abs(displayedQ * 100 - Math.Round(displayedQ * 100)) > 1e-8) return false;
        try { new EqBand(0, 1000, 0, QDisplay.ToDevice(displayedQ, filter, apo), filter).Validate(); return true; }
        catch (InvalidDataException) { return false; }
    }
    public void Read(EqBand band) { _original = band; Set(band); }
    public void Stage(EqBand band) { Set(band); }
    private void Set(EqBand band)
    {
        _frequency = band.Frequency; _gain = band.Gain; _rawQ = band.Q; _filter = band.Filter; Available = true;
        _frequencyText = _frequency.ToString(CultureInfo.InvariantCulture); _gainText = _gain.ToString(CultureInfo.InvariantCulture);
        SetQText(); Notify(nameof(Frequency)); Notify(nameof(FrequencyText)); Notify(nameof(Gain)); Notify(nameof(GainText)); Notify(nameof(Filter)); Notify(nameof(Available)); Touch();
    }
    public void Unavailable() { Available = false; _original = null; Notify(nameof(Available)); Touch(); }
    public void Revert() { if (_original is not null) Set(_original); else Unavailable(); }
    public void SetConvention(bool apo) { _apo = apo; SetQText(); Touch(); }
    private void SetQText() { _qText = QDisplay.ToDisplay(_rawQ, _filter, _apo).ToString(_apo && _filter is 1 or 2 ? "0.000" : "0.00", CultureInfo.InvariantCulture); Notify(nameof(QText)); Notify(nameof(DeviceQ)); }
    private void Touch() { Notify(nameof(IsDirty)); Notify(nameof(DeviceQ)); Notify(nameof(Frequency)); Notify(nameof(FrequencyText)); Notify(nameof(Gain)); Notify(nameof(GainText)); Notify(nameof(Filter)); Notify(nameof(QText)); Changed?.Invoke(); }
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
