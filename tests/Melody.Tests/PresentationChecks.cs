using System.IO;
using Melody.Control;

internal static class PresentationChecks
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> check)
    {
        await check("finish and Q preferences round-trip independently with legacy settings", async () =>
        {
            string path = TempFile();
            try
            {
                File.WriteAllText(path, "{\"EqualizerApoQDisplay\":true}");
                var original = new MainViewModel(new SimulatedConnections(), path);
                Assert(original.IsWalnut && original.UseApoQ, "Legacy preferences lost their Q setting");
                original.IsMaple = true;
                await original.ShutdownAsync();
                var maple = new MainViewModel(new SimulatedConnections(), path);
                Assert(maple.IsMaple && maple.UseApoQ && !maple.HasPending, "Theme switch affected Q or staged edits");
                maple.UseApoQ = false;
                await maple.ShutdownAsync();
                var reloaded = new MainViewModel(new SimulatedConnections(), path);
                Assert(reloaded.IsMaple && !reloaded.UseApoQ, "Q change lost the selected finish");
                await reloaded.ShutdownAsync();
                File.WriteAllText(path, "{\"Theme\":\"Unknown\",\"EqualizerApoQDisplay\":true}");
                var fallback = new MainViewModel(new SimulatedConnections(), path);
                Assert(fallback.IsWalnut && fallback.UseApoQ, "Unrecognized finish did not fall back safely");
                await fallback.ShutdownAsync();
            }
            finally { File.Delete(path); }
        });
        await check("review identifies affected sections and undo removes just one change", () => WithDevice(vm =>
        {
            var volume = Row(vm, 2);
            volume.SliderValue = 31;
            Row(vm, 6).IsOn = true;
            vm.ReviewOpen = true;
            Assert(vm.SoundPending && vm.DevicePending && !vm.EqPending && vm.PendingCount == 2, "Incorrect section markers");
            var change = vm.PendingChanges.Single(c => c.Section == "Sound");
            Assert(change.Detail.Contains("20") && change.Detail.Contains("31"), "Review needs the old and new values");
            change.Undo();
            Assert(volume.ValueText == "20" && !vm.SoundPending && vm.DevicePending && vm.ReviewOpen, "Undo changed an unrelated edit");
            vm.PendingChanges.Single().Undo();
            Assert(!vm.HasPending && !vm.ReviewOpen && !vm.CanApply, "Empty review stayed open");
        }));
        await check("a shorter volume range never stages a coerced slider value", () => WithDevice(vm =>
        {
            var volume = Row(vm, 2);
            Row(vm, 12).Value = 0;
            volume.SliderValue = volume.Maximum;
            Assert(volume.Maximum == 60 && volume.ValueText == "93" && vm.PendingCount == 1 && !volume.IsDirty, "Slider silently changed the volume");
            Assert(vm.CanApply && !vm.CanSavePreset, "An old level outside the new range must be reread before export");
            volume.ValueText = "89";
            Assert(volume.HasError && !vm.CanApply && !vm.CanSavePreset, "Out-of-range volume was accepted");
            Row(vm, 12).Revert();
            Assert(volume.Maximum == 120 && !volume.HasError && vm.CanApply && vm.CanSavePreset, "Range change did not revalidate input");
            volume.ValueText = "invalid";
            Assert(vm.HasErrors && vm.CanDiscard && !vm.CanApply, "Invalid text should allow discard only");
            vm.PendingChanges.Single().Undo();
            Assert(volume.ValueText == "93" && !vm.HasErrors && !vm.HasPending, "Undo did not restore the original level");
        }, d => { d.Values[12] = 1; d.Values[2] = 93; }));
        await check("inactive and newly selected EQ presets cannot show or copy stale bands", () => WithDevice(vm =>
        {
            Assert(!vm.ShowCurve && !vm.CanCopyCurve && vm.CanCreateCurve, "EQ off exposed old bands");
            vm.EqPreset = 161;
            Assert(!vm.ShowCurve && !vm.EqEditable && !vm.CanCopyCurve && vm.CanApply, "Unloaded slot exposed the wrong bands");
            vm.PendingChanges.Single().Undo();
            Assert(!vm.HasPending && vm.EqPreset == 240, "Preset undo did not restore EQ off");
        }));
        await check("invalid EQ fields block Apply and export until corrected or undone", () => WithDevice(vm =>
        {
            var band = vm.Bands[0];
            band.FrequencyText = "19";
            band.GainText = "-2.55";
            band.QText = "0";
            vm.MasterGainText = "-";
            vm.SlotNames[0].Name = "Bad name";
            Assert(vm.PendingCount == 3 && vm.PendingChanges.All(c => c.HasError) && !vm.EqCanSelect, "Review missed invalid EQ entries");
            Assert(!vm.CanApply && !vm.CanSavePreset && vm.CanDiscard, "Unsafe actions remained enabled");
            band.FrequencyText = "70";
            band.GainText = "-2.5";
            Assert(band.HasError && !vm.CanApply, "Invalid Q was overlooked");
            band.QText = "1.5";
            vm.MasterGainText = "-2";
            vm.SlotNames[0].Name = "Bass";
            Assert(!vm.HasErrors && vm.CanApply && vm.CanSavePreset && !vm.EqCanSelect, "Corrected EQ fields stayed invalid");
            foreach (var change in vm.PendingChanges) change.Undo();
            Assert(!vm.HasPending && vm.EqCanSelect && vm.ShowCurve, "Undo left EQ selection locked");
        }, d => d.Values[22] = 160));
        await check("file confirmations stay visible while edits are pending and when offline", async () =>
        {
            string path = TempFile();
            var vm = new MainViewModel(new SimulatedConnections(new SimulatedDevice()), TempFile());
            try
            {
                vm.ExportLog(path);
                Assert(vm.ShowFooter && vm.FooterMessage.Contains(Path.GetFileName(path)), "Offline export missing confirmation");
                await vm.ConnectAsync();
                Row(vm, 2).Value = 42;
                vm.SavePreset(path);
                Assert(vm.HasPending && vm.FooterMessage.Contains(Path.GetFileName(path)), "Pending edits hid save confirmation");
                Row(vm, 2).Value = 32;
                Assert(!vm.FooterMessage.Contains(Path.GetFileName(path)), "Stale file message hid edit guidance");
            }
            finally { await vm.ShutdownAsync(); File.Delete(path); }
        });
        await check("import, retarget and undo keep a replacement curve together", () => WithDevice(vm =>
        {
            string path = TempFile();
            try
            {
                vm.TargetSlot = 162;
                vm.NewCurve(true);
                vm.MasterGainText = "-3";
                vm.Bands[4].GainText = "2.5";
                vm.SavePreset(path);
                vm.Revert();
                vm.TargetSlot = 160;
                vm.LoadPreset(path);
                Assert(vm.ShowCurve && vm.TargetSlot == 162 && vm.EqPreset == 162 && vm.PendingCount == 1, "Import lost its target slot");
                vm.TargetSlot = 161;
                Assert(vm.PendingChanges.Single().Title.Contains("USER2") && vm.EqPreset == 161, "Review did not follow the new target");
                Row(vm, 6).IsOn = true;
                vm.PendingChanges.Single(c => c.Section == "Equalizer").Undo();
                Assert(!vm.EqPending && vm.EqPreset == 0 && vm.Bands[4].Gain == 0 && vm.MasterGain == 0 && vm.DevicePending, "Curve undo changed other settings");
            }
            finally { File.Delete(path); }
        }, d => d.Values[22] = 0));
    }

    private static async Task WithDevice(Action<MainViewModel> test, Action<SimulatedDevice>? setup = null)
    {
        var device = new SimulatedDevice();
        setup?.Invoke(device);
        var vm = new MainViewModel(new SimulatedConnections(device), TempFile());
        try
        {
            await vm.ConnectAsync();
            test(vm);
            Assert(device.Writes.Count == 0, "Local editing sent a device command");
        }
        finally { await vm.ShutdownAsync(); }
    }

    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"melody-ui-{Guid.NewGuid()}.json");
    private static SettingRow Row(MainViewModel vm, byte command) => vm.Settings.Single(s => s.Definition.Command == command);
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
}
