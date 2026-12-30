using System.Windows;
using System.Windows.Controls;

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
            if (Model.EqEditable && container.ContentTemplate?.FindName("GainInput", container) is TextBox input)
            {
                input.Focus();
                input.SelectAll();
            }
        };
    }
    private MainViewModel Model => (MainViewModel)DataContext;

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
