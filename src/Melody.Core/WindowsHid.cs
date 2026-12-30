using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Win32.SafeHandles;

namespace Melody.Core;

public sealed record HidDeviceInfo(string Path, string Product, ushort Version, int InputLength, int OutputLength);

internal static class NativeHid
{
    internal static IOException IoError(string message, int? error = null) => new(message, new Win32Exception(error ?? Marshal.GetLastWin32Error()));

    [StructLayout(LayoutKind.Sequential)] internal struct InterfaceData { public int Size; public Guid ClassGuid; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] internal struct Attributes { public int Size; public ushort Vendor, Product, Version; }
    [StructLayout(LayoutKind.Sequential)] internal struct Caps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort LinkCount, InputButtons, InputValues, InputIndices, OutputButtons, OutputValues, OutputIndices, FeatureButtons, FeatureValues, FeatureIndices;
    }
    [DllImport("hid.dll")] internal static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr list, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr list, ref InterfaceData data, IntPtr detail, uint size, out uint required, IntPtr device);
    [DllImport("setupapi.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr list);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] internal static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_GetAttributes(SafeFileHandle handle, ref Attributes attributes);
    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_GetProductString(SafeFileHandle handle, byte[] buffer, uint length);
    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] internal static extern int HidP_GetCaps(IntPtr data, out Caps caps);
    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_SetOutputReport(SafeFileHandle handle, byte[] buffer, int length);
}

public static class MelodyDevices
{
    public static IReadOnlyList<HidDeviceInfo> Enumerate()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Melody Control requires Windows.");
        NativeHid.HidD_GetHidGuid(out var guid);
        var list = NativeHid.SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, 18);
        if (list == new IntPtr(-1)) throw NativeHid.IoError("Cannot enumerate Windows HID devices.");
        var devices = new List<HidDeviceInfo>();
        try
        {
            for (uint index = 0; ; index++)
            {
                var data = new NativeHid.InterfaceData { Size = Marshal.SizeOf<NativeHid.InterfaceData>() };
                if (!NativeHid.SetupDiEnumDeviceInterfaces(list, IntPtr.Zero, ref guid, index, ref data))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == 259) break;
                    throw NativeHid.IoError("Cannot enumerate Windows HID interfaces.", error);
                }
                var detailAvailable = NativeHid.SetupDiGetDeviceInterfaceDetailW(list, ref data, IntPtr.Zero, 0, out var required, IntPtr.Zero);
                var detailError = Marshal.GetLastWin32Error();
                if (!detailAvailable && detailError != 122) throw NativeHid.IoError("Cannot query a Windows HID interface path.", detailError);
                if (required < 6) throw new IOException("Windows returned an invalid HID interface path size.");
                var detail = Marshal.AllocHGlobal(checked((int)required));
                string? path;
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!NativeHid.SetupDiGetDeviceInterfaceDetailW(list, ref data, detail, required, out _, IntPtr.Zero)) throw NativeHid.IoError("Cannot read a Windows HID interface path.");
                    path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                }
                finally { Marshal.FreeHGlobal(detail); }
                if (path is null || !path.Contains("vid_2972&pid_0126", StringComparison.OrdinalIgnoreCase)) continue;
                using var handle = NativeHid.CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid) throw NativeHid.IoError("Cannot inspect the Melody HID interface. Reconnect the device and try again.");
                var attributes = new NativeHid.Attributes { Size = Marshal.SizeOf<NativeHid.Attributes>() };
                if (!NativeHid.HidD_GetAttributes(handle, ref attributes)) throw NativeHid.IoError("Cannot read Melody HID attributes.");
                if (attributes.Vendor != 0x2972 || attributes.Product != 0x0126) continue;
                if (!NativeHid.HidD_GetPreparsedData(handle, out var preparsed)) throw NativeHid.IoError("Cannot read the Melody HID descriptor.");
                try
                {
                    if (NativeHid.HidP_GetCaps(preparsed, out var caps) != 0x00110000 || caps.InputLength != 64 || caps.OutputLength != 64) continue;
                    var product = new byte[256];
                    var name = NativeHid.HidD_GetProductString(handle, product, 256) ? Encoding.Unicode.GetString(product).TrimEnd('\0') : DeviceProfile.Model;
                    devices.Add(new(path, name, attributes.Version, caps.InputLength, caps.OutputLength));
                }
                finally { NativeHid.HidD_FreePreparsedData(preparsed); }
            }
        }
        finally { NativeHid.SetupDiDestroyDeviceInfoList(list); }
        return devices;
    }
}

