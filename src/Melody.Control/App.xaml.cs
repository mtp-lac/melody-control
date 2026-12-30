using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Melody.Control;

public partial class App : Application
{
    public App()
    {
        TraceStartup("Application constructed");
        DispatcherUnhandledException += (_, args) => TraceStartup(args.Exception.ToString());
    }
    internal static void TraceStartup(string text)
    {
        try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "startup.log"), $"{DateTime.Now:O} {text}\n"); } catch { }
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        TraceStartup("OnStartup");
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "Melody Control", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        var captureIndex = Array.IndexOf(e.Args, "--capture");
        var offline = e.Args.Contains("--offline");
        TraceStartup("Constructing main window");
        var window = new MainWindow(!offline);
        MainWindow = window;
        TraceStartup("Showing main window");
        window.Show();
        TraceStartup("Main window shown");
        var tabIndex = Array.IndexOf(e.Args, "--tab");
        if (tabIndex >= 0 && tabIndex + 1 < e.Args.Length && int.TryParse(e.Args[tabIndex + 1], out var tab)) window.SelectTab(tab);
        if (captureIndex >= 0 && captureIndex + 1 < e.Args.Length)
            window.Loaded += async (_, _) =>
            {
                await Task.Delay(offline ? 900 : 12000);
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                var path = Path.GetFullPath(e.Args[captureIndex + 1]);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var stream = File.Create(path)) encoder.Save(stream);
                File.WriteAllText(Path.ChangeExtension(path, ".txt"), window.Model.CaptureSummary());
                window.Close();
            };
    }
}
