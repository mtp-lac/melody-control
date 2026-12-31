using System.IO;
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
        await check("EQ text import stages one undoable curve and verifies the retargeted slot on Apply", async () =>
        {
            var device = new SimulatedDevice { BandsFollowPreset = true };
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync();
                vm.TargetSlot = 161;
                vm.SlotNames[0].Name = "KEEP";
                vm.Settings.Single(s => s.Definition.Command == 6).Value = 1;
                var curve = EqImport.Parse("Preamp: -2.6 dB\nFilter: ON LSC Fc 100 Hz Gain 3 dB Q 1");
                vm.ImportCurve(curve);
                Assert(vm.EqPreset == 161 && vm.MasterGain == -2.6 && vm.PendingCount == 3, "Import destination or edit count");
                vm.PendingChanges.Single(c => c.Title.StartsWith("Save curve")).Undo();
                Assert(vm.EqPreset == 240 && vm.PendingCount == 2 && vm.SlotNames[0].Name == "KEEP", "Undo lost unrelated edits");
                vm.NewCurve(false);
                vm.Bands[1].QText = "bad";
                vm.ImportCurve(curve);
                vm.TargetSlot = 162;
                Assert(vm.CanApply && device.Writes.Count == 0 && vm.Bands[0].DeviceQ == "1.41", "Invalid staged curve or premature write");
                await vm.ApplyAsync();
                Assert(device.PresetBands[162].SequenceEqual(curve.Bands) && device.PresetMasters[162] == -2.6, "Wrong saved curve");
                Assert(!vm.HasPending && vm.SlotNames[0].Name == "KEEP" && device.Values[6] == 1, "Apply or verification failed");
            }
            finally { await vm.ShutdownAsync(); }
        });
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

    public static async Task StateFixesAsync(Func<string, Func<Task>, Task> check)
    {
        await check("copy curve is refused until a staged preset selection is loaded", async () =>
        {
            var device = new SimulatedDevice { MasterGain = 0, BandsFollowPreset = true };
            device.Values[22] = 160;
            for (int i = 0; i < 10; i++) device.Bands[i] = new EqBand(i, 1000, -3, 1, 0);
            device.PresetBands[2] = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 5, 1, 0)).ToArray();
            device.PresetBands[162] = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 0, 1, 0)).ToArray();
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync(); vm.TargetSlot = 162; vm.EqPreset = 2;
                Assert(!vm.CanCopyCurve, "Copy stayed enabled while a different preset was staged");
                try { vm.NewCurve(true); throw new Exception("Copy accepted the previously read curve"); }
                catch (InvalidDataException) { }
                Assert(vm.EqPreset == 2 && vm.PendingCount == 1 && vm.Bands[0].Gain == -3, "Copy mutated the staged selection");
                await vm.ApplyAsync();
                Assert(device.Values[22] == 2 && device.Bands[0].Gain == 5, "Staged selection did not load after refusal");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("changing target after staging retargets the local curve", async () =>
        {
            var device = new SimulatedDevice { MasterGain = 0 };
            device.Values[22] = 160;
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync(); vm.NewCurve(false);
                Assert(vm.EqPreset == 160 && !vm.EqCanSelect, "Staged local curve did not lock preset selection");
                vm.TargetSlot = 161;
                Assert(vm.EqPreset == 161, "Target change did not retarget the staged curve");
                vm.EqPreset = 162;
                Assert(vm.EqPreset == 161, "Preset dropdown retargeted a staged local curve");
                await vm.ApplyAsync();
                Assert(device.Values[22] == 161 && device.Writes.Contains(25) && vm.PendingCount == 0, "Apply saved the old slot");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("pending master edit cannot cross to a staged selection", async () =>
        {
            var device = new SimulatedDevice { MasterGain = 0 };
            device.Values[22] = 160;
            var vm = Create(new SimulatedConnections(device));
            var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync(); vm.MasterGain = -2; vm.EqPreset = 161;
                try { await vm.ApplyAsync(); throw new Exception("Master edit crossed to the staged slot"); }
                catch (InvalidDataException) { }
                Assert(device.Writes.Count == 0 && vm.HasPending && vm.MasterGain == -2, "Blocked Apply wrote or lost the edit");
                try { vm.SavePreset(path); throw new Exception("Export paired the old master with the new selection"); }
                catch (InvalidDataException) { }
                Assert(!File.Exists(path), "Blocked export wrote a preset file");
            }
            finally { if (File.Exists(path)) File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("master-only preset applies even when equal to the old slot master", async () =>
        {
            var device = new SimulatedDevice { MasterGain = -3, BandsFollowPreset = true };
            device.Values[22] = 160; device.PresetMasters[160] = -3; device.PresetMasters[161] = 0;
            for (int i = 0; i < 10; i++) device.Bands[i] = new EqBand(i, 1000, -3, 1, 0);
            device.PresetBands[161] = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 7, 1, 0)).ToArray();
            var vm = Create(new SimulatedConnections(device));
            var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync();
                new PresetDocument(1, DeviceProfile.Model, "Master only", new(), 161, -3, null, null).Save(path);
                vm.LoadPreset(path);
                Assert(vm.MasterDirty && vm.MasterGain == -3, "Imported master was not marked pending");
                await vm.ApplyAsync();
                Assert(device.Values[22] == 161 && device.MasterGain == -3 && device.Writes.Contains(23) && device.Writes.Contains(25), "Imported master was lost");
                Assert(vm.PendingCount == 0 && vm.MasterGain == -3, "Verified import stayed pending or changed");
            }
            finally { if (File.Exists(path)) File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("bands-only import requires the loaded slot or an explicit master gain", async () =>
        {
            var device = new SimulatedDevice { MasterGain = -3, BandsFollowPreset = true };
            device.Values[22] = 160; device.PresetMasters[160] = -3; device.PresetMasters[161] = 0;
            for (int i = 0; i < 10; i++) device.Bands[i] = new EqBand(i, 1000, -3, 1, 0);
            var vm = Create(new SimulatedConnections(device));
            var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync();
                var bands = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 2, 1, 0)).ToArray();
                new PresetDocument(1, DeviceProfile.Model, "Bands only", new(), 161, null, bands, null).Save(path);
                try { vm.LoadPreset(path); throw new Exception("Cross-slot bands-only preset was accepted"); }
                catch (InvalidDataException) { }
                Assert(vm.EqPreset == 160 && vm.PendingCount == 0 && device.Writes.Count == 0, "Rejected import staged state");
                new PresetDocument(1, DeviceProfile.Model, "Same slot bands", new(), 160, null, bands, null).Save(path);
                vm.LoadPreset(path); await vm.ApplyAsync();
                Assert(device.Values[22] == 160 && device.MasterGain == -3 && device.Bands[0].Gain == 2 && vm.PendingCount == 0, "Same-slot bands-only import changed the master");
            }
            finally { if (File.Exists(path)) File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("bands-only import follows the slot that owns the pending master", async () =>
        {
            var device = new SimulatedDevice { MasterGain = -3, BandsFollowPreset = true };
            device.Values[22] = 160; device.PresetMasters[160] = -3; device.PresetMasters[161] = -3;
            for (int i = 0; i < 10; i++) device.Bands[i] = new EqBand(i, 1000, -3, 1, 0);
            device.PresetBands[160] = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 7, 1, 0)).ToArray();
            device.PresetBands[161] = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 8, 1, 0)).ToArray();
            var vm = Create(new SimulatedConnections(device));
            var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync(); vm.TargetSlot = 161; vm.NewCurve(false);
                var bands = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 2, 1, 0)).ToArray();
                new PresetDocument(1, DeviceProfile.Model, "Other slot bands", new(), 160, null, bands, null).Save(path);
                int pending = vm.PendingCount;
                try { vm.LoadPreset(path); throw new Exception("Bands-only import for a slot not owning the master was accepted"); }
                catch (InvalidDataException) { }
                Assert(vm.EqPreset == 161 && vm.MasterGain == 0 && vm.PendingCount == pending && device.Writes.Count == 0, "Rejected bands-only import mutated the local curve");
                new PresetDocument(1, DeviceProfile.Model, "Owned slot bands", new(), 161, null, bands, null).Save(path);
                vm.LoadPreset(path);
                await vm.ApplyAsync();
                Assert(device.Values[22] == 161 && device.MasterGain == 0 && device.Bands[0].Gain == 2 && vm.PendingCount == 0, "Bands-only import for the owned slot did not apply its master");
                Assert(device.PresetMasters[160] == -3, "The other slot's master was changed");
            }
            finally { if (File.Exists(path)) File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("partial EQ apply locks editing and Revert until a fresh read", async () =>
        {
            var device = new SimulatedDevice { MasterGain = -3, BandsFollowPreset = true, FailBandWriteAt = 3 };
            device.Values[22] = 160; device.PresetMasters[160] = -3; device.PresetMasters[161] = 0;
            for (int i = 0; i < 10; i++) device.Bands[i] = new EqBand(i, 1000, -3, 1, 0);
            device.PresetBands[161] = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 7, 1, 0)).ToArray();
            var vm = Create(new SimulatedConnections(device, device));
            var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync();
                var bands = Enumerable.Range(0, 10).Select(i => new EqBand(i, 1000, 5, 1, 0)).ToArray();
                new PresetDocument(1, DeviceProfile.Model, "Partial apply", new(), 161, 1, bands, null).Save(path);
                vm.LoadPreset(path);
                await ExpectAsync<IOException>(vm.ApplyAsync);
                Assert(vm.IsConnected && !vm.CanInteract && !vm.CanApply && vm.HasPending, "Failed Apply left editing enabled");
                Assert(device.Values[22] == 161 && device.Bands[0].Gain == 5 && device.Bands[3].Gain == 7, "Fixture did not leave a partial device state");
                int pending = vm.PendingCount;
                vm.Revert();
                Assert(vm.PendingCount == pending && vm.EqPreset == 161, "Revert bypassed the uncertain-device lock");
                Assert(vm.Status.Contains("Read the device", StringComparison.OrdinalIgnoreCase), "Revert did not direct a refresh: " + vm.Status);
                try { vm.SavePreset(path); throw new Exception("Preset export bypassed the refresh lock"); }
                catch (InvalidDataException) { }
                try { vm.LoadPreset(path); throw new Exception("Preset import bypassed the refresh lock"); }
                catch (InvalidDataException) { }
                device.FailBandWriteAt = -1;
                await vm.ConnectAsync();
                Assert(vm.IsConnected && vm.CanInteract && vm.PendingCount == 0 && vm.EqPreset == 161, "Fresh read did not restore an editable state");
                Assert(vm.Bands[0].Gain == 5 && vm.Bands[3].Gain == 7 && vm.MasterGain == 0, "Fresh read did not show actual device state");
            }
            finally { if (File.Exists(path)) File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("poll disconnect preserves pending edits until reconnect", async () =>
        {
            var device = new SimulatedDevice();
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync();
                vm.Settings.Single(s => s.Definition.Command == 6).Value = 1;
                device.FailedReads.Add(9);
                await vm.PollQuietlyAsync();
                Assert(!vm.IsConnected && !vm.CanInteract && vm.HasPending && vm.PendingCount == 1, "Pending edits were lost on disconnect");
                Assert(vm.Settings.Single(s => s.Definition.Command == 6).Value == 1, "Staged value was lost on disconnect");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("optional volume refresh failure after a mode change does not fail Apply", async () =>
        {
            var device = new SimulatedDevice { FailVolumeReadAfterWrite = true };
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync();
                vm.Settings.Single(s => s.Definition.Command == 12).Value = 1;
                await vm.ApplyAsync();
                Assert(device.Values[12] == 1 && vm.PendingCount == 0 && vm.IsConnected, "Verified Apply failed on the optional refresh");
                Assert(vm.Status == "Applied changes verified by readback.", "Apply did not report verified success");
                Assert(!vm.Settings.Single(s => s.Definition.Command == 2).Supported && vm.VolumeSummary == "—", "Failed optional refresh left a stale volume row");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("malformed per-item replies stay local to their control", async () =>
        {
            var device = new SimulatedDevice();
            device.ReadPayloadOverrides[9] = [1, 2];
            device.SlotNamePayloadOverrides[160] = [160, 0xFF, 0xFE];
            var vm = Create(new SimulatedConnections(device));
            try
            {
                await vm.ConnectAsync();
                Assert(vm.IsConnected, "Malformed optional replies dropped the connection");
                Assert(vm.SampleRate == "Unavailable", "Malformed sample-rate reply was accepted");
                Assert(!vm.SlotNames.Single(s => s.Slot == 160).Supported, "Malformed slot name was marked supported");
                Assert(vm.SlotNames.Where(s => s.Slot != 160).All(s => s.Supported), "Other slot names were lost");
            }
            finally { await vm.ShutdownAsync(); }
        });
        await check("invalid scalar and band text blocks Apply and preset export", async () =>
        {
            var device = new SimulatedDevice { MasterGain = 0 };
            device.Values[22] = 160;
            var vm = Create(new SimulatedConnections(device));
            var path = TemporaryPreset();
            try
            {
                await vm.ConnectAsync();
                var volume = vm.Settings.Single(s => s.Definition.Command == 2);
                volume.ValueText = "abc";
                Assert(volume.IsDirty && !volume.TryBuild(out _, out _), "Invalid scalar text was not detected");
                await ExpectAsync<InvalidDataException>(vm.ApplyAsync);
                Assert(device.Writes.Count == 0, "Invalid scalar text reached the device");
                try { vm.SavePreset(path); throw new Exception("Invalid scalar text was exported"); }
                catch (InvalidDataException) { }
                Assert(!File.Exists(path), "Invalid scalar export wrote a file");
                vm.Revert();
                vm.Bands[0].FrequencyText = "abc";
                Assert(vm.Bands[0].IsDirty && !vm.Bands[0].TryBuild(out _, out _), "Invalid band text was not detected");
                await ExpectAsync<InvalidDataException>(vm.ApplyAsync);
                Assert(device.Writes.Count == 0, "Invalid band text reached the device");
                try { vm.SavePreset(path); throw new Exception("Invalid band text was exported"); }
                catch (InvalidDataException) { }
                Assert(!File.Exists(path), "Invalid band export wrote a file");
                vm.Revert();
                vm.MasterGainText = "abc";
                Assert(vm.MasterDirty && !vm.TryBuildMaster(out _, out _), "Invalid master text was not detected");
                await ExpectAsync<InvalidDataException>(vm.ApplyAsync);
                Assert(device.Writes.Count == 0, "Invalid master text reached the device");
                try { vm.SavePreset(path); throw new Exception("Invalid master text was exported"); }
                catch (InvalidDataException) { }
                Assert(!File.Exists(path), "Invalid master export wrote a file");
            }
            finally { if (File.Exists(path)) File.Delete(path); await vm.ShutdownAsync(); }
        });
        await check("slow factory reset is reported as uncertain and closes the connection", async () =>
        {
            var device = new SimulatedDevice { TimeoutSetCommand = 33 };
            var vm = Create(new SimulatedConnections(device));
            var ioDevice = new SimulatedDevice { IOExceptionSetCommand = 33 };
            var ioVm = Create(new SimulatedConnections(ioDevice));
            try
            {
                await vm.ConnectAsync();
                await ExpectAsync<IOException>(vm.ResetAsync);
                Assert(!vm.IsConnected && vm.NeedsRefresh && device.Disposed, "Uncertain reset left a live connection or no refresh lock");
                Assert(vm.Status.Contains("not confirmed", StringComparison.OrdinalIgnoreCase), "Reset uncertainty was not reported: " + vm.Status);
                await ioVm.ConnectAsync();
                await ExpectAsync<IOException>(ioVm.ResetAsync);
                Assert(!ioVm.IsConnected && ioVm.NeedsRefresh && ioDevice.Disposed, "Reset I/O failure left a live connection or no refresh lock");
            }
            finally { await vm.ShutdownAsync(); await ioVm.ShutdownAsync(); }
        });
        await check("slow USB SET still reconnects and verifies the new mode", async () =>
        {
            var initial = new SimulatedDevice { TimeoutSetCommand = 32 };
            var changed = new SimulatedDevice(); changed.Values[32] = 0;
            var vm = Create(new SimulatedConnections(initial, changed));
            try
            {
                await vm.ConnectAsync();
                vm.Settings.Single(s => s.Definition.Command == 32).Value = 0;
                await vm.ApplyAsync();
                Assert(vm.IsConnected && vm.Settings.Single(s => s.Definition.Command == 32).Original == 0 && vm.PendingCount == 0, "Slow USB SET was not verified after reconnect");
            }
            finally { await vm.ShutdownAsync(); }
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
