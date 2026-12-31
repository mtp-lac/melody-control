using System.Windows;
using System.Windows.Controls;
using Melody.Core;
using Microsoft.Win32;

namespace Melody.Control;

public partial class EqualizerView : UserControl
{
    public EqualizerView()
    {
        InitializeComponent();
        Plot.BandSelected += row =>
        {
            if (Editors.ItemContainerGenerator.ContainerFromItem(row) is not ContentPresenter container) return;
            container.BringIntoView();
            string field = row.Filter <= 2 ? "GainInput" : "FrequencyInput";
            if (Model.EqEditable && container.ContentTemplate?.FindName(field, container) is TextBox input)
            {
                input.Focus();
                input.SelectAll();
            }
        };
    }
    private MainViewModel Model => (MainViewModel)DataContext;

    private void ImportEq_Click(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this);
        var picker = new OpenFileDialog
        {
            Title = "Import Equalizer APO or AutoEQ filters",
            Filter = "EQ text files (*.txt, *.cfg, *.conf)|*.txt;*.cfg;*.conf|All files (*.*)|*.*"
        };
        if (picker.ShowDialog(owner) != true) return;
        try
        {
            var curve = EqImport.Load(picker.FileName);
            var preview = new EqImportPreview(curve, picker.SafeFileName, Model.TargetSlot, Model.HasCurveEdits || Model.EqPresetDirty)
            { Owner = owner };
            if (preview.ShowDialog() == true) Model.ImportCurve(curve);
        }
        catch (Exception error) { MessageBox.Show(owner, error.Message, "Cannot import EQ", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void NewCurve_Click(object sender, RoutedEventArgs e)
    {
        if (Model.HasCurveEdits && MessageBox.Show(Window.GetWindow(this),
            "Replace your pending EQ curve with a flat curve? Your other edits will be kept.",
            "New flat curve", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Model.NewCurve(false);
    }
    private void CopyCurve_Click(object sender, RoutedEventArgs e)
    {
        try { Model.NewCurve(true); }
        catch (Exception error) { MessageBox.Show(Window.GetWindow(this), error.Message, "Copy EQ curve"); }
    }
}
