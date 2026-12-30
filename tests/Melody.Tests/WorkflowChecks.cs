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
