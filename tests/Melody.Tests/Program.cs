using System.IO;
using System.Text;
using Melody.Core;
using Melody.Control;

var failures = new List<string>(); int count = 0;
void Check(string name, Action action) { count++; try { action(); Console.WriteLine("PASS " + name); } catch (Exception e) { failures.Add(name + ": " + e.Message); Console.WriteLine("FAIL " + name + ": " + e.Message); } }
async Task CheckAsync(string name, Func<Task> action) { count++; try { await action(); Console.WriteLine("PASS " + name); } catch (Exception e) { failures.Add(name + ": " + e.Message); Console.WriteLine("FAIL " + name + ": " + e); } }
void Assert(bool condition, string message = "Assertion failed") { if (!condition) throw new Exception(message); }
void Throws<T>(Action action) where T : Exception { try { action(); } catch (T) { return; } throw new Exception("Expected " + typeof(T).Name); }

Check("reference CRC vector and exact version query", () =>
{
    Assert(Protocol.Crc(Encoding.ASCII.GetBytes("123456789")) == 0xA1);
    Assert(Convert.ToHexString(Protocol.Encode(Operation.Get, 0, 11, [])[..9]) == "07BB0B00000B00ACEE");
});
Check("captured 1.3.0 version accepts stale trailer", () =>
{
    var bytes = Convert.FromHexString("07BB0B00220B03010300330000000000EEF2EE".PadRight(128, '0'));
    Assert(!Protocol.TryDecode(bytes, out _));
    Assert(Protocol.TryDecodeReply(bytes, out var frame) && frame!.Payload.SequenceEqual(new byte[] { 1, 3, 0 }));
});
Check("captured slot-name extended trailer validates CRC", () =>
{
    var bytes = Convert.FromHexString("07BB0B003C3009A04644313500000000EE6EEE".PadRight(128, '0'));
    Assert(Protocol.TryDecodeReply(bytes, out var frame) && frame!.Payload[0] == 160);
    bytes[9] ^= 1;
    Assert(!Protocol.TryDecodeReply(bytes, out _), "Corrupt slot data must be rejected");
});
Check("malformed length, consumer report, and corrupt regular CRC are rejected", () =>
{
    var bytes = Protocol.Encode(Operation.Get, 1, 9, [2]);
    bytes[7] ^= 1; Assert(!Protocol.TryDecodeReply(bytes, out _));
    bytes = Protocol.Encode(Operation.Get, 1, 9, [2]); bytes[0] = 3; Assert(!Protocol.TryDecodeReply(bytes, out _));
    bytes[0] = 7; bytes[6] = 255; Assert(!Protocol.TryDecodeReply(bytes, out _));
});
Check("all captured real reports are accepted without modifying inputs", () =>
{
    var path = Path.GetFullPath("docs/hardware-readback.log");
    int parsed = 0;
    foreach (var line in File.ReadLines(path).Where(l => l.Contains(" RX ")))
    {
        var bytes = Convert.FromHexString(line.Split(" RX ")[1]); var original = bytes.ToArray();
        Assert(Protocol.TryDecodeReply(bytes, out _), line);
        Assert(bytes.SequenceEqual(original)); parsed++;
    }
    Assert(parsed >= 25, "Expected a complete real-device fixture");
});
Check("reference EQ fixed-point payload including negative gain", () =>
{
    var band = new EqBand(2, 1000, -3.5, 1.41, 1);
    Assert(Convert.ToHexString(Protocol.BandPayload(band)) == "02FFDD03E8008D01");
    Assert(Protocol.BandValue(Convert.FromHexString("02FFDD03E8008D01"), 2) == band);
    Throws<InvalidDataException>(() => Protocol.BandValue(Convert.FromHexString("02FFDD03E8008D01"), 1));
});
Check("inactive zeroed EQ cannot become a valid editable device band", () => Throws<InvalidDataException>(() => Protocol.BandValue(new byte[8], 0)));
Check("balance read supports unsigned left magnitude and source setter representation", () =>
{
    Assert(Protocol.ScalarValue(7, [5, 0]) == -5);
    Assert(Protocol.ScalarValue(7, [0, 5]) == 5);
    Assert(Convert.ToHexString(Protocol.ScalarPayload(7, -5)) == "FB00");
    Assert(Protocol.ScalarValue(7, [251, 0]) == -5);
    Throws<InvalidDataException>(() => Protocol.ScalarValue(7, [1, 1]));
});
Check("EQ numeric and slot-name input rejects invalid data", () =>
{
    Throws<InvalidDataException>(() => new EqBand(0, 1000, double.NaN, 1, 0).Validate());
    Throws<InvalidDataException>(() => new EqBand(0, 1000, 0, .24, 0).Validate());
    Throws<ArgumentException>(() => Protocol.NamePayload(160, "too long!"));
    Throws<ArgumentOutOfRangeException>(() => Protocol.NamePayload(159, "USER"));
});
Check("APO display conversion applies only to shelf filters", () =>
{
    Assert(Math.Abs(QDisplay.ToDisplay(1, 1, true) - 1 / Math.Sqrt(2)) < 1e-12);
    Assert(QDisplay.ToDisplay(1, 0, true) == 1);
    Assert(QDisplay.ToDisplay(1, 4, true) == 1);
    Assert(QDisplay.ToDevice(1 / Math.Sqrt(2), 2, true) == 1);
});
Check("switching Q convention never changes wire Q or creates pending edits", () =>
{
    foreach (var filter in Enumerable.Range(0, 7))
        foreach (double q in new[] { .25, .5, .71, 1, 1.41, 2.5, 7.99, 8 })
        {
            var row = new EqBandRow(0); row.Read(new(0, 1000, -2, q, filter));
            row.SetConvention(true); Assert(!row.IsDirty); Assert(row.TryBuild(out var band, out _) && band!.Q == q);
            row.SetConvention(false); Assert(!row.IsDirty); Assert(row.TryBuild(out band, out _) && band!.Q == q);
        }
});
Check("unknown settings and incompatible presets cannot be imported", () =>
{
    var preset = new PresetDocument(1, DeviceProfile.Model, "Test", new() { [255] = 1 }, null, null, null, null);
    Throws<InvalidDataException>(preset.Validate);
    Throws<InvalidDataException>(() => (preset with { SchemaVersion = 999, Settings = [] }).Validate());
    Throws<ArgumentOutOfRangeException>(() => (preset with { Settings = new() { [12] = 0, [2] = 61 } }).Validate());
});
Check("preset round trip keeps FiiO Q and cannot carry factory reset", () =>
{
    var path = Path.Combine(Path.GetTempPath(), "melody-preset-test-" + Guid.NewGuid() + ".json");
    try
    {
        var bands = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 0, 1.41, 1)).ToArray();
        var preset = new PresetDocument(1, DeviceProfile.Model, "My headphones", new() { [2] = 20, [12] = 0 }, 160, -2, bands, new() { [160] = "USER1" });
        preset.Save(path); var loaded = PresetDocument.Load(path);
        Assert(loaded.Bands![0].Q == 1.41 && loaded.Settings[2] == 20);
        Throws<InvalidDataException>(() => (preset with { Settings = new() { [33] = 0 } }).Validate());
    }
    finally { File.Delete(path); }
});

