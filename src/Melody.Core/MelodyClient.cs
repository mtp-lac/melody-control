using System.Text;

namespace Melody.Core;

public sealed class MelodyClient(IReportTransport transport, DiagnosticLog log) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ushort _sequence;
    public async Task<byte[]> RequestAsync(Operation operation, byte command, byte[]? payload = null, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sequence = _sequence++;
            var report = Protocol.Encode(operation, sequence, command, payload ?? []);
            if (operation == Operation.Set)
            {
                await transport.SendAsync(report, cancellationToken).ConfigureAwait(false);
                return [];
            }
            // Melody firmware uses its own response counter, rather than echoing our sequence.
            // Serialize requests and additionally match band / slot selectors where present.
            byte[] response;
            try
            {
                response = await transport.ExchangeAsync(report, f => f.Command == command && f.Operation == operation &&
                    (command is not (21 or 48) || payload is { Length: > 0 } && f.Payload.Length > 0 && f.Payload[0] == payload[0]), cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                await ResynchronizeAfterTimeoutAsync(command, cancellationToken).ConfigureAwait(false);
                throw;
            }
            if (!Protocol.TryDecodeReply(response, out var frame)) throw new InvalidDataException("Invalid Melody response.");
            return frame!.Payload;
        }
        finally { _gate.Release(); }
    }
    private async Task ResynchronizeAfterTimeoutAsync(byte timedOutCommand, CancellationToken cancellationToken)
    {
        // A GET that timed out may still have a reply in flight. Send a different
        // read-only command and consume its reply: any late reply from the timed-out
        // command is rejected by the probe's command predicate, and the probe advances
        // the transport's response counter before the next user request.
        byte probeCommand = timedOutCommand == 11 ? (byte)9 : (byte)11;
        try
        {
            var probe = Protocol.Encode(Operation.Get, _sequence++, probeCommand, []);
            await transport.ExchangeAsync(probe, f => f.Operation == Operation.Get && f.Command == probeCommand, cancellationToken).ConfigureAwait(false);
            log.Write($"Resynchronized after command {timedOutCommand} timeout with read-only probe {probeCommand}.");
        }
        catch (Exception error) when (error is TimeoutException or IOException)
        {
            log.Write($"Could not resynchronize after command {timedOutCommand} timeout: {error.Message}");
        }
    }
    public async Task<int> GetSettingAsync(byte command, CancellationToken token = default) => Protocol.ScalarValue(command, await RequestAsync(Operation.Get, command, cancellationToken: token).ConfigureAwait(false));
    public async Task SetSettingVerifiedAsync(byte command, int value, CancellationToken token = default)
    {
        await RequestAsync(Operation.Set, command, Protocol.ScalarPayload(command, value), token).ConfigureAwait(false);
        var read = await GetSettingAsync(command, token).ConfigureAwait(false);
        if (read != value) throw new IOException($"Verification failed for command {command}: requested {value}, device returned {read}.");
        log.Write($"Verified setting {command} = {value}.");
    }
    public async Task<string> GetVersionAsync(CancellationToken token = default)
    {
        var bytes = await RequestAsync(Operation.Get, 11, cancellationToken: token).ConfigureAwait(false);
        if (bytes.Length == 0) throw new InvalidDataException("Firmware version is empty.");
        if (bytes.All(x => x is >= 32 and < 127 || x == 0) && bytes.Any(x => x == '.')) return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
        return string.Join('.', bytes);
    }
    public async Task<EqBand> GetBandAsync(int index, CancellationToken token = default) => Protocol.BandValue(await RequestAsync(Operation.Get, 21, [(byte)index], token).ConfigureAwait(false), index);
    public async Task SetBandVerifiedAsync(EqBand band, CancellationToken token = default)
    {
        await RequestAsync(Operation.Set, 21, Protocol.BandPayload(band), token).ConfigureAwait(false);
        var read = await GetBandAsync(band.Index, token).ConfigureAwait(false);
        if (read != band) throw new IOException($"EQ band {band.Index + 1} did not match after applying.");
    }
    public async Task<double> GetMasterGainAsync(CancellationToken token = default) => Protocol.GainValue(await RequestAsync(Operation.Get, 23, cancellationToken: token).ConfigureAwait(false));
    public async Task SetMasterGainVerifiedAsync(double value, CancellationToken token = default)
    {
        await RequestAsync(Operation.Set, 23, Protocol.GainPayload(value), token).ConfigureAwait(false);
        if (Math.Abs(await GetMasterGainAsync(token).ConfigureAwait(false) - value) > .049) throw new IOException("EQ master gain did not match after applying.");
    }
    public async Task<string> GetSlotNameAsync(byte slot, CancellationToken token = default)
    {
        Protocol.ValidateSlot(slot);
        var result = await RequestAsync(Operation.Get, 48, [slot], token).ConfigureAwait(false);
        if (result.Length == 0 || result[0] != slot) throw new InvalidDataException("EQ name reply does not match the requested slot.");
        try { return new UTF8Encoding(false, true).GetString(result, 1, result.Length - 1).TrimEnd('\0'); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("EQ slot name is not valid UTF-8.", error); }
    }
    public async Task SetSlotNameVerifiedAsync(byte slot, string name, CancellationToken token = default)
    {
        await RequestAsync(Operation.Set, 48, Protocol.NamePayload(slot, name), token).ConfigureAwait(false);
        if (await GetSlotNameAsync(slot, token).ConfigureAwait(false) != name) throw new IOException("EQ slot name did not match after applying.");
    }
    public Task<byte[]> SaveEqAsync(byte slot, CancellationToken token = default)
    {
        Protocol.ValidateSlot(slot);
        return RequestAsync(Operation.Set, 25, [slot], token);
    }
    public Task<byte[]> FactoryResetAsync(CancellationToken token = default) => RequestAsync(Operation.Set, 33, [0], token);
    public ValueTask DisposeAsync() => transport.DisposeAsync();
}
