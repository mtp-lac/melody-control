using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Melody.Core;
using Microsoft.Win32;

namespace Melody.Control;

public partial class MainWindow : Window
{
    public static readonly DependencyProperty HasEditsProperty = DependencyProperty.RegisterAttached(
        "HasEdits", typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public static bool GetHasEdits(DependencyObject element) => (bool)element.GetValue(HasEditsProperty);
    public static void SetHasEdits(DependencyObject element, bool value) => element.SetValue(HasEditsProperty, value);

    public MainViewModel Model { get; }
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _poll;
    private bool _closing, _closed;
    public MainWindow(bool autoConnect, MainViewModel? model = null)
    {
        Model = model ?? new MainViewModel();
        ApplyFinish();
        Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Finish)) ApplyFinish();
        };
        InitializeComponent();
        DataContext = Model;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        MainTabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource == MainTabs && MainTabs.SelectedItem is TabItem { Header: "Diagnostics" }) Model.UpdateLog();
        };
        Loaded += async (_, _) => { _timer.Start(); if (autoConnect) await Model.RunAsync("Connecting to Melody…", Model.ConnectAsync, false); };
        _timer.Tick += async (_, _) =>
        {
            if (MainTabs.SelectedItem is TabItem { Header: "Diagnostics" }) Model.UpdateLog();
            if (++_poll >= 5) { _poll = 0; if (Mouse.Captured is null && Keyboard.FocusedElement is not TextBox && Keyboard.FocusedElement is not ComboBox) await Model.PollQuietlyAsync(); }
        };
        Closing += ClosingAsync;
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ((HwndSource)PresentationSource.FromVisual(this)).AddHook(OnWindowMessage);
        Model.RefreshTheme();
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_SETTINGCHANGE = 0x001A, WM_THEMECHANGED = 0x031A;
        if (message is WM_SETTINGCHANGE or WM_THEMECHANGED && Model.FollowWindowsTheme)
            Dispatcher.InvokeAsync(Model.RefreshTheme);
        return IntPtr.Zero;
    }

    private ResourceDictionary? _palette;
    private void ApplyFinish()
    {
        var resources = Application.Current.Resources.MergedDictionaries;
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Melody Control;component/Themes/{Model.Finish}.xaml")
        };
        if (_palette is null) resources.Add(palette);
        else resources[resources.IndexOf(_palette)] = palette;
        _palette = palette;
    }
    public void SelectTab(int index) => MainTabs.SelectedIndex = index;
    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string target }) return;
        MainTabs.SelectedItem = MainTabs.Items.OfType<TabItem>().Single(tab => Equals(tab.Header, target));
        ((TabItem)MainTabs.SelectedItem).Focus();
    }
    private void Review_Click(object sender, RoutedEventArgs e) => Model.ReviewOpen = !Model.ReviewOpen;
    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (Model.CanDiscard && sender is Button { DataContext: PendingChange change }) change.Undo();
    }
    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (!Model.CanConnect || !ConfirmDiscard()) return;
        await Model.RunAsync("Reading Melody…", Model.ConnectAsync);
    }
    private bool ConfirmDiscard() => !Model.HasPending || MessageBox.Show(this, "Reading the device will discard your pending edits. Continue?", "Read Melody", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!Model.CanApply) return;
        Keyboard.ClearFocus();
        if (HasValidationError(this)) { MessageBox.Show(this, "Correct the highlighted numeric values before applying.", "Check pending edits"); return; }
        if (Model.Settings.Any(s => s.Definition.Disruptive && s.IsDirty) && MessageBox.Show(this, "Changing USB audio mode can interrupt playback and reconnect Melody. Apply this change?", "Change USB mode", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await Model.RunAsync("Applying pending changes…", Model.ApplyAsync);
    }
    private static bool HasValidationError(DependencyObject root)
    {
        if (Validation.GetHasError(root)) return true;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (HasValidationError(VisualTreeHelper.GetChild(root, i))) return true;
        return false;
    }
    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (Model.CanDiscard) Model.Revert();
    }
    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Save Melody preset", Filter = "Melody preset (*.melody.json)|*.melody.json", FileName = "My Melody.melody.json" };
        if (dialog.ShowDialog(this) == true) _ = Model.RunAsync("Saving preset…", () => { Model.SavePreset(dialog.FileName); return Task.CompletedTask; });
    }
    private void LoadPreset_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Load preset",
            Filter = "Supported presets (*.json, *.txt)|*.json;*.txt|Melody presets (*.json)|*.json|Text presets (*.txt)|*.txt"
        };
        if (dialog.ShowDialog(this) != true) return;
        if (Path.GetExtension(dialog.FileName).Equals(".txt", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (EqImport.LoadTextPreset(dialog.FileName) is { } curve)
                {
                    if (EqImportPreview.ShowForImport(this, Model, curve, dialog.SafeFileName)) Model.ReviewOpen = true;
                    return;
                }
            }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, "Cannot load preset", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        if (Model.HasPending && MessageBox.Show(this, "Loading a preset may replace pending values. Continue?", "Load preset", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _ = Model.RunAsync("Loading preset…", () =>
        {
            Model.LoadPreset(dialog.FileName);
            Model.ReviewOpen = Model.HasPending;
            return Task.CompletedTask;
        });
    }
    private void ExportLog_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export diagnostic log", Filter = "Text log (*.log)|*.log", FileName = $"Melody-{DateTime.Now:yyyyMMdd-HHmmss}.log" };
        if (dialog.ShowDialog(this) == true)
            _ = Model.RunAsync("Exporting diagnostic log…", () => { Model.ExportLog(dialog.FileName); return Task.CompletedTask; });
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
        MessageBox.Show(this, "The supplied package contains Melody V1.3.0 → FIIO UPGRADE TOOL → FIIO_UPGRADE_TOOL_Setup_V1.07.exe. Open that folder from the original package to install the official updater, or use the official web updater button.", "Supplied firmware package");
    }
    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Restore the Melody's factory defaults? Saved settings and user EQ slots may be cleared. Export a preset first. This action takes effect immediately.", "Confirm factory reset", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await Model.RunAsync("Sending factory reset…", Model.ResetAsync);
    }
    private async void ClosingAsync(object? sender, CancelEventArgs e)
    {
        if (_closed) return;
        e.Cancel = true;
        if (_closing) return;
        if (Model.HasPending && MessageBox.Show(this, "Close and discard pending edits?", "Melody Control", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _closing = true; _timer.Stop(); IsEnabled = false;
        try { await Model.ShutdownAsync(); }
        finally
        {
            // Shutdown can complete synchronously when disconnected. Let Closing return first.
            await Dispatcher.Yield(DispatcherPriority.Normal);
            _closed = true;
            Close();
        }
    }
}