public interface IReportTransport : IAsyncDisposable
{
    Task SendAsync(byte[] report, CancellationToken cancellationToken = default);
    Task<byte[]> ExchangeAsync(byte[] report, Func<ProtocolFrame, bool> accept, CancellationToken cancellationToken = default);
}

internal interface IHidIo : IAsyncDisposable
{
    Task<int> ReadAsync(byte[] buffer, CancellationToken cancellationToken);
    Task SendAsync(byte[] report, CancellationToken cancellationToken);
}

internal sealed class WindowsHidIo : IHidIo
{
    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;
    private readonly bool _controlTransfer;
    private int _disposed;

    public WindowsHidIo(string path, bool controlTransfer)
    {
        _controlTransfer = controlTransfer;
        _handle = NativeHid.CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (_handle.IsInvalid)
        {
            var error = NativeHid.IoError("Cannot open Melody. Close other device-control applications and reconnect.");
            _handle.Dispose();
            throw error;
        }
        try { _stream = new FileStream(_handle, FileAccess.ReadWrite, 64, true); }
        catch { _handle.Dispose(); throw; }
    }

    public Task<int> ReadAsync(byte[] buffer, CancellationToken cancellationToken) => _stream.ReadAsync(buffer, cancellationToken).AsTask();

    public Task SendAsync(byte[] report, CancellationToken cancellationToken)
    {
        if (_controlTransfer)
        {
            // The native control transfer is synchronous and cannot be cancelled once
            // it starts. Run it on a worker and let the caller race it against a timeout.
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!NativeHid.HidD_SetOutputReport(_handle, report, report.Length))
                    throw NativeHid.IoError("HID control output failed. Reconnect Melody and read its current settings.");
            }, CancellationToken.None);
        }
        return _stream.WriteAsync(report, cancellationToken).AsTask();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _stream.DisposeAsync().ConfigureAwait(false);
        _handle.Dispose();
    }
}

/// <summary>One continuously pending overlapped read, serialized requests, strict packet validation.</summary>
public sealed class WindowsHidTransport : IReportTransport
{
    private readonly IHidIo _io;
    private readonly DiagnosticLog _log;
    private readonly Channel<byte[]> _received = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Task _reader;
    private readonly bool _controlTransfer;
    private DateTime _lastSend = DateTime.MinValue;
    private volatile bool _disposed;
    private int _faulted;
    private Task? _pendingSend;
    private ushort? _lastResponseSequence;

    public WindowsHidTransport(HidDeviceInfo device, DiagnosticLog log, bool controlTransfer = true)
        : this(new WindowsHidIo(device.Path, controlTransfer), log, controlTransfer, device) { }

    internal WindowsHidTransport(IHidIo io, DiagnosticLog log, bool controlTransfer = true)
        : this(io, log, controlTransfer, null) { }

