# Melody Control

A native Windows desktop utility for the **SNOWSKY Melody** USB DAC. This is an independent personal project, not an official FiiO application.

The current implementation includes device discovery, settings staged behind an explicit Apply action, readback verification, a ten-band parametric EQ editor, three user EQ slots, local preset files, and exportable diagnostic logs. Firmware installation is handed off to the official updater.

## Current status

Work in progress. Read-only communication with a connected Melody running firmware 1.3.0 has been verified on Windows. Protocol and application tests cover captured replies, input validation, staging, Q display conversion, and simulated write/readback results. Device-setting writes, EQ persistence, USB-mode changes, and factory reset have not been validated on hardware. A self-contained portable release is being prepared.

The device exposes settings through its existing HID interface (`2972:0126`); this project does not install or replace an audio driver. Commands use HID output control reports and serialized reads. See [protocol findings](android-reference-analysis/PROTOCOL_FINDINGS.md) and [discovery and scope](docs/DISCOVERY-AND-SCOPE.md).

## Q display preference

App settings includes an optional EqualizerAPO scaling display for shelf filters. It displays low/high shelf Q as FiiO Q divided by √2 and converts edits back to FiiO units. Other filter types retain their Q. Changing the preference preserves the device value and does not stage a device change. Preset files always use FiiO units.

This compatibility mode follows earlier published Melody measurements and has not been acoustically validated on firmware 1.3.0. FiiO units are the default.

## Development

Use Windows x64 with the .NET 10 SDK and Windows Desktop targeting support.

```powershell
dotnet run --project tests/Melody.Tests -c Release -r win-x64
dotnet run --project src/Melody.Control -c Release -r win-x64
dotnet publish src/Melody.Control -c Release -r win-x64 --self-contained true -o dist/Melody-Control-win-x64
```

Run the tests from the repository root so they can load the captured read-only report fixture. `--offline` opens the app without automatically connecting. `tools/Melody.Probe` is a command-line diagnostic helper; its default operation only reads the device.

The supplied firmware, Android application, updater, downloaded tools, extracted third-party code, local settings, and build outputs are excluded from this repository. No redistribution license is assigned yet.
