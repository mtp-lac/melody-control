using Melody.Core;
using System.Text.Json;

var log = new DiagnosticLog();
log.Changed += () => { };
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
var output = args.SkipWhile(a => a != "--output").Skip(1).FirstOrDefault() ?? Path.Combine(root, "docs/hardware-readback.json");
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
var results = new Dictionary<string, object?>();
try
{
    var devices = MelodyDevices.Enumerate();
    results["devices"] = devices;
    if (devices.Count != 1) throw new IOException($"Expected one Melody; found {devices.Count}.");
    await using var client = new MelodyClient(new WindowsHidTransport(devices[0], log, !args.Contains("--interrupt-output")), log);
    var queryIndex = Array.IndexOf(args, "--query");
    if (args.Contains("--test-indicator-and-restore"))
    {
        int original = await client.GetSettingAsync(6);
        if (original is not (0 or 1)) throw new InvalidDataException("The indicator value is not a verified toggle.");
        results["originalIndicator"] = original;
        try
        {
            await client.SetSettingVerifiedAsync(6, 1 - original);
            results["changedAndVerified"] = true;
        }
        finally
        {
            await client.SetSettingVerifiedAsync(6, original);
            results["restoredAndVerified"] = true;
        }
    }
    else if (queryIndex >= 0)
    {
        var command = byte.Parse(args[queryIndex + 1]);
        if (command is not (2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 11 or 12 or 13 or 18 or 22 or 23 or 32 or 50)) throw new ArgumentException("This probe allows known, read-only queries only.");
        results["payload"] = await client.RequestAsync(Operation.Get, command);
    }
    else
    {
        results["version"] = await client.GetVersionAsync();
        var readings = new Dictionary<string, object?>();
        foreach (var command in new byte[] { 9, 12, 2, 3, 4, 5, 6, 7, 8, 13, 18, 32, 50, 22 })
            try { readings[command.ToString()] = await client.GetSettingAsync(command); }
            catch (Exception e) { readings[command.ToString()] = new { error = e.Message }; }
        results["settings"] = readings;
        try { results["masterGain"] = await client.GetMasterGainAsync(); } catch (Exception e) { results["masterGainError"] = e.Message; }
        var bands = new List<object>();
        for (int i = 0; i < 10; i++)
            try { bands.Add(await client.GetBandAsync(i)); } catch (Exception e) { bands.Add(new { index = i, error = e.Message }); }
        results["bands"] = bands;
        var names = new Dictionary<byte, string>();
        foreach (byte slot in new byte[] { 160, 161, 162 })
            try { names[slot] = await client.GetSlotNameAsync(slot); } catch (Exception e) { names[slot] = "ERROR: " + e.Message; }
        results["slotNames"] = names;
    }
    results["success"] = true;
}
catch (Exception e) { results["success"] = false; results["error"] = e.ToString(); Environment.ExitCode = 1; }
finally
{
    results["timestamp"] = DateTimeOffset.Now;
    File.WriteAllText(output, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllText(Path.ChangeExtension(output, ".log"), log.ExportText());
    Console.WriteLine(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine(log.Text);
}
