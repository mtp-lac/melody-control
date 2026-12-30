using System.Collections.Concurrent;

namespace Melody.Core;

public sealed class DiagnosticLog
{
    private readonly ConcurrentQueue<string> _entries = new();
    public event Action? Changed;
    public void Write(string message)
    {
        _entries.Enqueue($"{DateTimeOffset.Now:HH:mm:ss.fff}  {message}");
        while (_entries.Count > 1500) _entries.TryDequeue(out _);
        Changed?.Invoke();
    }
    public string Text => string.Join(Environment.NewLine, _entries);
    public string ExportText() => $"Melody Control 1.0.0 | {DateTimeOffset.Now:O}\n{Environment.OSVersion} | {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}\n\n{Text}\n";
}
