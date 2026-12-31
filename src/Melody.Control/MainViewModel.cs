using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using Melody.Core;

namespace Melody.Control;

public enum ProductFinish { Walnut, Maple }

public sealed partial class MainViewModel : Observable
{
    private MelodyClient? _client;
    private readonly IMelodyConnectionFactory _connectionFactory;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _busy, _connected, _localCurve, _apoQ, _refreshRequired, _masterPending;
    private int _eqPreset = 240, _eqOriginal = 240;
    private int _targetSlot = 160, _masterOwner = 240;
    private double _masterGain, _masterOriginal;
    private string _masterGainText = "0";
    private bool _eqSupported, _masterSupported, _bandCommandsSupported;
    private string _status = "Connect your Melody to read its settings.", _version = "—", _sampleRate = "—";
    private readonly string _preferencesPath;
    public DiagnosticLog Log { get; } = new();
    public ObservableCollection<SettingRow> Settings { get; } = [];
    public ObservableCollection<EqBandRow> Bands { get; } = [];
    public ObservableCollection<SlotNameRow> SlotNames { get; } = [];
    public IEnumerable<SettingRow> OutputSettings => SoundSettings.Where(s => s.Definition.Command is 2 or 12 or 4 or 7);
    public IEnumerable<SettingRow> ProcessingSettings => SoundSettings.Except(OutputSettings);
    public IEnumerable<SettingRow> SoundSettings => Settings.Where(s => s.Definition.Section == "Sound");
    public IEnumerable<SettingRow> DeviceSettings => Settings.Where(s => s.Definition.Section == "Device");
    public Choice[] EqPresets => DeviceProfile.EqPresets;
    public Choice[] UserSlots => [new(160, "USER1"), new(161, "USER2"), new(162, "USER3")];
    public int TargetSlot
    {
        get => _targetSlot;
        set
        {
            if (!IsUserSlot(value) || value == _targetSlot) return;
            _targetSlot = value;
            if (_localCurve)
            {
                _eqPreset = value;
                _masterOwner = value;
                Notify(nameof(EqPreset));
            }
            Notify(); EditsChanged();
        }
    }
    public bool IsBusy { get => _busy; private set { _busy = value; Notify(); AllChanged(); } }
    public bool IsConnected { get => _connected; private set { _connected = value; Notify(); AllChanged(); } }
    public bool CanInteract => IsConnected && !IsBusy && !_refreshRequired;
    public bool CanConnect => !IsBusy;
    public bool CanApply => CanDiscard && !HasErrors;
    public bool CanDiscard => CanInteract && HasPending;
    public bool HasPending => PendingCount > 0;
    public bool NeedsRefresh => _refreshRequired;
    public string ConnectionLabel => NeedsRefresh ? "Check connection" : IsConnected ? "Connected" : IsBusy ? "Connecting…" : "Disconnected";
    public string ConnectLabel => IsConnected ? "Refresh" : "Connect";
    public bool IsDisconnected => !IsConnected;
    public string ConnectionAction => IsBusy && IsDisconnected ? "Connecting…" : "Connect device";
    public string ConnectionDetail => IsConnected ? $"Firmware {FirmwareVersion}  ·  USB 2972:0126" : "Connect via USB, then select Connect.";
    public string FirmwareVersion { get => _version; private set { _version = value; Notify(); Notify(nameof(ConnectionDetail)); } }
    public string SampleRate { get => _sampleRate; private set { _sampleRate = value; Notify(); } }
    public string Status { get => _status; private set { _status = value; Notify(); Notify(nameof(FooterMessage)); } }
    public string LogText => Log.Text;
    public string VolumeSummary
    {
        get
        {
            var volume = Settings.First(s => s.Definition.Command == 2);
            var mode = Settings.First(s => s.Definition.Command == 12);
            if (!volume.Supported) return "—";
            return mode.Supported ? $"{volume.Original} / {(mode.Original == 0 ? 60 : 120)}" : $"{volume.Original}";
        }
    }
    public string GainSummary => Summary(4);
    public string UsbSummary => Summary(32);
    private string Summary(byte command) { var row = Settings.First(s => s.Definition.Command == command); return row.Supported && row.Original.HasValue ? row.Options.FirstOrDefault(c => c.Value == row.Original)?.Label ?? row.Original.ToString()! : "—"; }
    public int VolumeMaximum => Settings.First(s => s.Definition.Command == 12) is { Supported: true, Value: 0 } ? 60 : 120;
    public int PendingCount => PendingChanges.Count;
    public string PendingSummary => PendingCount == 0 ? "No pending changes" : $"{PendingCount} pending change{(PendingCount == 1 ? "" : "s")}";
    public int EqPreset { get => _eqPreset; set { if (_localCurve || value == _eqPreset) return; _eqPreset = value; Notify(); EditsChanged(); } }
    public bool EqPresetDirty => _eqSupported && _eqPreset != _eqOriginal;
    public bool EqSupported => _eqSupported;
    public bool EqCanSelect => CanInteract && _eqSupported && !HasCurveEdits;
    public double MasterGain
    {
        get => _masterGain;
        set
        {
            _masterGain = value;
            _masterGainText = value.ToString(CultureInfo.InvariantCulture);
            _masterPending = _masterSupported && value != _masterOriginal;
            _masterOwner = _eqPreset;
            Notify(); Notify(nameof(MasterGainText)); EditsChanged();
        }
    }
    public string MasterGainText
    {
        get => _masterGainText;
        set
        {
            _masterGainText = value ?? "";
            if (double.TryParse(_masterGainText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                _masterGain = parsed;
                _masterPending = _masterSupported && parsed != _masterOriginal;
                _masterOwner = _eqPreset;
            }
            Notify(); Notify(nameof(MasterGain)); Notify(nameof(MasterDirty)); EditsChanged();
        }
    }
    public bool TryBuildMaster(out double value, out string error)
    {
        value = _masterGain; error = "";
        if (double.TryParse(_masterGainText, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        if (string.Equals(_masterGainText.Trim(), "NaN", StringComparison.OrdinalIgnoreCase)) { value = double.NaN; return true; }
        error = "Enter a valid master gain.";
        return false;
    }
    public bool MasterDirty => _masterSupported && (!TryBuildMaster(out _, out _) || _masterPending || _masterGain != _masterOriginal);
    public bool HasEqData => Bands.All(b => b.Available);
    public bool EqEditable => CanCreateCurve && IsUserSlot(_eqPreset) && ShowCurve;
    public bool MasterEditable => EqEditable && _masterSupported;
    public bool CanCopyCurve => CanCreateCurve && ShowCurve && !_localCurve && !Bands.Any(b => b.HasError) && MasterError.Length == 0;
    public bool CanCreateCurve => CanInteract && _eqSupported && _masterSupported && _bandCommandsSupported;
    public bool ShowCurve => _eqSupported && _eqPreset != 240 && HasEqData && (!EqPresetDirty || _localCurve);
    public bool HasCurveEdits => _localCurve || MasterDirty || Bands.Any(b => b.IsDirty);
    public bool HasMasterGain => _masterSupported;
    public double PreviewMasterGain => !_masterSupported ? 0 : MasterError.Length == 0 ? _masterGain : double.NaN;
    public string EqName => _eqSupported ? PresetName(_eqOriginal) : "Unavailable";
    private string PresetName(int value) => EqPresets.FirstOrDefault(c => c.Value == value)?.Label ?? value.ToString();
    public string EqHint => !IsConnected ? "Connect your Melody to see its EQ presets and user slots."
        : !_eqSupported ? "Melody did not return a preset. Refresh to try again."
        : _localCurve ? $"Apply changes will replace the curve in {PresetName(_eqPreset)}. Choose another slot below to change the destination."
        : EqPresetDirty ? _eqPreset == 240 ? "Apply changes to turn off the equalizer." : $"Apply changes to load the bands for {PresetName(_eqPreset)}."
        : !_masterSupported || !_bandCommandsSupported ? "Some EQ controls are unavailable. Refresh to read them again."
        : _eqPreset == 240 ? "Choose a preset and apply it to load its bands, or start a flat curve in a user slot."
        : !HasEqData ? "This preset has no active bands. Choose another preset or start a flat curve."
        : HasCurveEdits ? $"Apply or undo your edits to {EqName} before switching presets."
        : IsUserSlot(_eqPreset) ? $"Edit the bands below. Apply changes saves the curve to {EqName}."
        : "Factory presets are read-only. Copy this curve to a user slot to edit it.";
    public string EqReadSummary => _eqSupported ? $"On device: {EqName}" : "Preset unavailable";
    private readonly Func<ProductFinish?> _readWindowsFinish;
    private ProductFinish _manualFinish, _finish;
    private bool _followWindowsTheme = true;
    public bool FollowWindowsTheme
    {
        get => _followWindowsTheme;
        set
        {
            if (_followWindowsTheme == value) return;
            _followWindowsTheme = value;
            Notify();
            RefreshTheme();
            SavePreferences();
        }
    }

    private static ProductFinish? ReadWindowsFinish()
    {
        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        try
        {
            return Microsoft.Win32.Registry.GetValue(key, "AppsUseLightTheme", null) switch
            {
                0 => ProductFinish.Walnut,
                1 => ProductFinish.Maple,
                _ => null
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public void RefreshTheme()
    {
        var next = FollowWindowsTheme ? _readWindowsFinish() ?? _manualFinish : _manualFinish;
        if (_finish == next) return;
        _finish = next;
        Notify(nameof(Finish)); Notify(nameof(IsWalnut)); Notify(nameof(IsMaple));
    }

    public ProductFinish Finish
    {
        get => _finish;
        set
        {
            if (FollowWindowsTheme || value == _manualFinish) return;
            _manualFinish = value;
            RefreshTheme();
            SavePreferences();
        }
    }
    public bool IsWalnut { get => Finish == ProductFinish.Walnut; set { if (value) Finish = ProductFinish.Walnut; } }
    public bool IsMaple { get => Finish == ProductFinish.Maple; set { if (value) Finish = ProductFinish.Maple; } }
    private bool _showDiagnostics;
    public bool ShowDiagnostics
    {
        get => _showDiagnostics;
        set
        {
            if (_showDiagnostics == value) return;
            _showDiagnostics = value;
            Notify();
            SavePreferences();
        }
    }
    public string PreferenceError { get; private set; } = "";
    private void SavePreferences()
    {
        try
        {
            var preferences = new { EqualizerApoQDisplay = UseApoQ, Theme = _manualFinish.ToString(), FollowWindowsTheme, ShowDiagnostics };
            File.WriteAllText(_preferencesPath, JsonSerializer.Serialize(preferences, new JsonSerializerOptions { WriteIndented = true }));
            PreferenceError = "";
        }
        catch (Exception error)
        {
            PreferenceError = "Preferences apply for this session only. Check that the app folder is writable.";
            Log.Write($"Could not save app preferences: {error.Message}");
        }
        Notify(nameof(PreferenceError));
    }
    public bool UseApoQ
    {
        get => _apoQ;
        set
        {
            if (value == _apoQ) return;
            _apoQ = value;
            foreach (var band in Bands) band.SetConvention(value);
            Notify(); Notify(nameof(QColumnTitle));
            SavePreferences();
            Log.Write($"Q display: {(value ? "EqualizerAPO shelf compatibility" : "FiiO native")}. No device writes performed.");
            AllChanged();
        }
    }
    public string QColumnTitle => _apoQ ? "Q · APO" : "Q · FiiO";

    public MainViewModel(IMelodyConnectionFactory? connectionFactory = null, string? preferencesPath = null,
        Func<ProductFinish?>? readWindowsFinish = null)
    {
        _readWindowsFinish = readWindowsFinish ?? ReadWindowsFinish;
        _connectionFactory = connectionFactory ?? new WindowsMelodyConnectionFactory();
        _preferencesPath = preferencesPath ?? Path.Combine(AppContext.BaseDirectory, "Melody.settings.json");
        foreach (var definition in DeviceProfile.Settings) { var row = new SettingRow(definition); row.Changed += EditsChanged; Settings.Add(row); }
        for (int i = 0; i < 10; i++) { var row = new EqBandRow(i); row.Changed += EditsChanged; Bands.Add(row); }
        foreach (byte slot in new byte[] { 160, 161, 162 }) { var row = new SlotNameRow(slot); row.Changed += EditsChanged; SlotNames.Add(row); }
        try
        {
            if (File.Exists(_preferencesPath))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(_preferencesPath));
                if (document.RootElement.TryGetProperty("Theme", out var finish) && finish.ValueKind == JsonValueKind.String &&
                    Enum.TryParse<ProductFinish>(finish.GetString(), out var savedFinish) && Enum.IsDefined(savedFinish))
                    _manualFinish = savedFinish;
                if (document.RootElement.TryGetProperty(nameof(FollowWindowsTheme), out var follow))
                    _followWindowsTheme = follow.ValueKind != JsonValueKind.False;
                _showDiagnostics = document.RootElement.TryGetProperty(nameof(ShowDiagnostics), out var diagnostics)
                    && diagnostics.ValueKind == JsonValueKind.True;
                _apoQ = document.RootElement.TryGetProperty("EqualizerApoQDisplay", out var property) && property.GetBoolean();
                foreach (var band in Bands) band.SetConvention(_apoQ);
            }
        }
        catch (Exception e) { Log.Write($"Could not read app preferences: {e.Message}"); }
        RefreshTheme();
        Log.Write("Melody Control started. Changes are staged until Apply.");
    }

    public async Task RunAsync(string action, Func<Task> work, bool showErrors = true)
    {
        if (IsBusy) return;
        _showResult = false; IsBusy = true; OperationFailed = false; Status = action;
        try { await work(); }
        catch (OperationCanceledException)
        {
            OperationFailed = true;
            Status = _refreshRequired
                ? "Operation interrupted after a device write may have started. Read the device to check its current state."
                : "Operation cancelled. Read the device again to check its current state.";
        }
        catch (Exception e)
        {
            Log.Write($"ERROR: {e}");
            OperationFailed = true;
            Status = e.Message;
            if (e is IOException or TimeoutException) Log.Write("Earlier verified changes remain applied. Unverified values remain pending; refresh before retrying.");
            if (showErrors) MessageBox.Show(e.Message, "Melody Control", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { IsBusy = false; }
    }

    public async Task ConnectAsync()
    {
        await DisconnectInternalAsync();
        _client = await _connectionFactory.ConnectAsync(Log, _lifetime.Token);
        if (_client is null) { OperationFailed = true; Status = "No Melody found. Check the USB cable and try again."; return; }
        try
        {
            FirmwareVersion = await _client.GetVersionAsync(_lifetime.Token);
            IsConnected = true;
            await ReadAllAsync();
            if (!IsConnected) throw new IOException("Melody disconnected before its initial settings read completed.");
            _refreshRequired = false;
            OperationFailed = false;
            AllChanged();
            Status = "Edits stay on this PC until you apply them.";
        }
        catch { await DisconnectInternalAsync(); throw; }
    }

    public async Task ReadAllAsync()
    {
        var client = RequireClient();
        foreach (var row in Settings.OrderBy(s => s.Definition.Command == 12 ? 0 : 1))
        {
            try
            {
                var value = await client.GetSettingAsync(row.Definition.Command, _lifetime.Token);
                row.Definition.Validate(value);
                row.Read(value);
            }
            catch (Exception e) when (e is InvalidDataException or TimeoutException or ArgumentOutOfRangeException) { row.Unavailable("Unavailable · " + e.Message); Log.Write($"{row.Name}: {e.Message}"); }
        }
        await ReadEqAsync();
        foreach (var name in SlotNames)
            try { name.Read(await client.GetSlotNameAsync(name.Slot, _lifetime.Token)); }
            catch (Exception e) when (e is InvalidDataException or TimeoutException) { name.Unavailable(); Log.Write($"{name.Label} name: {e.Message}"); }
        await PollAsync(); AllChanged();
    }
    private async Task ReadEqAsync()
    {
        var client = RequireClient(); _localCurve = false; _masterPending = false; _masterOwner = _eqPreset;
        try
        {
            var value = await client.GetSettingAsync(22, _lifetime.Token);
            if (!EqPresets.Any(x => x.Value == value)) throw new InvalidDataException("Unknown EQ preset returned by Melody.");
            _eqOriginal = _eqPreset = value; _eqSupported = true; _masterOwner = _eqPreset;
            if (IsUserSlot(value)) { _targetSlot = value; Notify(nameof(TargetSlot)); }
        }
        catch (Exception e) when (e is InvalidDataException or TimeoutException) { _eqSupported = false; Log.Write(e.Message); }
        try
        {
            _masterOriginal = _masterGain = await client.GetMasterGainAsync(_lifetime.Token);
            Protocol.GainPayload(_masterGain);
            _masterGainText = _masterGain.ToString(CultureInfo.InvariantCulture);
            _masterSupported = true; _masterPending = false; _masterOwner = _eqPreset;
        }
        catch (Exception e) when (e is InvalidDataException or TimeoutException or ArgumentOutOfRangeException) { _masterSupported = false; Log.Write(e.Message); }
        _bandCommandsSupported = true;
        foreach (var band in Bands)
            try { band.Read(await client.GetBandAsync(band.Index, _lifetime.Token)); }
            catch (Exception e) when (e is InvalidDataException or TimeoutException)
            {
                if (e is TimeoutException || !e.Message.StartsWith("Device returned an inactive EQ band", StringComparison.Ordinal)) _bandCommandsSupported = false;
                band.Unavailable(); Log.Write($"Band {band.Number}: {e.Message}");
            }
        Notify(nameof(EqPreset)); Notify(nameof(MasterGain)); Notify(nameof(MasterGainText)); AllChanged();
    }
    public async Task PollAsync()
    {
        if (_client is null || !IsConnected) return;
        try
        {
            var rate = await _client.GetSettingAsync(9, _lifetime.Token);
            SampleRate = rate < DeviceProfile.SampleRates.Length ? DeviceProfile.SampleRates[rate] : $"Unknown format ({rate})";
        }
        catch (InvalidDataException e)
        {
            SampleRate = "Unavailable";
            Log.Write($"Sample-rate status: {e.Message}");
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            Log.Write($"Connection status: {e.Message}");
            await DisconnectInternalAsync(preservePending: true); OperationFailed = true; Status = "Melody disconnected or stopped responding. Reconnect and select Connect.";
        }
    }
    public async Task PollQuietlyAsync()
    {
        if (!CanInteract) return;
        IsBusy = true;
        try { await PollAsync(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception e) { Log.Write($"Status poll: {e.Message}"); }
        finally { IsBusy = false; }
    }
    private MelodyClient RequireClient() => _client ?? throw new IOException("Connect to Melody first.");
    private static bool IsUserSlot(int value) => value is >= 160 and <= 162;

    public void NewCurve(bool copy)
    {
        if (!CanCreateCurve) return;
        if (copy && !CanCopyCurve)
            throw new InvalidDataException("Apply the staged preset selection before copying its curve.");
        var values = copy ? Bands.Select(b => b.TryBuild(out var value, out var error) ? value! : throw new InvalidDataException(error)).ToArray()
            : EqBand.FlatCurve();
        StageCurve(values, copy ? _masterGain : 0);
    }

    public void ImportCurve(EqImport curve)
    {
        if (!CanCreateCurve) throw new InvalidOperationException("Connect to a Melody with editable EQ before importing.");
        StageCurve(curve.Bands, curve.MasterGain);
    }

    private void StageCurve(EqBand[] values, double masterGain)
    {
        Protocol.ValidateSlot(TargetSlot);
        Protocol.GainPayload(masterGain);
        if (values.Length != Bands.Count || values.Where((b, i) => b.Index != i).Any())
            throw new InvalidDataException("A curve must contain ten bands in slot order.");
        foreach (var value in values) value.Validate();
        _masterGain = masterGain;
        _masterGainText = masterGain.ToString(CultureInfo.InvariantCulture);
        _masterPending = _masterSupported && _masterGain != _masterOriginal;
        _masterOwner = TargetSlot;
        _localCurve = true; _eqPreset = TargetSlot;
        for (int i = 0; i < 10; i++) Bands[i].Stage(values[i]);
        Notify(nameof(EqPreset)); Notify(nameof(MasterGain)); Notify(nameof(MasterGainText)); AllChanged();
        Status = "Local curve staged. Review the target slot and parameters, then Apply.";
    }

    public async Task ApplyAsync()
    {
        var client = RequireClient();
        if (_refreshRequired) throw new InvalidDataException("Read the device again before applying changes.");
        var scalarChanges = Settings.Where(s => s.IsDirty).OrderBy(s => s.Definition.Command == 12 ? 0 : s.Definition.Disruptive ? 2 : 1).ToArray();
        foreach (var row in scalarChanges)
        {
            if (!row.TryBuild(out var parsed, out var error)) throw new InvalidDataException($"{row.Name}: {error}");
            row.Definition.Validate(parsed, VolumeMaximum);
        }
        foreach (var row in SlotNames.Where(n => n.IsDirty)) Protocol.NamePayload(row.Slot, row.Name);
        bool bandsChanged = _localCurve || Bands.Any(b => b.IsDirty), masterChanged = MasterDirty;
        if (bandsChanged && (!_eqSupported || !_bandCommandsSupported || !_masterSupported))
            throw new InvalidDataException("Read supported EQ band and master-gain controls before applying a curve.");
        if (bandsChanged && EqPresetDirty && !_localCurve) throw new InvalidDataException("Revert band edits before selecting a different preset, or copy the curve to a user slot.");
        if (masterChanged && !_localCurve && _masterOwner != _eqPreset)
            throw new InvalidDataException("Revert the pending master-gain edit before selecting a different preset, or apply the preset selection first.");
        if (masterChanged && !TryBuildMaster(out _, out var masterError)) throw new InvalidDataException(masterError);
        if ((bandsChanged || masterChanged) && !IsUserSlot(_eqPreset)) throw new InvalidDataException("Choose a user slot for an edited EQ curve.");
        EqBand[] desiredBands = bandsChanged ? Bands.Select(b => b.TryBuild(out var band, out var error) ? band! : throw new InvalidDataException(error)).ToArray() : [];
        double desiredMaster = _masterGain;
        if (masterChanged || bandsChanged) Protocol.GainPayload(desiredMaster);
        bool writesStarted = false;
        bool volumeChanged = scalarChanges.Any(s => s.Definition.Command == 2);
        try
        {
            foreach (var row in scalarChanges.Where(s => s.Definition.Command != 32))
            {
                Status = $"Applying {row.Name}…";
                writesStarted = true;
                await client.SetSettingVerifiedAsync(row.Definition.Command, row.Value, _lifetime.Token);
                row.Read(row.Value);
            }
            if (EqPresetDirty)
            {
                Status = "Selecting EQ preset…";
                writesStarted = true;
                await client.SetSettingVerifiedAsync(22, _eqPreset, _lifetime.Token);
                _eqOriginal = _eqPreset;
                if (!bandsChanged)
                {
                    await ReadEqAsync();
                    if (masterChanged)
                    {
                        _masterGain = desiredMaster;
                        _masterPending = true;
                        _masterOwner = _eqPreset;
                        _masterGainText = desiredMaster.ToString(CultureInfo.InvariantCulture);
                        Notify(nameof(MasterGain)); Notify(nameof(MasterGainText));
                    }
                }
            }
            if (bandsChanged)
            {
                Status = "Writing user EQ curve…";
                writesStarted = true;
                foreach (var band in desiredBands) await client.SetBandVerifiedAsync(band, _lifetime.Token);
            }
            if (masterChanged || bandsChanged)
            {
                writesStarted = true;
                await client.SetMasterGainVerifiedAsync(desiredMaster, _lifetime.Token);
            }
            if (bandsChanged || masterChanged)
            {
                Status = "Saving and verifying user EQ slot…";
                writesStarted = true;
                await client.SaveEqAsync((byte)_eqPreset, _lifetime.Token);
                foreach (var expected in desiredBands)
                {
                    var actual = await client.GetBandAsync(expected.Index, _lifetime.Token);
                    if (actual != expected) throw new IOException($"Saved EQ band {expected.Index + 1} did not verify.");
                }
                if (await client.GetSettingAsync(22, _lifetime.Token) != _eqPreset) throw new IOException("Saved EQ preset selection did not verify.");
                if (Math.Abs(await client.GetMasterGainAsync(_lifetime.Token) - desiredMaster) > 1e-8)
                    throw new IOException("Saved EQ master gain did not verify. The requested value remains pending.");
                await ReadEqAsync();
            }
            foreach (var row in SlotNames.Where(s => s.IsDirty))
            {
                writesStarted = true;
                await client.SetSlotNameVerifiedAsync(row.Slot, row.Name, _lifetime.Token);
                row.Read(row.Name);
            }
            var usb = scalarChanges.SingleOrDefault(s => s.Definition.Disruptive);
            if (usb is not null)
            {
                int desired = usb.Value;
                Status = "Changing USB mode. Waiting for Melody…";
                writesStarted = true;
                try { await client.RequestAsync(Operation.Set, 32, [(byte)desired], _lifetime.Token); }
                catch (Exception error) when (error is IOException or TimeoutException)
                {
                    Log.Write($"USB mode write not confirmed: {error.Message}");
                }
                await DisconnectInternalAsync();
                bool usbModeVerified = false;
                for (int i = 0; i < 12; i++)
                {
                    await Task.Delay(600, _lifetime.Token);
                    try
                    {
                        await ConnectAsync();
                        if (!IsConnected) continue;
                        if (Settings.Single(s => s.Definition.Disruptive).Original != desired)
                            throw new IOException("USB mode did not verify after reconnecting.");
                        usbModeVerified = true;
                        break;
                    }
                    catch (Exception error) when (error is IOException or TimeoutException)
                    {
                        Log.Write($"USB reconnect attempt {i + 1}: {error.Message}");
                        await DisconnectInternalAsync();
                    }
                }
                if (!usbModeVerified) throw new IOException("USB mode was sent but could not be verified. Reconnect Melody and select Connect to read its current mode.");
            }
            else if (scalarChanges.Any(s => s.Definition.Command == 12) && !volumeChanged)
            {
                var volume = Settings.Single(s => s.Definition.Command == 2);
                try
                {
                    var actual = await client.GetSettingAsync(2, _lifetime.Token);
                    volume.Definition.Validate(actual, VolumeMaximum);
                    volume.Read(actual);
                }
                catch (Exception error) when (error is IOException or TimeoutException or InvalidDataException or ArgumentOutOfRangeException)
                {
                    volume.Unavailable("Unavailable · " + error.Message);
                    Log.Write($"Optional volume refresh after a mode change failed: {error.Message}");
                }
            }
            _refreshRequired = false;
            AllChanged(); Status = "Applied changes verified by readback."; Log.Write(Status);
        }
        catch (Exception) when (writesStarted)
        {
            _refreshRequired = true;
            AllChanged();
            throw;
        }
    }

    public void Revert()
    {
        if (_refreshRequired)
        {
            Status = "Read the device to verify its current settings before discarding pending edits.";
            return;
        }
        OperationFailed = false;
        foreach (var row in Settings) row.Revert();
        foreach (var row in SlotNames) row.Revert();
        RevertCurve();
        Status = "Edits discarded. Device settings are unchanged.";
    }
    private void RevertCurve()
    {
        foreach (var row in Bands) row.Revert();
        _localCurve = false; _eqPreset = _eqOriginal; _masterGain = _masterOriginal; _masterGainText = _masterOriginal.ToString(CultureInfo.InvariantCulture);
        _masterPending = false; _masterOwner = _eqOriginal;
        Notify(nameof(EqPreset)); Notify(nameof(MasterGain)); Notify(nameof(MasterGainText)); AllChanged();
    }
    public void LoadPreset(string path)
    {
        if (!IsConnected) throw new IOException("Read your Melody before loading a preset.");
        if (_refreshRequired) throw new InvalidDataException("Read the device before loading a preset.");
        var document = PresetDocument.Load(path);
        var unavailable = document.Settings.Keys.Where(k => !Settings.Single(s => s.Definition.Command == k).Supported).ToArray();
        if (unavailable.Length != 0) throw new InvalidDataException("This device has unread or unsupported settings in the preset. Read the device again before loading it.");
        // Validate the entire import before mutating any staged values. A preset must
        // never enable commands that device reads did not establish as supported.
        int target = document.EqPreset ?? _eqPreset;
        bool userCurve = IsUserSlot(target);
        bool hasCurve = document.Bands is not null || document.MasterGain.HasValue;
        if (document.EqPreset.HasValue && !_eqSupported || hasCurve && !_eqSupported)
            throw new InvalidDataException("This device has not returned a supported EQ selection. Read it again before loading EQ settings.");
        if (hasCurve && (!_masterSupported || document.Bands is not null && !_bandCommandsSupported))
            throw new InvalidDataException("This preset requires EQ band or master-gain controls that have not been verified on this device.");
        if (hasCurve && !userCurve && !document.EqPreset.HasValue)
            throw new InvalidDataException("Select a user EQ slot before importing curve parameters without a preset selection.");
        if (document.Bands is not null && userCurve && !document.MasterGain.HasValue && _masterOwner != target)
            throw new InvalidDataException("This preset contains bands without a master gain for a slot that does not own the pending master. Include master gain in the preset or apply the slot selection first.");
        if (document.SlotNames is not null && document.SlotNames.Keys.Any(slot => !SlotNames.Single(s => s.Slot == slot).Supported))
            throw new InvalidDataException("This preset contains a slot name that has not been read from the device.");
        if (document.EqPreset.HasValue && target != _eqPreset && document.Bands is null && (Bands.Any(b => b.IsDirty) || MasterDirty || _localCurve))
            throw new InvalidDataException("Discard the pending EQ curve before loading a different EQ selection.");
        int volumeMode = document.Settings.GetValueOrDefault((byte)12, Settings.Single(s => s.Definition.Command == 12).Value);
        if (document.Settings.TryGetValue(2, out int volume))
            Settings.Single(s => s.Definition.Command == 2).Definition.Validate(volume, volumeMode == 0 ? 60 : 120);
        foreach (var (command, value) in document.Settings) Settings.Single(s => s.Definition.Command == command).Value = value;
        if (document.EqPreset.HasValue) _eqPreset = document.EqPreset.Value;
        if (document.Bands is not null && userCurve)
        {
            _localCurve = true;
            _targetSlot = target; Notify(nameof(TargetSlot));
            foreach (var band in document.Bands) Bands[band.Index].Stage(band);
        }
        if (document.MasterGain.HasValue && userCurve)
        {
            _masterGain = Math.Round(document.MasterGain.Value, 1, MidpointRounding.AwayFromZero);
            _masterGainText = _masterGain.ToString(CultureInfo.InvariantCulture);
            _masterPending = _masterSupported && (target != _eqOriginal || _masterGain != _masterOriginal);
            _masterOwner = _eqPreset;
        }
        if (document.SlotNames is not null)
            foreach (var (slot, name) in document.SlotNames) SlotNames.Single(s => s.Slot == slot).Name = name;
        Notify(nameof(EqPreset)); Notify(nameof(MasterGain)); Notify(nameof(MasterGainText)); AllChanged();
        var message = HasPending ? $"Loaded “{document.Name}”. Review the edits before applying." : "The preset matches the current device settings.";
        if (hasCurve && !userCurve) message += " Melody manages factory and inactive curves. Only the selection was staged.";
        ShowResult(message);
        Log.Write($"Staged local preset {Path.GetFileName(path)}. No writes performed.");
    }
    public void SavePreset(string path)
    {
        if (_refreshRequired) throw new InvalidDataException("Read the device before saving a preset.");
        if (_masterSupported && !TryBuildMaster(out _, out var masterError)) throw new InvalidDataException(masterError);
        foreach (var row in Settings.Where(s => s.Supported))
            if (!row.TryBuild(out _, out var error)) throw new InvalidDataException($"{row.Name}: {error}");
        int volumeMax = VolumeMaximum;
        foreach (var row in Settings.Where(s => s.Supported))
        {
            if (!row.TryBuild(out var value, out var error)) throw new InvalidDataException($"{row.Name}: {error}");
            row.Definition.Validate(value, volumeMax);
        }
        foreach (var name in SlotNames.Where(s => s.Supported)) Protocol.NamePayload(name.Slot, name.Name);
        var settings = Settings.Where(s => s.Supported).ToDictionary(s => s.Definition.Command, s => s.Value);
        bool userCurve = IsUserSlot(_eqPreset);
        bool curveBelongsToSelection = !EqPresetDirty || _localCurve;
        if (!curveBelongsToSelection && Bands.Any(b => b.IsDirty))
            throw new InvalidDataException("Discard the old band's edits or copy the curve to a user slot before exporting a different preset selection.");
        if (MasterDirty && !curveBelongsToSelection && _masterOwner != _eqPreset)
            throw new InvalidDataException("Revert the pending master-gain edit or apply the staged preset selection before exporting a different preset.");
        var bands = HasEqData && userCurve && curveBelongsToSelection ? Bands.Select(b => b.TryBuild(out var value, out var error) ? value! : throw new InvalidDataException(error)).ToArray() : null;
        var master = _masterSupported && userCurve && (curveBelongsToSelection || MasterDirty && _masterOwner == _eqPreset) ? _masterGain : (double?)null;
        var document = new PresetDocument(1, DeviceProfile.Model, Path.GetFileNameWithoutExtension(path), settings, _eqSupported ? _eqPreset : null, master, bands, SlotNames.Where(s => s.Supported).ToDictionary(s => s.Slot, s => s.Name));
        document.Save(path);
        ShowResult($"Preset saved to {Path.GetFileName(path)}.");
    }
    public async Task ResetAsync()
    {
        var client = RequireClient();
        try { await client.FactoryResetAsync(_lifetime.Token); }
        catch (Exception error) when (error is IOException or TimeoutException)
        {
            await DisconnectInternalAsync();
            _refreshRequired = true;
            AllChanged();
            Status = "Factory-reset command may have been sent, but delivery was not confirmed. Reconnect and select Connect to read the device.";
            throw new IOException(Status, error);
        }
        await DisconnectInternalAsync(); ShowResult("Factory-reset command sent. Reconnect Melody to check its settings.");
    }
    private async Task DisconnectInternalAsync(bool preservePending = false)
    {
        IsConnected = false;
        var client = _client; _client = null;
        if (client is not null) await client.DisposeAsync();
        if (!preservePending)
        {
            foreach (var row in Settings) row.Unavailable("Not read");
            foreach (var row in Bands) row.Unavailable();
            foreach (var row in SlotNames) row.Unavailable();
            _eqSupported = _masterSupported = _bandCommandsSupported = _localCurve = false;
            _masterPending = false;
            _refreshRequired = false;
        }
        FirmwareVersion = "—"; SampleRate = "—"; AllChanged();
    }
    public async Task ShutdownAsync() { await _lifetime.CancelAsync(); await DisconnectInternalAsync(); _lifetime.Dispose(); }
    public void UpdateLog() => Notify(nameof(LogText));
    public void OpenOfficialUpdater() => Process.Start(new ProcessStartInfo("https://fiiocontrol.fiio.com/") { UseShellExecute = true });
    public string CaptureSummary() => $"Connection: {ConnectionLabel}\nFirmware: {FirmwareVersion}\nFormat: {SampleRate}\nSupported controls: {Settings.Count(s => s.Supported)}/{Settings.Count}\nEQ data: {HasEqData}\nPending: {PendingCount}\nStatus: {Status}\n\n{Log.ExportText()}";
    private void AllChanged()
    {
        UpdatePresentation();
        foreach (var property in new[] { nameof(CanInteract), nameof(CanConnect), nameof(CanApply), nameof(CanDiscard), nameof(HasPending), nameof(NeedsRefresh), nameof(ConnectionLabel), nameof(ConnectionDetail), nameof(VolumeSummary), nameof(GainSummary), nameof(UsbSummary), nameof(VolumeMaximum), nameof(PendingCount), nameof(PendingSummary), nameof(EqPresetDirty), nameof(EqSupported), nameof(EqCanSelect), nameof(MasterDirty), nameof(HasEqData), nameof(EqEditable), nameof(MasterEditable), nameof(CanCopyCurve), nameof(CanCreateCurve), nameof(EqHint), nameof(EqReadSummary) }) Notify(property);
    }
}
