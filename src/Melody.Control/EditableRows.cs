using System.ComponentModel;
using System.IO;
using System.Globalization;
using System.Runtime.CompilerServices;
using Melody.Core;

namespace Melody.Control;

public abstract class Observable : INotifyPropertyChanged, IDataErrorInfo
{
    string IDataErrorInfo.Error => "";
    string IDataErrorInfo.this[string columnName] => ErrorFor(columnName);
    protected virtual string ErrorFor(string property) => "";
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}

public enum SettingEditor { Slider, Switch, Segments, Dropdown }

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
    public bool Supported { get; private set; }
    public int? Original => _original;
    public SettingEditor Editor => Definition.Command switch
    {
        2 or 7 => SettingEditor.Slider,
        6 or 8 or 18 or 50 => SettingEditor.Switch,
        _ when Options.Length == 2 => SettingEditor.Segments,
        _ => SettingEditor.Dropdown
    };
    public int Maximum { get; private set; } = definition.Maximum;
    public string LowLabel => Definition.Command == 7 ? "L  −12" : "0";
    public string HighLabel => Definition.Command == 7 ? "+12  R" : Maximum.ToString(CultureInfo.InvariantCulture);
    public bool IsOn { get => Value == 1; set => Value = value ? 1 : 0; }
    public int Value
    {
        get => _value;
        set { _value = value; _valueText = value.ToString(CultureInfo.InvariantCulture); Update(); }
    }
    public string ValueText
    {
        get => _valueText;
        set
        {
            _valueText = value ?? "";
            if (IsNumeric && int.TryParse(_valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) _value = parsed;
            Update();
        }
    }
    // A change of range can coerce the slider. Only a user movement should replace typed text or stage a volume write.
    public int SliderValue
    {
        get => Math.Clamp(_value, Definition.Minimum, Maximum);
        set { if (value != SliderValue) Value = value; }
    }
    public void SetMaximum(int limit)
    {
        if (Maximum == limit) return;
        Maximum = limit;
        Notify(nameof(Maximum)); Notify(nameof(HighLabel)); Notify(nameof(SliderValue));
        Notify(nameof(ValueText)); Notify(nameof(ValueStatus)); Notify(nameof(HasError));
    }
    public bool IsDirty => Supported && (!TryBuild(out var value, out _) || _original != value);
    public string InputError => !IsDirty ? "" : !TryBuild(out var value, out var message) ? message :
        IsNumeric && (value < Definition.Minimum || value > Maximum) ? $"Enter a value from {Definition.Minimum} to {Maximum}." : "";
    public bool HasError => InputError.Length > 0;
    protected override string ErrorFor(string property) => property == nameof(ValueText) ? InputError : "";
    public string ValueStatus => !Supported ? _status : HasError ? InputError : IsDirty ? $"On device: {Format(_original!.Value)}" :
        IsNumeric && _value > Maximum ? "Apply the new range to read the volume again." : "";
    public string ChangeSummary => !Supported ? "" : HasError ? InputError : $"{Format(_original!.Value)}  →  {Format(_value)}";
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
        _original = _value = value;
        _valueText = value.ToString(CultureInfo.InvariantCulture);
        Supported = true;
        Update();
    }
    public void Unavailable(string reason) { Supported = false; _original = null; _status = reason; Update(); }
    public void Revert() { if (_original.HasValue) Value = _original.Value; }
    private void Update()
    {
        Notify(nameof(Value)); Notify(nameof(ValueText)); Notify(nameof(Original)); Notify(nameof(Supported));
        Notify(nameof(IsDirty)); Notify(nameof(ValueStatus)); Notify(nameof(HasError)); Notify(nameof(SliderValue)); Notify(nameof(IsOn));
        Changed?.Invoke();
    }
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
    public string DeviceQ => _rawQ.ToString("0.00", CultureInfo.InvariantCulture);
    public string InputError
    {
        get
        {
            var error = ErrorFor(nameof(FrequencyText));
            if (error.Length == 0) error = ErrorFor(nameof(GainText));
            return error.Length > 0 ? error : ErrorFor(nameof(QText));
        }
    }
    public bool HasError => InputError.Length > 0;
    public string ChangeSummary
    {
        get
        {
            if (HasError) return InputError;
            if (!TryBuild(out var band, out var error)) return error;
            var changes = new List<string>();
            if (band!.Frequency != _original?.Frequency) changes.Add($"{_original?.Frequency} → {band.Frequency} Hz");
            if (band.Gain != _original?.Gain) changes.Add(FormattableString.Invariant($"{_original?.Gain} → {band.Gain} dB"));
            if (band.Q != _original?.Q) changes.Add(FormattableString.Invariant($"FiiO Q {_original?.Q} → {band.Q}"));
            if (band.Filter != _original?.Filter) changes.Add(Filters.First(c => c.Value == band.Filter).Label);
            return string.Join("   ·   ", changes);
        }
    }
    protected override string ErrorFor(string property)
    {
        if (!Available) return "";
        return property switch
        {
            nameof(FrequencyText) when !int.TryParse(_frequencyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hz) || hz is < 20 or > 20000
                => "Enter a whole frequency from 20 to 20,000 Hz.",
            nameof(GainText) => GainError(_gainText),
            nameof(QText) when !double.TryParse(_qText, NumberStyles.Float, CultureInfo.InvariantCulture, out var q) || !double.IsFinite(q) || !IsValidQInput(q, _filter, _apo)
                => _apo && _filter is 1 or 2 ? "Enter a shelf Q that converts to 0.25–8 in FiiO units." : "Enter Q from 0.25 to 8 in steps of 0.01.",
            _ => ""
        };
    }
    internal static string GainError(string text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var gain) || !double.IsFinite(gain) || gain is < -12 or > 12)
            return "Enter a gain from −12 to +12 dB.";
        return Math.Abs(gain * 10 - Math.Round(gain * 10)) > 1e-8 ? "Enter gain in steps of 0.1 dB." : "";
    }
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
    internal void MovePoint(int frequency, double gain)
    {
        if (_frequency == frequency && _gain == gain) return;
        _frequency = frequency;
        _gain = gain;
        _frequencyText = frequency.ToString(CultureInfo.InvariantCulture);
        _gainText = gain.ToString(CultureInfo.InvariantCulture);
        Touch();
    }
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
    private void Touch() { Notify(nameof(InputError)); Notify(nameof(HasError)); Notify(nameof(IsDirty)); Notify(nameof(DeviceQ)); Notify(nameof(Frequency)); Notify(nameof(FrequencyText)); Notify(nameof(Gain)); Notify(nameof(GainText)); Notify(nameof(Filter)); Notify(nameof(QText)); Changed?.Invoke(); }
}

public sealed class SlotNameRow(byte slot) : Observable
{
    private string _name = "", _original = "";
    public byte Slot { get; } = slot;
    public string Label => $"USER{Slot - 159}";
    public bool Supported { get; private set; }
    public string Name { get => _name; set { _name = value ?? ""; Update(); } }
    public bool IsDirty => Supported && _name != _original;
    public string InputError => IsDirty && (_name.Length > 8 || _name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
        ? "Use up to 8 letters (A–Z), digits or underscores." : "";
    public bool HasError => InputError.Length > 0;
    public string ChangeSummary => HasError ? InputError : $"{Display(_original)}  →  {Display(_name)}";
    private static string Display(string name) => name.Length == 0 ? "(empty)" : name;
    protected override string ErrorFor(string property) => property == nameof(Name) ? InputError : "";
    public event Action? Changed;
    public void Read(string value) { _name = _original = value; Supported = true; Update(); }
    public void Unavailable() { Supported = false; _name = _original = ""; Update(); }
    public void Revert() => Name = _original;
    private void Update()
    {
        Notify(nameof(Name)); Notify(nameof(Supported)); Notify(nameof(IsDirty)); Notify(nameof(InputError)); Notify(nameof(HasError));
        Changed?.Invoke();
    }
}
