using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Melody.Control;
using Melody.Core;

namespace Melody.UiSmoke;

public static class Program
{
    [STAThread] public static int Main() => new SmokeApp().Run();
}
public sealed class SmokeApp : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Melody Control;component/Theme.xaml") });
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props"))) root = root.Parent;
        bool simulate = e.Args.Contains("--simulate");
        var output = Path.Combine(root?.FullName ?? AppContext.BaseDirectory, simulate ? ".build/ui" : "docs");
        Directory.CreateDirectory(output);
        var result = new Dictionary<string, object?>();
        // Render our own WPF visual tree offscreen. No desktop window is shown or controlled.
        var device = new SimulatedDevice();
        device.Values[22] = 160;
        device.Values[4] = 1;
        device.Values[6] = 1;
        device.Values[3] = 3;
        int[] frequencies = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
        double[] gains = [2, 4.2, 3, 0, -1.5, 0, 1, 3.5, 2, -1.5];
        for (int i = 0; i < 10; i++) device.Bands[i] = new EqBand(i, frequencies[i], gains[i], 1, i == 0 ? 1 : 0);
        var connection = simulate ? new SimulatedConnections(device) : null;
        var model = new MainViewModel(connection, Path.Combine(output, "gui-preferences.json"));
        MainWindow window;
        try { window = new MainWindow(false, model); MainWindow = window; }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(output, "gui-smoke.json"), JsonSerializer.Serialize(new { success = false, error = error.ToString() }));
            Shutdown(1);
            return;
        }
        result["source"] = simulate ? "Simulated DAC" : "Connected DAC";
        bool originalQMode = window.Model.UseApoQ;
        result["renderMode"] = "Offscreen WPF layout; no desktop interaction";
        try
        {
            model.FollowWindowsTheme = false;
            model.ShowDiagnostics = false;
            model.Finish = ProductFinish.Walnut;
            model.UseApoQ = false;
            await Task.Delay(200);
            Capture(window, Path.Combine(output, "gui-disconnected.png"));
            if (simulate)
            {
                model.Finish = ProductFinish.Maple;
                Capture(window, Path.Combine(output, "gui-maple-disconnected.png"));
                model.Finish = ProductFinish.Walnut;
                Capture(window, Path.Combine(output, "gui-compact.png"), 814, 530);
            }
            await window.Model.RunAsync("Smoke test: reading Melody…", window.Model.ConnectAsync, false);
            if (!window.Model.IsConnected) throw new IOException(window.Model.Status);
            await Task.Delay(500);
            Capture(window, Path.Combine(output, "gui-overview.png"));
            result["connectedSummary"] = window.Model.CaptureSummary();
            result["allControlsReadable"] = window.Model.Settings.All(s => s.Supported);
            result["zeroPendingAfterRead"] = window.Model.PendingCount == 0;
            window.SelectTab(1); await Task.Delay(250); Capture(window, Path.Combine(output, "gui-sound.png"));
            window.SelectTab(3); await Task.Delay(150); Capture(window, Path.Combine(output, "gui-device.png"));
            var diagnostics = Descendants<TabItem>(window.Content).Single(t => Equals(t.Header, "Diagnostics"));
            result["diagnosticsHidden"] = diagnostics.Visibility == Visibility.Collapsed;
            window.SelectTab(4);
            Capture(window, Path.Combine(output, "gui-settings-default.png"));
            var showLog = Descendants<CheckBox>(window.Content).Single(c => AutomationProperties.GetName(c) == "Show Diagnostics tab");
            showLog.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            result["diagnosticsShown"] = model.ShowDiagnostics && diagnostics.Visibility == Visibility.Visible;
            showLog.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
            result["diagnosticsHiddenAgain"] = !model.ShowDiagnostics && diagnostics.Visibility == Visibility.Collapsed;
            showLog.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            window.SelectTab(5); window.Model.UpdateLog(); await Task.Delay(150); Capture(window, Path.Combine(output, "gui-log.png"));
            window.SelectTab(2); await Task.Delay(250); Capture(window, Path.Combine(output, "gui-eq-current.png"));
            if (simulate) await CheckEqualizer(window, device, output, result);
            window.Model.NewCurve(false);
            window.Model.Bands[0].Filter = 1; window.Model.Bands[0].QText = "1.41";
            int pending = window.Model.PendingCount;
            window.Model.UseApoQ = true;
            result["qModePreservesPendingCount"] = window.Model.PendingCount == pending;
            result["qModePreservesWireQ"] = window.Model.Bands[0].TryBuild(out var band, out _) && band!.Q == 1.41;
            await Task.Delay(300); Capture(window, Path.Combine(output, "gui-eq-local-preview.png"));
            window.SelectTab(4); await Task.Delay(250); Capture(window, Path.Combine(output, "gui-app-settings.png"));
            if (simulate)
            {
                var maple = Descendants<RadioButton>(window.Content).Single(r => AutomationProperties.GetName(r) == "Maple, light theme");
                var follow = Descendants<CheckBox>(window.Content).Single(c => AutomationProperties.GetName(c) == "Follow Windows theme");
                follow.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                result["automaticTheme"] = model.FollowWindowsTheme && !maple.IsEnabled;
                follow.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                result["manualTheme"] = !model.FollowWindowsTheme && maple.IsEnabled && model.IsWalnut;
                maple.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Capture(window, Path.Combine(output, "gui-maple-settings.png"));
                result["themeSwitch"] = maple.IsChecked == true && model.IsMaple;
                result["themePreservesEdits"] = model.PendingCount == pending;
                model.Revert();
                for (int tab = 0; tab < 6; tab++)
                {
                    window.SelectTab(tab);
                    Capture(window, Path.Combine(output, $"gui-maple-{tab}.png"));
                    Capture(window, Path.Combine(output, $"gui-compact-{tab}.png"), 814, 530);
                }
                model.Finish = ProductFinish.Walnut;
                CheckEditors(window, output, result);
            }
            window.Model.UseApoQ = originalQMode;
            window.Model.Revert();
            result["discardClearsPending"] = window.Model.PendingCount == 0;
            result["noSettingWrites"] = device.Writes.Count == 0 && !window.Model.Log.Text.Split('\n').Any(l => l.Contains("TX 07AA"));
            result["success"] = result.Where(kv => kv.Value is bool).All(kv => (bool)kv.Value!);
            File.WriteAllText(Path.Combine(output, "gui-smoke.log"), window.Model.Log.ExportText());
        }
        catch (Exception error) { result["success"] = false; result["error"] = error.ToString(); }
        finally
        {
            window.Model.UseApoQ = originalQMode;
            int exitCode = result.TryGetValue("success", out var success) && success is true ? 0 : 1;
            File.WriteAllText(Path.Combine(output, "gui-smoke.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            window.Model.Revert(); await window.Model.ShutdownAsync();
            Shutdown(exitCode);
        }
    }

    private static async Task CheckEqualizer(MainWindow window, SimulatedDevice device, string output, Dictionary<string, object?> result)
    {
        var model = window.Model;
        var plot = Descendants<BandPlot>(window.Content).Single();
        var row = model.Bands[5];
        Point Center() => new(34 + (plot.ActualWidth - 56) * Math.Log10(row.Frequency / 20d) / 3,
            10 + (plot.ActualHeight - 36) * (12 - (row.Filter <= 2 ? row.Gain : 0)) / 24);
        void Drag(double dx, double dy)
        {
            var start = Center();
            if (!plot.BeginGesture(start)) throw new Exception("Point could not be selected");
            plot.FinishGesture(start + new Vector(dx, dy));
            Layout(window);
        }
        int selected = 0;
        plot.BandSelected += r => selected = r.Number;
        Drag((plot.ActualWidth - 56) / 3, -(plot.ActualHeight - 36) / 4);
        result["dragUpdatesBand"] = selected == 0 && row.Frequency == 10000 && row.Gain == 6 && model.CanApply &&
            Descendants<TextBox>(window.Content).Single(t => AutomationProperties.GetName(t) == "Band 6 gain").Text == "6";
        Drag(4000, -4000);
        result["dragLimits"] = row.Frequency == 20000 && row.Gain == 12;
        row.Filter = 5;
        Capture(window, Path.Combine(output, "gui-eq-high-pass.png"));
        Drag(-4000, 2000);
        result["passDrag"] = row.Frequency == 20 && row.Gain == 12 && selected == 0;
        model.Revert();
        Layout(window);
        Drag(1, 1);
        result["clickFindsRow"] = selected == 6 && !model.HasPending;
        var curve = EqImport.Parse("""
            Preamp: -4.5 dB
            Filter 1: ON LSC Fc 95 Hz Gain 7.4 dB Q 0.71
            Filter 2: ON PK Fc 1200.6 Hz Gain -3.25 dB Q 1.4
            Filter 3: ON HSC Fc 8500 Hz Gain 13 dB Q 0.7
            """);
        var preview = new EqImportPreview(curve, "AutoEQ ParametricEQ.txt", model.TargetSlot, true);
        Capture(preview, Path.Combine(output, "gui-eq-import.png"), 690, 740);
        result["importPreview"] = !model.HasPending && Descendants<TextBlock>(preview.Content).Any(t => t.Text.Contains("Capped gain"));
        preview.Close();
        model.ImportCurve(curve);
        Capture(window, Path.Combine(output, "gui-eq-imported.png"));
        result["importPlot"] = plot.MasterGain == -4.5 && model.CanApply && model.PendingCount == 1;
        model.Revert();
        device.Values[22] = 0;
        await model.ReadAllAsync();
        Layout(window);
        Drag(50, -25);
        result["factoryReadOnly"] = model.EqPreset == 0 && !plot.Editable && row.Frequency == 1000 && row.Gain == 0 && !model.HasPending;
        device.Values[22] = 160;
        await model.ReadAllAsync();
    }

    private static void CheckEditors(MainWindow window, string output, Dictionary<string, object?> result)
    {
        var model = window.Model;
        T Editor<T>(int command) where T : FrameworkElement => Descendants<T>(window.Content)
            .Single(e => e.DataContext is SettingRow row && row.Definition.Command == command);
        void Click(Button button)
        {
            if (!button.IsEnabled) throw new InvalidOperationException($"Button disabled: {button.Content}");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Layout(window);
        }
        Button Action(string name) => Descendants<Button>(window.Content).Single(b => Equals(b.Content, name));
        window.SelectTab(0);
        Layout(window);
        Click(Descendants<Button>(window.Content).Single(b => Equals(b.Tag, "Sound")));
        var slider = Editor<Slider>(2);
        var volume = Editor<TextBox>(2);
        var mode = Editor<ListBox>(12);
        mode.SetCurrentValue(Selector.SelectedValueProperty, 1);
        Layout(window);
        result["volumeRangeBinding"] = slider.Maximum == 120 && volume.Text == "20" && model.PendingCount == 1;
        slider.SetCurrentValue(RangeBase.ValueProperty, 93.0);
        mode.SetCurrentValue(Selector.SelectedValueProperty, 0);
        Layout(window);
        result["sliderPreservesInvalidInput"] = volume.Text == "93" && slider.Maximum == 60 && !model.CanApply;
        slider.SetCurrentValue(RangeBase.ValueProperty, 34.0);
        Layout(window);
        result["sliderUpdatesText"] = volume.Text == "34" && model.CanApply && model.PendingCount == 1;
        window.SelectTab(3);
        Layout(window);
        Editor<CheckBox>(6).SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        Layout(window);
        result["switchStagesChange"] = model.DevicePending && model.SoundPending && model.PendingCount == 2;
        window.SelectTab(1);
        Layout(window);
        Click(Action("Review"));
        Capture(window, Path.Combine(output, "gui-review.png"));
        result["reviewVisible"] = model.ReviewOpen && Descendants<Button>(window.Content).Count(b => Equals(b.Content, "Undo")) == 2;
        volume = Editor<TextBox>(2);
        volume.SetCurrentValue(TextBox.TextProperty, "125");
        Capture(window, Path.Combine(output, "gui-invalid.png"));
        result["invalidValueBlocksApply"] = Validation.GetHasError(volume) && !Action("Apply changes").IsEnabled && Action("Discard").IsEnabled;
        Click(Descendants<Button>(window.Content).Single(b => Equals(b.Content, "Undo") && b.DataContext is PendingChange { Section: "Sound" }));
        result["undoRestoresField"] = volume.Text == "20" && !Validation.GetHasError(volume) && model.DevicePending && Action("Apply changes").IsEnabled;
        Click(Action("Discard"));
        result["discardClosesReview"] = !model.ReviewOpen && !model.HasPending && !Action("Apply changes").IsEnabled;
    }

    private static IEnumerable<T> Descendants<T>(object content) where T : DependencyObject
    {
        var parent = (DependencyObject)content;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var element in Descendants<T>(child)) yield return element;
        }
    }

    private static void Layout(Window window, int width = 1184, int height = 800)
    {
        var root = (Grid)window.Content;
        root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        root.UpdateLayout();
    }

    private static void Capture(Window window, string path, int width = 1184, int height = 800)
    {
        Layout(window, width, height);
        var root = (Grid)window.Content;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