count++;
try
{
    var fake = new FakeTransport(); var log = new DiagnosticLog(); await using var client = new MelodyClient(fake, log);
    Assert(await client.GetSettingAsync(6) == 1);
    await client.SetSettingVerifiedAsync(6, 0);
    Assert(fake.SentCommands.SequenceEqual(new byte[] { 6 }) && fake.Values[6] == 0);
    Assert(await client.GetSlotNameAsync(160) == "USER1");
    Assert(await client.GetBandAsync(2) == new EqBand(2, 1000, -3.5, 1.41, 1));
    fake.IgnoreWrites = true;
    try { await client.SetSettingVerifiedAsync(6, 1); throw new Exception("Readback mismatch was accepted"); }
    catch (IOException) { }
    Console.WriteLine("PASS serialized client, independent response counter, selectors, and write/readback failure");
}
catch (Exception e) { failures.Add(e.Message); Console.WriteLine("FAIL client workflow: " + e); }

await WorkflowChecks.ConnectionsAsync(CheckAsync);
PresetValidationChecks.Run(Check);
EqualizerChecks.Run(Check);
await WorkflowChecks.EqAsync(CheckAsync);
await WorkflowChecks.StateFixesAsync(CheckAsync);
await PresentationChecks.RunAsync(CheckAsync);
await TransportChecks.RunAsync(CheckAsync);
Console.WriteLine($"\n{count - failures.Count}/{count} checks passed.");
foreach (var failure in failures) Console.WriteLine(failure);
return failures.Count == 0 ? 0 : 1;

sealed class FakeTransport : IReportTransport
{
    public Dictionary<byte, int> Values { get; } = new() { [6] = 1 };
    public List<byte> SentCommands { get; } = [];
    public bool IgnoreWrites { get; set; }
    private ushort _counter = 100;
    public Task SendAsync(byte[] report, CancellationToken cancellationToken = default)
    {
        if (!Protocol.TryDecode(report, out var frame) || frame!.Operation != Operation.Set) throw new Exception("Bad request");
        SentCommands.Add(frame.Command);
        if (!IgnoreWrites) Values[frame.Command] = frame.Payload[0];
        return Task.CompletedTask;
    }
    public Task<byte[]> ExchangeAsync(byte[] report, Func<ProtocolFrame, bool> accept, CancellationToken cancellationToken = default)
    {
        if (!Protocol.TryDecode(report, out var request)) throw new Exception("Bad query");
        byte[] payload = request!.Command switch { 48 => [request.Payload[0], .. Encoding.ASCII.GetBytes("USER1")], 21 => Convert.FromHexString("02FFDD03E8008D01"), _ => [(byte)Values[request.Command]] };
        if (accept(new(Operation.Get, _counter, 255, payload))) throw new Exception("Unrelated command accepted");
        if (request.Command is 21 or 48 && accept(new(Operation.Get, _counter, request.Command, [99, .. payload.Skip(1)]))) throw new Exception("Wrong selector accepted");
        var response = Protocol.Encode(Operation.Get, _counter++, request.Command, payload);
        Protocol.TryDecode(response, out var frame);
        if (!accept(frame!)) throw new Exception("Valid response with independent counter rejected");
        return Task.FromResult(response);
    }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
