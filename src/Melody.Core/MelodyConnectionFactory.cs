namespace Melody.Core;

/// <summary>Opens exactly one Melody, or returns null when none is connected.</summary>
public interface IMelodyConnectionFactory
{
    Task<MelodyClient?> ConnectAsync(DiagnosticLog log, CancellationToken cancellationToken = default);
}

public sealed class WindowsMelodyConnectionFactory : IMelodyConnectionFactory
{
    public async Task<MelodyClient?> ConnectAsync(DiagnosticLog log, CancellationToken cancellationToken = default)
    {
        var devices = await Task.Run(MelodyDevices.Enumerate, cancellationToken).ConfigureAwait(false);
        if (devices.Count == 0) return null;
        if (devices.Count > 1) throw new IOException("More than one Melody was found. Connect one Melody at a time.");
        return new MelodyClient(new WindowsHidTransport(devices[0], log), log);
    }
}
