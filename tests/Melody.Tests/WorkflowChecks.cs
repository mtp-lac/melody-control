using System.IO;
using System.Text;
using Melody.Control;
using Melody.Core;

internal static class WorkflowChecks
{
    public static async Task ConnectionsAsync(Func<string, Func<Task>, Task> check)
    {
        await check("failed status poll clears connection and disables device controls", async () =>
        {
            var device = new SimulatedDevice();
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync(); Assert(vm.IsConnected, "Initial connection failed");
                device.FailedReads.Add(9);
                await vm.PollQuietlyAsync();
                Assert(!vm.IsConnected && !vm.CanInteract && !vm.CanApply, "Removed device stayed enabled");
                Assert(device.Disposed, "Removed connection not closed");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("disconnect during initial read cannot report successful connection", async () =>
        {
            var device = new SimulatedDevice(); device.FailedReads.Add(9);
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await ExpectAsync<IOException>(vm.ConnectAsync);
                Assert(!vm.IsConnected && !vm.Status.StartsWith("Settings read"), "Disconnected connection reported success");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("wrong USB mode followed by disappearance fails verification", async () =>
        {
            var initial = new SimulatedDevice();
            var wrongMode = new SimulatedDevice();
            var vm = Create(new SimulatedConnections(initial, wrongMode));
            try
            {
                await vm.ConnectAsync(); vm.Settings.Single(s => s.Definition.Command == 32).Value = 0;
                await ExpectAsync<IOException>(vm.ApplyAsync);
                Assert(!vm.IsConnected && wrongMode.Disposed, "Unverified reconnect was left connected");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("USB mode succeeds only after reconnect readback matches", async () =>
        {
            var initial = new SimulatedDevice();
            var changed = new SimulatedDevice(); changed.Values[32] = 0;
            var vm = Create(new SimulatedConnections(initial, changed));
            try
            {
                await vm.ConnectAsync(); vm.Settings.Single(s => s.Definition.Command == 32).Value = 0;
                await vm.ApplyAsync();
                Assert(vm.IsConnected && vm.Settings.Single(s => s.Definition.Command == 32).Original == 0, "Mode not verified");
                Assert(vm.PendingCount == 0, "Verified change stayed pending");
            }
            finally { await vm.ShutdownAsync(); }
        });
    }
    public static async Task EqAsync(Func<string, Func<Task>, Task> check)
    {
        await check("unsupported preset capabilities reject the complete import before staging", async () =>
        {
            foreach (byte unsupported in new byte[] { 21, 22, 23, 48 })
            {
                var device = new SimulatedDevice(); device.UnsupportedReads.Add(unsupported);
                var vm = Create(new SimulatedConnections(device));
                var path = TemporaryPreset();
                try
                {
                    await vm.ConnectAsync(); Assert(vm.PendingCount == 0, "Unexpected initial edits");
                    FullPreset().Save(path);
                    try { vm.LoadPreset(path); throw new Exception("Unsupported import accepted"); } catch (InvalidDataException) { }
                    Assert(vm.PendingCount == 0 && device.Writes.Count == 0, "Rejected import partially staged or wrote settings");
                    if (unsupported is 21 or 22 or 23) Assert(!vm.CanCreateCurve && !vm.CanCopyCurve, "Unsupported curve action stayed enabled");
                }
                finally { File.Delete(path); await vm.ShutdownAsync(); }
            }
        });
        await check("user preset stages without writes and applies a fully verified curve", async () =>
        {
            var device = new SimulatedDevice(); var vm = Create(new SimulatedConnections(device)); var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync(); FullPreset().Save(path); vm.LoadPreset(path);
                Assert(vm.HasPending && vm.EqPreset == 160 && device.Writes.Count == 0, "Import did not remain local");
                await vm.ApplyAsync();
                Assert(vm.PendingCount == 0 && device.Values[22] == 160 && device.MasterGain == -2, "Applied curve did not verify");
                Assert(device.Bands.All(b => b.Q == 1.41 && b.Gain == -3), "Curve parameters changed");
                Assert(device.Writes.Count(c => c == 21) == 10 && device.Writes.Contains(25), "Curve was not saved");
            }
            finally { File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("post-save master gain mismatch remains pending and fails Apply", async () =>
        {
            var device = new SimulatedDevice { ChangeMasterOnSave = true }; device.Values[22] = 160;
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync(); vm.MasterGain = -2;
                await ExpectAsync<IOException>(vm.ApplyAsync);
                Assert(vm.MasterDirty && vm.MasterGain == -2 && vm.HasPending, "Unverified desired gain was discarded");
                Assert(device.MasterGain == 0, "Fixture did not exercise post-save change");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("native editor precision fails before any device write", async () =>
        {
            var device = new SimulatedDevice(); device.Values[22] = 160; var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync(); vm.Bands[0].Gain = .15;
                await ExpectAsync<InvalidDataException>(vm.ApplyAsync);
                Assert(device.Writes.Count == 0, "Invalid gain reached device"); vm.Revert();
                vm.Bands[0].QText = "1.415";
                await ExpectAsync<InvalidDataException>(vm.ApplyAsync);
                Assert(device.Writes.Count == 0, "Invalid native Q reached device"); vm.Revert();
                vm.MasterGain = double.NaN;
                Assert(vm.MasterDirty, "NaN master edit did not count as pending");
                await ExpectAsync<ArgumentOutOfRangeException>(vm.ApplyAsync);
                Assert(device.Writes.Count == 0, "Invalid master gain reached device");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("imported volume respects the current mode when preset omits it", async () =>
        {
            var device = new SimulatedDevice(); var vm = Create(new SimulatedConnections(device)); var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync();
                new PresetDocument(1, DeviceProfile.Model, "Out of current range", new() { [2] = 100, [6] = 1 }, null, null, null, null).Save(path);
                try { vm.LoadPreset(path); throw new Exception("Out-of-range import accepted"); } catch (ArgumentOutOfRangeException) { }
                Assert(vm.PendingCount == 0 && device.Writes.Count == 0, "Invalid import partially staged");
            }
            finally { File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("factory preset export carries selection without editable curve data", async () =>
        {
            var device = new SimulatedDevice(); device.Values[22] = 0; var vm = Create(new SimulatedConnections(device)); var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync(); vm.SavePreset(path); var saved = PresetDocument.Load(path);
                Assert(saved.EqPreset == 0 && saved.Bands is null && saved.MasterGain is null, "Factory export could write an arbitrary curve");
                vm.LoadPreset(path); Assert(!vm.HasPending && device.Writes.Count == 0, "Unchanged factory snapshot staged a curve");
            }
            finally { File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("staged EQ selection export cannot attach the previously read curve", async () =>
        {
            var device = new SimulatedDevice(); device.Values[22] = 160; device.MasterGain = -3;
            var vm = Create(new SimulatedConnections(device)); var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync(); vm.EqPreset = 161; vm.SavePreset(path); var saved = PresetDocument.Load(path);
                Assert(saved.EqPreset == 161 && saved.Bands is null && saved.MasterGain is null, "Selection was paired with the old curve");
                Assert(device.Writes.Count == 0, "Export wrote to the device");
                vm.Revert(); vm.Bands[0].Gain = -2; vm.EqPreset = 161;
                try { vm.SavePreset(path); throw new Exception("Conflicting curve export accepted"); } catch (InvalidDataException) { }
            }
            finally { File.Delete(path); await vm.ShutdownAsync(); }
        });
    }
    private static string TemporaryPreset() => Path.Combine(Path.GetTempPath(), "melody-workflow-" + Guid.NewGuid() + ".json");
    private static PresetDocument FullPreset() => new(1, DeviceProfile.Model, "Workflow curve", new() { [6] = 1 }, 160, -2,
        Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, -3, 1.41, 1)).ToArray(), new() { [160] = "MYCURVE" });
    private static MainViewModel Create(IMelodyConnectionFactory connections) => new(connections, Path.Combine(Path.GetTempPath(), "melody-test-no-preferences-" + Guid.NewGuid() + ".json"));
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static async Task ExpectAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
}

internal sealed class SimulatedConnections(params SimulatedDevice[] devices) : IMelodyConnectionFactory
{
    private readonly Queue<SimulatedDevice> _devices = new(devices);
    public Task<MelodyClient?> ConnectAsync(DiagnosticLog log, CancellationToken cancellationToken = default) =>
        Task.FromResult(_devices.Count == 0 ? null : new MelodyClient(_devices.Dequeue(), log));
}

internal sealed class SimulatedDevice : IReportTransport
{
    public Dictionary<byte, int> Values { get; } = DeviceProfile.Settings.ToDictionary(d => d.Command, d => d.Command == 12 ? 0 : d.Command == 2 ? 20 : d.Command == 32 ? 1 : 0);
    public HashSet<byte> FailedReads { get; } = [];
    public HashSet<byte> UnsupportedReads { get; } = [];
    public List<byte> Writes { get; } = [];
    public EqBand[] Bands { get; } = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 0, 1, 0)).ToArray();
    public double MasterGain { get; set; }
    public bool ChangeMasterOnSave { get; set; }
    public bool Disposed { get; private set; }
    private readonly Dictionary<byte, string> _names = new() { [160] = "USER1", [161] = "USER2", [162] = "USER3" };
    private ushort _counter = 150;
    public SimulatedDevice() { Values[9] = 2; Values[22] = 240; }
    public Task SendAsync(byte[] report, CancellationToken cancellationToken = default)
    {
        if (!Protocol.TryDecode(report, out var request) || request!.Operation != Operation.Set) throw new Exception("Bad simulated SET");
        Writes.Add(request.Command);
        switch (request.Command)
        {
            case 21: Bands[request.Payload[0]] = Protocol.BandValue(request.Payload, request.Payload[0]); break;
            case 23: MasterGain = Protocol.GainValue(request.Payload); break;
            case 25: if (ChangeMasterOnSave) MasterGain = 0; break;
            case 48: _names[request.Payload[0]] = Encoding.ASCII.GetString(request.Payload[1..]); break;
            default: Values[request.Command] = Protocol.ScalarValue(request.Command, request.Payload); break;
        }
        return Task.CompletedTask;
    }
    public Task<byte[]> ExchangeAsync(byte[] report, Func<ProtocolFrame, bool> accept, CancellationToken cancellationToken = default)
    {
        if (!Protocol.TryDecode(report, out var request) || request!.Operation != Operation.Get) throw new Exception("Bad simulated GET");
        if (FailedReads.Contains(request.Command)) throw new IOException("Simulated removed device");
        if (UnsupportedReads.Contains(request.Command)) throw new TimeoutException("Simulated unsupported command");
        var payload = request.Command switch
        {
            11 => new byte[] { 1, 3, 0 },
            21 => Protocol.BandPayload(Bands[request.Payload[0]]),
            23 => Protocol.GainPayload(MasterGain),
            48 => new byte[] { request.Payload[0] }.Concat(Encoding.ASCII.GetBytes(_names[request.Payload[0]])).ToArray(),
            _ => Protocol.ScalarPayload(request.Command, Values[request.Command])
        };
        var frame = new ProtocolFrame(Operation.Get, _counter++, request.Command, payload);
        if (!accept(frame)) throw new Exception("Simulated reply not accepted");
        return Task.FromResult(Protocol.Encode(frame.Operation, frame.Sequence, frame.Command, payload));
    }
    public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
}
