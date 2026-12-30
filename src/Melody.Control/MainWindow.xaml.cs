using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Melody.Control;

public partial class MainWindow : Window
{
    public MainViewModel Model { get; } = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _poll;
    private bool _closing, _closed;
    public MainWindow(bool autoConnect)
    {
        App.TraceStartup("Initializing main window XAML");
        InitializeComponent(); DataContext = Model;
        App.TraceStartup("Main window XAML initialized");
        Loaded += async (_, _) => { _timer.Start(); if (autoConnect) await Model.RunAsync("Connecting to Melody…", Model.ConnectAsync, false); };
        _timer.Tick += async (_, _) =>
        {
            Model.UpdateLog();
            if (++_poll >= 5) { _poll = 0; if (Keyboard.FocusedElement is not TextBox && Keyboard.FocusedElement is not ComboBox) await Model.PollQuietlyAsync(); }
        };
        Closing += ClosingAsync;
    }
    public void SelectTab(int index) => MainTabs.SelectedIndex = index;
    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        await Model.RunAsync("Reading Melody…", Model.ConnectAsync);
    }
    private bool ConfirmDiscard() => !Model.HasPending || MessageBox.Show("Reading the device will discard your pending edits. Continue?", "Read Melody", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        Keyboard.ClearFocus();
        if (HasValidationError(this)) { MessageBox.Show("Correct the highlighted numeric values before applying.", "Check pending edits"); return; }
        if (Model.Settings.Any(s => s.Definition.Command == 32 && s.IsDirty) && MessageBox.Show("Changing USB audio mode can interrupt playback and reconnect Melody. Apply this change?", "Change USB mode", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await Model.RunAsync("Applying pending changes…", Model.ApplyAsync);
    }
    private static bool HasValidationError(DependencyObject root)
    {
        if (Validation.GetHasError(root)) return true;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (HasValidationError(VisualTreeHelper.GetChild(root, i))) return true;
        return false;
    }
    private void Discard_Click(object sender, RoutedEventArgs e) => Model.Revert();
    private void NewCurve_Click(object sender, RoutedEventArgs e) => Model.NewCurve(false);
    private void CopyCurve_Click(object sender, RoutedEventArgs e)
    {
        try { Model.NewCurve(true); } catch (Exception error) { MessageBox.Show(error.Message, "Copy EQ curve"); }
    }
    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Save Melody preset", Filter = "Melody preset (*.melody.json)|*.melody.json", FileName = "My Melody.melody.json" };
        if (dialog.ShowDialog(this) == true) _ = Model.RunAsync("Saving preset…", () => { Model.SavePreset(dialog.FileName); return Task.CompletedTask; });
    }
    private void LoadPreset_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Load Melody preset", Filter = "Melody preset (*.melody.json)|*.melody.json|JSON files (*.json)|*.json" };
        if (dialog.ShowDialog(this) == true) _ = Model.RunAsync("Loading preset…", () => { Model.LoadPreset(dialog.FileName); return Task.CompletedTask; });
    }
    private void ExportLog_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export diagnostic log", Filter = "Text log (*.log)|*.log", FileName = $"Melody-{DateTime.Now:yyyyMMdd-HHmmss}.log" };
        if (dialog.ShowDialog(this) == true)
            _ = Model.RunAsync("Exporting diagnostic log…", () => { File.WriteAllText(dialog.FileName, Model.Log.ExportText()); return Task.CompletedTask; });
    }
    private void Updater_Click(object sender, RoutedEventArgs e) => Model.OpenOfficialUpdater();
    private void LocateUpdater_Click(object sender, RoutedEventArgs e)
    {
        var ancestor = new DirectoryInfo(AppContext.BaseDirectory);
        while (ancestor is not null)
        {
            var directory = Path.Combine(ancestor.FullName, "Melody V1.3.0", "FIIO UPGRADE TOOL");
            if (Directory.Exists(directory)) { Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true }); return; }
            ancestor = ancestor.Parent;
        }
        MessageBox.Show("The supplied package contains Melody V1.3.0 → FIIO UPGRADE TOOL → FIIO_UPGRADE_TOOL_Setup_V1.07.exe. Open that folder from the original package to install the official updater, or use the official web updater button.", "Supplied firmware package");
    }
    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Restore the Melody's factory defaults? Saved settings and user EQ slots may be cleared. Export a preset first. This action takes effect immediately.", "Confirm factory reset", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await Model.RunAsync("Sending factory reset…", Model.ResetAsync);
    }
    private async void ClosingAsync(object? sender, CancelEventArgs e)
    {
        if (_closed) return;
        e.Cancel = true;
        if (_closing) return;
        if (Model.HasPending && MessageBox.Show("Close and discard pending edits?", "Melody Control", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _closing = true; _timer.Stop(); IsEnabled = false;
        try { await Model.ShutdownAsync(); } finally { _closed = true; Close(); }
    }
}
