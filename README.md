# Melody Control

A native Windows desktop utility for the **SNOWSKY Melody** USB DAC. This is an independent personal project and is not an official FiiO application.

The app reads device settings, stages edits behind an explicit **Apply** action, and checks requested changes by readback. It includes a ten-band parametric EQ editor, three user EQ slots, local preset files, and exportable diagnostics. Settings control works offline. Firmware updating opens the official updater as a separate, explicit action.

## Current status

Read-only HID communication with a connected Melody running firmware **1.3.0** has been verified on Windows. The source includes the GUI and automated checks for protocol replies, input validation, staging, Q display conversion, and simulated write/readback behavior.

The self-contained Windows x64 package builds successfully. All **50 automated check groups** pass. The WPF interface was rendered offscreen in disconnected, connected, sound, EQ, and app-settings states; its device read confirmed all 12 scalar controls, and the log confirmed no setting writes. See [validation details](docs/VALIDATION.md).

Device-setting writes, EQ persistence, USB-mode changes, and factory reset have **not** been tested on hardware. Interactive desktop behavior remains to be checked. Active-value readback does not establish persistence across reconnection or a power cycle.

The app uses the existing USB HID interface (`2972:0126`) and does not install an audio driver. See [the protocol notes](docs/PROTOCOL.md) for the commands, firmware quirks, and validation limits.

## Running and using the app

The portable build targets Windows 10/11 x64 and includes its .NET runtime. The build script produces:

- `dist/Melody-Control-win-x64/Melody Control.exe`
- `dist/Melody-Control-win-x64.zip`
- `dist/SHA256SUMS.txt`

These are build outputs; they are not checked into the repository. Extract the ZIP into a writable folder and run `Melody Control.exe`. The app saves its Q display preference alongside the executable.

1. Connect one Melody over USB. The app reads it on startup; use **Connect** to retry or refresh. Reading again asks before discarding pending edits.
2. Edit **Sound** or **Device** controls. Changes remain local, and the app distinguishes pending values from its last device readings. Controls depend on valid capability reads.
3. Select **Apply** to send pending changes and check returned values. A failed operation is reported; refresh the device before retrying after a communication failure. **Discard** restores the last read values without sending changes.
4. Use **Save preset file** to save the current or staged setup. **Load preset file** stages a compatible file for review; loading does not send commands.
5. Use **Diagnostics** to inspect and export the local command log. The app does not upload it.

For EQ, selecting a preset is staged. Apply the selection to read its bands before editing. Factory curves can be viewed and copied to a user slot. Choose a target user slot, create a **New flat curve** or **Copy curve to slot**, review the bands and master gain, then Apply to write and save. User names support up to eight ASCII letters, digits, or underscores.

When EQ is off, firmware 1.3.0 can return inactive zeroed band fields. The app treats these as unavailable parameters, rather than displaying them as a real saved curve. The graph is a band-gain overview, not a calculated combined frequency response.

USB audio mode changes have a separate confirmation because they can interrupt playback and reconnect the device. **Advanced** exposes factory reset with its own confirmation; it takes effect immediately and may erase saved settings and user EQ slots. Export a preset first. Official-updater/help actions explicitly open a website or the supplied updater folder; the app does not flash firmware.

## Q display preference

**App settings** has an optional EqualizerAPO compatibility display for shelf Q. FiiO device units are the default. In compatibility mode:

- Low/high shelf Q is displayed as `FiiO Q / sqrt(2)`; edits convert back to device units.
- Other filter types retain their native Q.
- Changing the preference preserves canonical device Q and does not create a pending device change.
- Preset files always store FiiO Q, regardless of the display preference.

This conversion follows [original Melody measurements](https://eqpractice.pp.ua/en/fiio-snowsky-melody-equalizer-measurements/). It is a compatibility aid and has not been acoustically validated on firmware 1.3.0. See the [EqualizerAPO configuration reference](https://sourceforge.net/p/equalizerapo/wiki/Configuration%20reference/) for its filter conventions. The switch does not establish identical responses across all filter types or firmware versions.

## Building

Use Windows x64 with the **.NET 10 SDK** (version **10.0.404**, pinned by `global.json`) and Windows Desktop targeting support. From the repository root:

```powershell
.\build.ps1
```

The script restores dependencies, runs the automated checks, and publishes the runtime-bundled app with documentation and SHA-256 checksums. GitHub Actions runs the same script and uploads the ZIP and checksums as a build artifact. To use an already populated local NuGet feed/cache without downloading dependencies:

```powershell
.\build.ps1 -Offline
```

The local offline packages are prerequisites and are not committed. A fresh checkout needs an online restore or a separately populated local feed before an offline build can succeed.

For development, individual commands are:

```powershell
dotnet run --project tests/Melody.Tests -c Release -r win-x64
dotnet run --project src/Melody.Control -c Release -r win-x64
dotnet publish src/Melody.Control -c Release -r win-x64 --self-contained true -o dist/Melody-Control-win-x64
```

Run tests from the repository root so they can load the captured read-only report fixture. Pass `-- --offline` to `dotnet run --project src/Melody.Control` to open the app without automatically connecting. This startup option is separate from the build script's `-Offline` dependency-restore option.

`tools/Melody.Probe` is a command-line diagnostic helper. Its default operation only reads the device. The GUI smoke harness is separate from the ordinary unit checks.

The supplied firmware, Android application, updater, downloaded analysis tools, extracted third-party code, local settings, and build outputs are excluded from this repository. No redistribution license is assigned yet. See [discovery and approved scope](docs/DISCOVERY-AND-SCOPE.md) for input evidence and product decisions.
