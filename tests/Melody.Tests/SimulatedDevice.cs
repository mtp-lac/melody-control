using System.IO;
using System.Text;
using Melody.Core;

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
    public bool BandsFollowPreset { get; set; }
    public int FailBandWriteAt { get; set; } = -1;
    public bool FailVolumeReadAfterWrite { get; set; }
    public byte? TimeoutSetCommand { get; set; }
    public byte? IOExceptionSetCommand { get; set; }
    public Dictionary<int, EqBand[]> PresetBands { get; } = new();
    public Dictionary<int, double> PresetMasters { get; } = new();
    public Dictionary<byte, byte[]> ReadPayloadOverrides { get; } = new();
    public Dictionary<byte, byte[]> SlotNamePayloadOverrides { get; } = new();
    private bool _hasWrite;
    public bool Disposed { get; private set; }
    private readonly Dictionary<byte, string> _names = new() { [160] = "USER1", [161] = "USER2", [162] = "USER3" };
    private ushort _counter = 150;
    public SimulatedDevice() { Values[9] = 2; Values[22] = 240; }
    public Task SendAsync(byte[] report, CancellationToken cancellationToken = default)
    {
        if (!Protocol.TryDecode(report, out var request) || request!.Operation != Operation.Set) throw new Exception("Bad simulated SET");
        _hasWrite = true;
        Writes.Add(request.Command);
        switch (request.Command)
        {
            case 21:
                if (request.Payload[0] == FailBandWriteAt) throw new IOException("Simulated band write failure");
                Bands[request.Payload[0]] = Protocol.BandValue(request.Payload, request.Payload[0]);
                break;
            case 23: MasterGain = Protocol.GainValue(request.Payload); break;
            case 25:
                if (ChangeMasterOnSave) MasterGain = 0;
                if (BandsFollowPreset)
                {
                    PresetBands[Values[22]] = Bands.Select(b => b with { }).ToArray();
                    PresetMasters[Values[22]] = MasterGain;
                }
                break;
            case 48: _names[request.Payload[0]] = Encoding.ASCII.GetString(request.Payload[1..]); break;
            default:
                Values[request.Command] = Protocol.ScalarValue(request.Command, request.Payload);
                if (request.Command == TimeoutSetCommand) throw new TimeoutException("Simulated slow SET");
                if (request.Command == IOExceptionSetCommand) throw new IOException("Simulated SET I/O failure");
                if (request.Command == 22 && BandsFollowPreset)
                {
                    if (PresetBands.TryGetValue(Values[22], out var presetBands))
                        for (int i = 0; i < Bands.Length; i++) Bands[i] = presetBands[i];
                    if (PresetMasters.TryGetValue(Values[22], out var presetMaster)) MasterGain = presetMaster;
                }
                break;
        }
        return Task.CompletedTask;
    }
    public Task<byte[]> ExchangeAsync(byte[] report, Func<ProtocolFrame, bool> accept, CancellationToken cancellationToken = default)
    {
        if (!Protocol.TryDecode(report, out var request) || request!.Operation != Operation.Get) throw new Exception("Bad simulated GET");
        if (_hasWrite && FailVolumeReadAfterWrite && request.Command == 2) throw new TimeoutException("Simulated post-apply volume timeout");
        if (FailedReads.Contains(request.Command)) throw new IOException("Simulated removed device");
        if (UnsupportedReads.Contains(request.Command)) throw new TimeoutException("Simulated unsupported command");
        byte[] payload;
        if (request.Command == 48 && SlotNamePayloadOverrides.TryGetValue(request.Payload[0], out var nameOverride)) payload = nameOverride;
        else if (ReadPayloadOverrides.TryGetValue(request.Command, out var readOverride)) payload = readOverride;
        else payload = request.Command switch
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
