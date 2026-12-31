using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Melody.Core;

/// <summary>A complete, device-ready curve. Parsing never changes the editor or reads included files.</summary>
public sealed record EqImport(EqBand[] Bands, double MasterGain, int ActiveCount, int SkippedCount,
    IReadOnlyList<string> Adjustments, bool HasLimits)
{
    private const string Number = @"[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex Preamp = new($@"^Preamp\s*:\s*(?<gain>{Number})\s*dB$", Options);
    private static readonly Regex Off = new(@"^Filter\s*[0-9]*\s*:\s*OFF(?:\s+.*)?$", Options);
    private static readonly Regex Filter = new(
        $@"^Filter\s*[0-9]*\s*:\s*ON\s+(?<type>[a-z]+)\s+Fc\s+(?<hz>{Number})\s*Hz" +
        $@"(?:\s+Gain\s+(?<gain>{Number})\s*dB)?(?:\s+Q\s+(?<q>{Number}))?$", Options);

    public static EqImport Load(string path) => Parse(ReadText(path));

    // A .txt preset may also contain a native Melody JSON object.
    public static EqImport? LoadTextPreset(string path)
    {
        var text = ReadText(path);
        return text.AsSpan().TrimStart().StartsWith("{") ? null : Parse(text);
    }

    private static string ReadText(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 1024 * 1024) throw new InvalidDataException("Choose an EQ file no larger than 1 MiB.");
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    public static EqImport Parse(string text)
    {
        var bands = EqBand.FlatCurve();
        var changes = new List<string>();
        int count = 0, skipped = 0, lineNumber = 0;
        bool limited = false;
        double? master = null;
        InvalidDataException Error(string message) => new($"Line {lineNumber}: {message}");
        double Read(Group field)
        {
            if (!double.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
                throw Error("Expected a finite numeric value.");
            return number;
        }
        double Adjust(string name, double input, double min, double max, int digits, int filter = 0)
        {
            bool shelf = filter is 1 or 2;
            double raw = QDisplay.FromApo(input, filter);
            double capped = Math.Clamp(raw, min, max);
            double result = Math.Round(capped, digits, MidpointRounding.AwayFromZero);
            bool outside = raw != capped;
            limited |= outside;
            if (outside || shelf || raw != result)
            {
                string action = outside ? "Capped" : shelf ? "Converted and rounded" : "Rounded";
                changes.Add(FormattableString.Invariant($"Line {lineNumber} · {action} {name} {input} → {result}{(shelf ? " FiiO" : "")}"));
            }
            return result;
        }

        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } source)
        {
            lineNumber++;
            string line = source.Split('#', 2)[0].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("GraphicEQ", StringComparison.OrdinalIgnoreCase))
                throw Error("GraphicEQ curves are unsupported. Choose a ParametricEQ.txt or FixedBandEQ.txt file.");
            if (Off.IsMatch(line)) { skipped++; continue; }
            var preamp = Preamp.Match(line);
            if (preamp.Success)
            {
                if (master.HasValue) throw Error("Only one Preamp is supported.");
                master = Adjust("preamp (dB)", Read(preamp.Groups["gain"]), -12, 12, 1);
                continue;
            }
            var match = Filter.Match(line);
            if (!match.Success) throw Error("Unsupported or malformed command. Use Preamp or Filter with Fc, gain and Q as applicable.");
            if (count == bands.Length) throw Error("Melody supports at most ten active filters. Disable extra filters first.");
            var fields = match.Groups;
            string type = fields["type"].Value.ToUpperInvariant();
            int filter = type switch
            {
                "PK" or "PEQ" => 0,
                "LS" or "LSC" => 1,
                "HS" or "HSC" => 2,
                "BP" => 3,
                "LP" or "LPQ" => 4,
                "HP" or "HPQ" => 5,
                "AP" => 6,
                _ => throw Error($"Unsupported filter {type}.")
            };
            if ((filter <= 2) != fields["gain"].Success)
                throw Error(filter <= 2 ? $"{type} requires Gain in dB." : $"{type} does not accept Gain.");
            if (!fields["q"].Success && filter is 0 or 6) throw Error($"{type} requires Q.");
            int frequency = (int)Adjust("frequency (Hz)", Read(fields["hz"]), 20, 20000, 0);
            double gain = filter <= 2 ? Adjust("gain (dB)", Read(fields["gain"]), -12, 12, 1) : 0;
            double q = fields["q"].Success ? Read(fields["q"]) : 1 / Math.Sqrt(2);
            double deviceQ = Adjust("Q", q, 0.25, 8, 2, filter);
            bands[count] = new EqBand(count, frequency, gain, deviceQ, filter);
            bands[count].Validate();
            count++;
        }
        if (count == 0) throw new InvalidDataException("No active filters found. Choose a file with at least one enabled filter.");
        if (!master.HasValue) changes.Add("No preamp specified. Master gain defaults to 0 dB.");
        return new(bands, master ?? 0, count, skipped, changes, limited);
    }
}
