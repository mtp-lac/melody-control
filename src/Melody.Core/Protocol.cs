using System.Buffers.Binary;
using System.Text;

namespace Melody.Core;

public enum Operation : byte { Set = 0xAA, Get = 0xBB }
public sealed record ProtocolFrame(Operation Operation, ushort Sequence, byte Command, byte[] Payload);

/// <summary>FiiO builder 101 framing, derived from the official reference. Offsets exclude the report ID.</summary>
public static class Protocol
{
    public const byte ReportId = 7;
    public const int ReportLength = 64;
    public static byte Crc(ReadOnlySpan<byte> bytes)
    {
        byte crc = 0;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (byte)((crc >> 1) ^ ((crc & 1) != 0 ? 0x8C : 0));
        }
        return crc;
    }

    public static byte[] Encode(Operation operation, ushort sequence, byte command, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > 55) throw new ArgumentOutOfRangeException(nameof(payload));
        var report = new byte[ReportLength];
        report[0] = ReportId;
        var frame = report.AsSpan(1);
        frame[0] = (byte)operation;
        frame[1] = operation == Operation.Get ? (byte)0x0B : (byte)0x0A;
        BinaryPrimitives.WriteUInt16BigEndian(frame[2..], sequence);
        frame[4] = command;
        frame[5] = (byte)payload.Length;
        payload.CopyTo(frame[6..]);
        frame[6 + payload.Length] = Crc(frame[..(6 + payload.Length)]);
        frame[7 + payload.Length] = 0xEE;
        return report;
    }

    public static bool TryDecode(ReadOnlySpan<byte> report, out ProtocolFrame? result)
        => Decode(report, false, out result);

    // Melody 1.3.0 replies omit the request CRC/EE trailer and zero-pad the HID report.
    // Preserve strict CRC checks for requests and for replies that carry a trailer.
    public static bool TryDecodeReply(ReadOnlySpan<byte> report, out ProtocolFrame? result)
        => Decode(report, true, out result);

    private static bool Decode(ReadOnlySpan<byte> report, bool allowZeroTrailer, out ProtocolFrame? result)
    {
        result = null;
        if (report.Length < 9 || report[0] != ReportId) return false;
        var frame = report[1..];
        if (!((frame[0] == 0xAA && frame[1] == 0x0A) || (frame[0] == 0xBB && frame[1] == 0x0B))) return false;
        int length = frame[5];
        if (length > 55 || frame.Length < length + 8) return false;
        bool checkedTrailer = frame[length + 7] == 0xEE && Crc(frame[..(length + 6)]) == frame[length + 6];
        // Version replies contain three numeric bytes and omit CRC/EE. Remaining buffer bytes can be stale.
        bool zeroTrailer = allowZeroTrailer && frame[4] == 11 && length == 3 && report.Length == ReportLength &&
            frame[6] <= 99 && frame[7] <= 99 && frame[8] <= 99;
        // Firmware 1.3.0 inserts an additional EE after a slot's fixed eight-character name.
        bool nameTrailer = allowZeroTrailer && frame[4] == 48 && length == 9 && frame.Length >= length + 9 &&
            frame[length + 6] == 0xEE && frame[length + 8] == 0xEE && Crc(frame[..(length + 7)]) == frame[length + 7];
        if (!checkedTrailer && !zeroTrailer && !nameTrailer) return false;
        result = new((Operation)frame[0], BinaryPrimitives.ReadUInt16BigEndian(frame[2..]), frame[4], frame.Slice(6, length).ToArray());
        return true;
    }

    public static byte[] ScalarPayload(byte command, int value)
    {
        if (command == 7)
        {
            if (value is < -12 or > 12) throw new ArgumentOutOfRangeException(nameof(value));
            return value < 0 ? [unchecked((byte)value), 0] : [0, (byte)value];
        }
        if (value is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(value));
        return [(byte)value];
    }

    public static int ScalarValue(byte command, ReadOnlySpan<byte> payload)
    {
        if (command == 7)
        {
            if (payload.Length != 2) throw new InvalidDataException("Expected two channel-balance bytes.");
            if (payload[0] == 0 && payload[1] <= 12) return payload[1];
            if (payload[1] == 0 && payload[0] <= 12) return -payload[0];
            if (payload[1] == 0 && payload[0] >= 244) return unchecked((sbyte)payload[0]);
            throw new InvalidDataException("Unknown channel-balance representation returned by Melody.");
        }
        if (payload.Length != 1) throw new InvalidDataException($"Command {command} returned {payload.Length} value bytes; expected one.");
        return payload[0];
    }

    public static byte[] GainPayload(double gain)
    {
        if (!double.IsFinite(gain) || gain is < -12 or > 12) throw new ArgumentOutOfRangeException(nameof(gain));
        if (!IsRepresentable(gain, 10)) throw new ArgumentException("Gain must use 0.1 dB steps.", nameof(gain));
        var result = new byte[2];
        BinaryPrimitives.WriteInt16BigEndian(result, checked((short)Math.Round(gain * 10, MidpointRounding.AwayFromZero)));
        return result;
    }
    // Accept ordinary binary floating-point noise, but never round a meaningful extra digit.
    internal static bool IsRepresentable(double value, int scale)
        => double.IsFinite(value) && Math.Abs(value * scale - Math.Round(value * scale, MidpointRounding.AwayFromZero)) <= 1e-8;
    public static double GainValue(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != 2) throw new InvalidDataException("Expected two gain bytes.");
        return BinaryPrimitives.ReadInt16BigEndian(payload) / 10.0;
    }
    public static byte[] BandPayload(EqBand band)
    {
        band.Validate();
        var result = new byte[8];
        result[0] = (byte)band.Index;
        GainPayload(band.Gain).CopyTo(result, 1);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(3), checked((ushort)band.Frequency));
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(5), checked((ushort)Math.Round(band.Q * 100, MidpointRounding.AwayFromZero)));
        result[7] = (byte)band.Filter;
        return result;
    }
    public static EqBand BandValue(ReadOnlySpan<byte> payload, int expectedIndex)
    {
        if (payload.Length != 8 || payload[0] != expectedIndex) throw new InvalidDataException("EQ band reply does not match the requested band.");
        var result = new EqBand(expectedIndex, BinaryPrimitives.ReadUInt16BigEndian(payload[3..]), GainValue(payload.Slice(1, 2)), BinaryPrimitives.ReadUInt16BigEndian(payload[5..]) / 100.0, payload[7]);
        if (result.Frequency == 0 && result.Q == 0 && result.Gain == 0 && result.Filter == 0)
            throw new InvalidDataException("Device returned an inactive EQ band. Apply an EQ preset to load its bands, or create a local curve.");
        result.Validate();
        return result;
    }
    public static byte[] NamePayload(byte slot, string name)
    {
        ValidateSlot(slot);
        if (name is null) throw new ArgumentException("A slot name cannot be null.", nameof(name));
        if (name.Length > 8 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) throw new ArgumentException("A slot name may contain up to eight letters, digits, or underscores.");
        var encoded = Encoding.UTF8.GetBytes(name);
        return [slot, .. encoded];
    }
    public static void ValidateSlot(int slot)
    {
        if (slot is < 160 or > 162) throw new ArgumentOutOfRangeException(nameof(slot), "Choose USER1, USER2, or USER3.");
    }
}
