using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Melody.Control;

namespace Melody.UiSmoke;

public static class Program
{
    [STAThread] public static void Main() { var application = new SmokeApp(); application.Run(); }
}
public sealed class SmokeApp : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Melody Control;component/Theme.xaml") });
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props"))) root = root.Parent;
        var output = Path.Combine(root?.FullName ?? AppContext.BaseDirectory, "docs"); Directory.CreateDirectory(output);
        var result = new Dictionary<string, object?>();
        // Render our own WPF visual tree offscreen. No desktop window is shown or controlled.
        var window = new MainWindow(false); MainWindow = window;
        bool originalQMode = window.Model.UseApoQ;
        result["renderMode"] = "Offscreen WPF layout; no desktop interaction";
        try
        {
            await Task.Delay(500);
            Capture(window, Path.Combine(output, "gui-disconnected.png"));
            await window.Model.RunAsync("Smoke test: reading Melody…", window.Model.ConnectAsync, false);
            if (!window.Model.IsConnected) throw new IOException(window.Model.Status);
            await Task.Delay(500);
            Capture(window, Path.Combine(output, "gui-overview.png"));
            result["connectedSummary"] = window.Model.CaptureSummary();
            result["allControlsReadable"] = window.Model.Settings.All(s => s.Supported);
            result["zeroPendingAfterRead"] = window.Model.PendingCount == 0;
            window.SelectTab(1); await Task.Delay(250); Capture(window, Path.Combine(output, "gui-sound.png"));
            window.SelectTab(2); await Task.Delay(250); Capture(window, Path.Combine(output, "gui-eq-current.png"));
            window.Model.NewCurve(false);
            window.Model.Bands[0].Filter = 1; window.Model.Bands[0].QText = "1.41";
            int pending = window.Model.PendingCount;
            window.Model.UseApoQ = true;
            result["qModePreservesPendingCount"] = window.Model.PendingCount == pending;
            result["qModePreservesWireQ"] = window.Model.Bands[0].TryBuild(out var band, out _) && band!.Q == 1.41;
            await Task.Delay(300); Capture(window, Path.Combine(output, "gui-eq-local-preview.png"));
            window.SelectTab(4); await Task.Delay(250); Capture(window, Path.Combine(output, "gui-app-settings.png"));
            window.Model.UseApoQ = originalQMode;
            window.Model.Revert();
            result["discardClearsPending"] = window.Model.PendingCount == 0;
            result["noSettingWrites"] = !window.Model.Log.Text.Split('\n').Any(l => l.Contains("TX 07AA"));
            result["success"] = result.Where(kv => kv.Value is bool).All(kv => (bool)kv.Value!);
            File.WriteAllText(Path.Combine(output, "gui-smoke.log"), window.Model.Log.ExportText());
        }
        catch (Exception error) { result["success"] = false; result["error"] = error.ToString(); }
        finally
        {
            window.Model.UseApoQ = originalQMode;
            Environment.ExitCode = result.TryGetValue("success", out var success) && success is true ? 0 : 1;
            File.WriteAllText(Path.Combine(output, "gui-smoke.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            window.Model.Revert(); await window.Model.ShutdownAsync(); Shutdown();
        }
    }
    private static void Capture(Window window, string path)
    {
        var root = (System.Windows.Controls.Grid)window.Content;
        root.Background = (Brush)window.FindResource("CanvasBrush");
        root.Measure(new Size(1184, 800)); root.Arrange(new Rect(0, 0, 1184, 800)); root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1184, 800, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
