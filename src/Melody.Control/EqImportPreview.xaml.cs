using System.Windows;
using Melody.Core;

namespace Melody.Control;

public partial class EqImportPreview : Window
{
    internal static bool ShowForImport(Window owner, MainViewModel model, EqImport curve, string fileName)
    {
        if (!model.CanCreateCurve) throw new InvalidOperationException("Connect to a Melody with editable EQ before importing.");
        var preview = new EqImportPreview(curve, fileName, model.TargetSlot, model.HasCurveEdits || model.EqPresetDirty)
        { Owner = owner };
        if (preview.ShowDialog() != true) return false;
        model.ImportCurve(curve);
        return true;
    }

    public EqImportPreview(EqImport curve, string fileName, int slot, bool replacingEdits)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Heading.Text = $"Preview import to USER{slot - 159}";
        FileLabel.Text = fileName;
        var warnings = new List<string>();
        if (curve.HasLimits) warnings.Add("Some values were capped at device limits. Review the adjustments below.");
        if (replacingEdits) warnings.Add("Staging replaces your pending EQ selection and curve. Other edits stay pending.");
        if (warnings.Count == 0) Warning.Visibility = Visibility.Collapsed;
        else Warning.Text = string.Join(Environment.NewLine, warnings);
        Summary.Text = FormattableString.Invariant($"Estimated response at 48 kHz  ·  Master gain {curve.MasterGain} dB");
        Details.Text = $"Active filters   {curve.ActiveCount}       Skipped (OFF)   {curve.SkippedCount}       Flat bands added   {10 - curve.ActiveCount}";
        Preview.MasterGain = curve.MasterGain;
        Preview.Bands = curve.Bands.Select(b => { var row = new EqBandRow(b.Index); row.Read(b); return row; }).ToArray();
        Table.ItemsSource = curve.Bands.Select(b => new
        {
            Number = b.Index + 1,
            Type = b.Index >= curve.ActiveCount ? "Flat" : DeviceProfile.EqFilters.Single(f => f.Value == b.Filter).Label,
            b.Frequency,
            Gain = b.Filter <= 2 ? FormattableString.Invariant($"{b.Gain:0.0}") : "—",
            Q = FormattableString.Invariant($"{b.Q:0.00}")
        });
        if (curve.Adjustments.Count == 0) ChangeList.Visibility = Visibility.Collapsed;
        else Adjustments.Text = string.Join(Environment.NewLine, curve.Adjustments);
    }

    private void Stage_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