    private WindowsHidTransport(IHidIo io, DiagnosticLog log, bool controlTransfer, HidDeviceInfo? device)
    {
        _io = io;
        _log = log;
        _controlTransfer = controlTransfer;
        _reader = ReadLoopAsync();
        _log.Write(device is null
            ? $"Opened HID transport; transport {(_controlTransfer ? "control output" : "overlapped output")}."
            : $"Opened {device.Product}, USB 2972:0126, revision {device.Version:X4}; transport {(_controlTransfer ? "control output" : "overlapped output")}.");
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var bytes = new byte[64];
                var read = await _io.ReadAsync(bytes, _stop.Token).ConfigureAwait(false);
                if (read == 0) throw new IOException("Melody disconnected.");
                if (read != bytes.Length) Array.Resize(ref bytes, read);
                _log.Write($"RX {Convert.ToHexString(bytes)}");
                if (!_received.Writer.TryWrite(bytes)) break;
            }
        }
        catch (Exception e) when (_stop.IsCancellationRequested && e is OperationCanceledException or ObjectDisposedException or IOException) { }
        catch (Exception e) { _received.Writer.TryComplete(e); _log.Write($"HID read stopped: {e.Message}"); }
        finally { _received.Writer.TryComplete(); }
    }

    public async Task<byte[]> ExchangeAsync(byte[] report, Func<ProtocolFrame, bool> accept, CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfUnavailable();
            while (_received.Reader.TryRead(out _)) { }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await WriteReportAsync(report, timeout.Token, discardPendingBeforeSend: true).ConfigureAwait(false);
            while (await _received.Reader.WaitToReadAsync(timeout.Token).ConfigureAwait(false))
                while (_received.Reader.TryRead(out var response))
                    if (Protocol.TryDecodeReply(response, out var frame) && IsNewerResponse(frame!.Sequence) && accept(frame))
                    {
                        _lastResponseSequence = frame.Sequence;
                        return response;
                    }
            throw new IOException("Melody disconnected before its reply arrived.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_stop.IsCancellationRequested)
        {
            throw new TimeoutException("Melody did not return a matching, valid reply within two seconds.");
        }
        finally
        {
            ScheduleIoDisposalIfAbandoned();
            _gate.Release();
        }
    }

    private async Task WriteReportAsync(byte[] report, CancellationToken token, bool discardPendingBeforeSend = false)
    {
        var delay = 100 - (DateTime.UtcNow - _lastSend).TotalMilliseconds;
        if (delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(delay), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (discardPendingBeforeSend) while (_received.Reader.TryRead(out _)) { }
        _log.Write($"TX {Convert.ToHexString(report)}");
        _lastSend = DateTime.UtcNow;
        var sendTask = _io.SendAsync(report, token);
        try
        {
            await sendTask.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!sendTask.IsCompleted)
        {
            // A native transfer that is still running must not be raced by another
            // request or block disposal. Mark the transport unusable and detach it.
            Interlocked.Exchange(ref _faulted, 1);
            _pendingSend = sendTask;
            _received.Writer.TryComplete(new IOException("Melody HID write did not complete. Reconnect and read its current settings."));
            ScheduleIoDisposalAfter(sendTask);
            throw;
        }
        finally
        {
            if (sendTask.IsCompleted && ReferenceEquals(_pendingSend, sendTask)) _pendingSend = null;
            if (_disposed && sendTask.IsCompleted) ScheduleIoDisposalAfter(sendTask);
        }
    }

    private void ScheduleIoDisposalAfter(Task sendTask)
    {
        _ = sendTask.ContinueWith(async completed =>
        {
            try { await completed.ConfigureAwait(false); } catch { }
            try { await _io.DisposeAsync().ConfigureAwait(false); } catch { }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
    }

    public async Task SendAsync(byte[] report, CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfUnavailable();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await WriteReportAsync(report, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_stop.IsCancellationRequested)
        {
            throw new TimeoutException("Melody did not complete the HID write within two seconds. Reconnect and read its current settings.");
        }
        finally
        {
            ScheduleIoDisposalIfAbandoned();
            _gate.Release();
        }
    }

    private void ScheduleIoDisposalIfAbandoned()
    {
        if (_disposed && _pendingSend is null) ScheduleIoDisposalAfter(Task.CompletedTask);
    }

    private bool IsNewerResponse(ushort sequence)
    {
        if (_lastResponseSequence is not { } last) return true;
        var delta = unchecked((ushort)(sequence - last));
        return delta is > 0 and < 0x8000;
    }

    private void ThrowIfUnavailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _faulted) != 0)
            throw new IOException("Melody HID transport is unavailable after an incomplete transfer. Reconnect and read its current settings.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _stop.CancelAsync();
        var entered = await _gate.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
        if (!entered)
        {
            _log.Write("Closed Melody HID connection (in-flight transfer abandoned).");
            return;
        }
        try
        {
            var pending = _pendingSend;
            if (pending is { IsCompleted: false })
            {
                ScheduleIoDisposalAfter(pending);
                _log.Write("Closed Melody HID connection (in-flight transfer left to finish).");
                return;
            }
            await _io.DisposeAsync().ConfigureAwait(false);
            try { await _reader.ConfigureAwait(false); } catch (OperationCanceledException) { } catch (IOException) { }
            _log.Write("Closed Melody HID connection.");
        }
        finally { _gate.Release(); }
    }
}
