using System.IO;

namespace Melody.Control;

public sealed record PendingChange(string Section, string Title, string Detail, bool HasError, Action Undo);

public sealed partial class MainViewModel
{
    private bool _reviewOpen, _showResult;
    public bool ReviewOpen { get => _reviewOpen; set { _reviewOpen = value; Notify(); Notify(nameof(ReviewLabel)); Notify(nameof(FooterMessage)); } }
    public string ReviewLabel => ReviewOpen ? "Hide" : "Review";
    private List<PendingChange>? _pendingChanges;
    public IReadOnlyList<PendingChange> PendingChanges => _pendingChanges ??= CollectChanges().ToList();
    public bool SoundPending => PendingChanges.Any(c => c.Section == "Sound");
    public bool EqPending => PendingChanges.Any(c => c.Section == "Equalizer");
    public bool DevicePending => PendingChanges.Any(c => c.Section == "Device");
    public bool HasErrors => PendingChanges.Any(c => c.HasError);
    public bool OperationFailed { get; private set; }
    public bool ShowFooter => IsConnected || HasPending || NeedsRefresh || OperationFailed || _showResult;
    public bool CanSavePreset => CanInteract && !HasErrors && !Settings.Any(s => s.Definition.Command == 2 && s.Supported && s.Value > VolumeMaximum);
    public string MasterError => _masterSupported ? EqBandRow.GainError(MasterGainText) : "";
    protected override string ErrorFor(string property) => property == nameof(MasterGainText) ? MasterError : "";
    public string FooterMessage
    {
        get
        {
            if (IsBusy) return Status;
            if (NeedsRefresh) return "Some changes could not be verified. Read the device again before editing.";
            if (!IsConnected) return Status;
            var error = PendingChanges.FirstOrDefault(c => c.HasError);
            if (error != null) return $"{error.Title}: {error.Detail}";
            if (OperationFailed || _showResult) return Status;
            if (HasPending && !CanSavePreset) return "Apply the new volume range or choose a level within it before saving a preset.";
            if (ReviewOpen && HasPending) return "Undo individual edits or apply all changes.";
            return HasPending ? "Review your edits before sending them to Melody." : Status;
        }
    }

    private IEnumerable<PendingChange> CollectChanges()
    {
        foreach (var row in Settings.Where(s => s.IsDirty))
            yield return new(row.Definition.Section, row.Name, row.ChangeSummary, row.HasError, row.Revert);

        if (_localCurve)
        {
            // A local curve always replaces all ten bands and master gain as one unit.
            var invalid = Bands.FirstOrDefault(b => b.HasError);
            string detail = invalid != null ? $"Band {invalid.Number}: {invalid.InputError}"
                : MasterError.Length > 0 ? MasterError
                : $"Replace all 10 bands and set master gain to {MasterGainText} dB";
            yield return new("Equalizer", $"Save curve to {PresetName(_eqPreset)}", detail, invalid != null || MasterError.Length > 0, RevertCurve);
        }
        else
        {
            if (EqPresetDirty)
                yield return new("Equalizer", "EQ preset", $"{EqName}  →  {PresetName(_eqPreset)}", false, RevertCurve);

            foreach (var band in Bands.Where(b => b.IsDirty))
                yield return new("Equalizer", $"Band {band.Number}", band.ChangeSummary, band.HasError, band.Revert);

            if (MasterDirty)
            {
                string detail = MasterError.Length > 0 ? MasterError : EqPresetDirty ? $"{PresetName(_eqPreset)} · {MasterGainText} dB"
                    : FormattableString.Invariant($"{_masterOriginal}  →  {MasterGainText} dB");
                yield return new("Equalizer", "Master gain", detail, MasterError.Length > 0, () => MasterGain = _masterOriginal);
            }
        }
        foreach (var name in SlotNames.Where(n => n.IsDirty))
            yield return new("Equalizer", $"{name.Label} name", name.ChangeSummary, name.HasError, name.Revert);
    }

    public void ExportLog(string path)
    {
        File.WriteAllText(path, Log.ExportText());
        ShowResult($"Log exported to {Path.GetFileName(path)}.");
    }

    private void ShowResult(string message)
    {
        _showResult = true;
        Status = message;
        Notify(nameof(ShowFooter));
    }

    private void EditsChanged()
    {
        _showResult = false;
        AllChanged();
    }

    private void UpdatePresentation()
    {
        _pendingChanges = null;
        var volume = Settings.FirstOrDefault(s => s.Definition.Command == 2);
        volume?.SetMaximum(VolumeMaximum);
        if (ReviewOpen && !HasPending) ReviewOpen = false;
        Notify(nameof(PendingChanges)); Notify(nameof(SoundPending)); Notify(nameof(EqPending)); Notify(nameof(DevicePending));
        Notify(nameof(HasErrors)); Notify(nameof(CanSavePreset)); Notify(nameof(MasterError)); Notify(nameof(HasMasterGain));
        Notify(nameof(PreviewMasterGain));
        Notify(nameof(HasCurveEdits)); Notify(nameof(ShowCurve)); Notify(nameof(EqName)); Notify(nameof(ShowFooter));
        Notify(nameof(FooterMessage)); Notify(nameof(ConnectLabel)); Notify(nameof(ConnectionAction)); Notify(nameof(IsDisconnected)); Notify(nameof(OperationFailed));
    }
}
