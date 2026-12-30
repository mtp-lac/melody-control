using System.Diagnostics;
using System.IO;
using System.Threading.Channels;
using Melody.Core;

internal static class TransportChecks
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> check)
    {
        await check("late reply arriving during pacing is drained before the next request", async () =>
        {
            var io = new FakeHidIo();
            await using var transport = new WindowsHidTransport(io, new DiagnosticLog(), controlTransfer: true);
            await transport.SendAsync(Protocol.Encode(Operation.Set, 1, 6, [0]));
            var stale = Protocol.Encode(Operation.Get, 100, 6, [1]);
            var fresh = Protocol.Encode(Operation.Get, 101, 6, [0]);
            io.OnSend = report =>
            {
                if (report[0] == Protocol.ReportId && report[5] == 6 && report[1] == (byte)Operation.Get)
                    io.Enqueue(fresh);
                return Task.CompletedTask;
            };
            var exchange = transport.ExchangeAsync(Protocol.Encode(Operation.Get, 2, 6, []), f => f.Command == 6 && f.Operation == Operation.Get);
            io.Enqueue(stale);
            var response = await exchange;
            Assert(Protocol.TryDecodeReply(response, out var frame) && frame!.Sequence == 101 && frame.Payload[0] == 0, "Stale reply was accepted");
        });

        await check("duplicate device response counter is rejected", async () =>
        {
            var io = new FakeHidIo();
            await using var transport = new WindowsHidTransport(io, new DiagnosticLog(), controlTransfer: true);
            int sends = 0;
            io.OnSend = report =>
            {
                if (report[0] == Protocol.ReportId && report[5] == 6 && report[1] == (byte)Operation.Get)
                {
                    sends++;
                    if (sends == 1) io.Enqueue(Protocol.Encode(Operation.Get, 100, 6, [1]));
                    else
                    {
                        io.Enqueue(Protocol.Encode(Operation.Get, 99, 6, [1]));
                        io.Enqueue(Protocol.Encode(Operation.Get, 100, 6, [1]));
                        io.Enqueue(Protocol.Encode(Operation.Get, 101, 6, [0]));
                    }
                }
                return Task.CompletedTask;
            };
            var first = await transport.ExchangeAsync(Protocol.Encode(Operation.Get, 1, 6, []), f => f.Command == 6);
            Assert(Protocol.TryDecodeReply(first, out var firstFrame) && firstFrame!.Sequence == 100, "First response was not accepted");
            var second = await transport.ExchangeAsync(Protocol.Encode(Operation.Get, 2, 6, []), f => f.Command == 6);
            Assert(Protocol.TryDecodeReply(second, out var secondFrame) && secondFrame!.Sequence == 101 && secondFrame.Payload[0] == 0, "Duplicate response was accepted");
        });

        await check("slow SET times out as uncertain and faults later requests", async () =>
        {
            var io = new FakeHidIo { OnSend = _ => Task.Delay(2200) };
            await using var transport = new WindowsHidTransport(io, new DiagnosticLog(), controlTransfer: true);
            var watch = Stopwatch.StartNew();
            await ExpectAsync<TimeoutException>(() => transport.SendAsync(Protocol.Encode(Operation.Set, 1, 33, [0])));
            Assert(watch.Elapsed < TimeSpan.FromSeconds(3), "SET timeout exceeded its bound");
            await ExpectAsync<IOException>(() => transport.SendAsync(Protocol.Encode(Operation.Set, 2, 6, [0])));
            await transport.DisposeAsync();
        });

        await check("disposal stays bounded while a native send is still pending", async () =>
        {
            var pending = new TaskCompletionSource();
            var io = new FakeHidIo { OnSend = _ => pending.Task };
            var transport = new WindowsHidTransport(io, new DiagnosticLog(), controlTransfer: true);
            var send = transport.SendAsync(Protocol.Encode(Operation.Set, 1, 33, [0]));
            await Task.Delay(100);
            var watch = Stopwatch.StartNew();
            await transport.DisposeAsync();
            Assert(watch.Elapsed < TimeSpan.FromSeconds(1), "Disposal waited indefinitely for a pending transfer");
            await ExpectAsync<OperationCanceledException>(() => send);
            pending.TrySetResult();
            await Task.Delay(100);
            Assert(io.Disposed, "Abandoned I/O was not disposed after its pending transfer completed");
        });

        await check("timed-out GET resynchronizes before the next same-command GET", async () =>
        {
            var io = new FakeHidIo();
            int commandSixSends = 0;
            io.OnSend = report =>
            {
                if (report[0] != Protocol.ReportId || report[1] != (byte)Operation.Get) return Task.CompletedTask;
                if (report[5] == 6)
                {
                    commandSixSends++;
                    if (commandSixSends == 2)
                    {
                        io.Enqueue(Protocol.Encode(Operation.Get, 100, 6, [1]));
                        io.Enqueue(Protocol.Encode(Operation.Get, 102, 6, [0]));
                    }
                }
                else if (report[5] == 11)
                {
                    io.Enqueue(Protocol.Encode(Operation.Get, 100, 6, [1]));
                    io.Enqueue(Protocol.Encode(Operation.Get, 101, 11, [1, 3, 0]));
                }
                return Task.CompletedTask;
            };
            await using var transport = new WindowsHidTransport(io, new DiagnosticLog(), controlTransfer: true);
            await using var client = new MelodyClient(transport, new DiagnosticLog());
            await ExpectAsync<TimeoutException>(() => client.GetSettingAsync(6));
            Assert(await client.GetSettingAsync(6) == 0, "The timed-out command's late reply was accepted as the next reading");
        });

        await check("version quirk rejects implausible numeric payload bytes", () =>
        {
            var bytes = Convert.FromHexString("07BB0B00220B03FFFFFFFF0000000000EEF2EE".PadRight(128, '0'));
            Assert(!Protocol.TryDecodeReply(bytes, out _), "Arbitrary three-byte version payload was accepted");
            return Task.CompletedTask;
        });
    }

    private static async Task ExpectAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
}

internal sealed class FakeHidIo : IHidIo
{
    private readonly Channel<byte[]> _incoming = Channel.CreateUnbounded<byte[]>();
    public Func<byte[], Task>? OnSend { get; set; }
    public bool Disposed { get; private set; }
    public void Enqueue(byte[] report) => _incoming.Writer.TryWrite(report);
    public async Task<int> ReadAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        if (!await _incoming.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) return 0;
        if (!_incoming.Reader.TryRead(out var report)) return 0;
        var count = Math.Min(buffer.Length, report.Length);
        report.AsSpan(0, count).CopyTo(buffer);
        return count;
    }
    public Task SendAsync(byte[] report, CancellationToken cancellationToken) => OnSend?.Invoke(report) ?? Task.CompletedTask;
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        _incoming.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}
