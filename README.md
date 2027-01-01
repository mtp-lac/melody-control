<p align="center">
  <img src="src/Melody.Control/Melody.png" alt="Melody Control logo" width="96" height="96">
</p>

<h1 align="center">Melody Control</h1>

Melody Control is an independent, portable Windows 10/11 x64 app for the SNOWSKY Melody USB DAC. It works offline over USB and needs no extra audio driver.

## Features

- Adjust volume, gain, channel balance, DAC filters and output settings.
- Drag points on a 10-band EQ graph and preview the combined response of all seven filter types and master gain.
- Import Equalizer APO and AutoEQ filter files into three user slots, with a preview of rounding and device limits.
- Copy factory presets to a user slot and choose FiiO or Equalizer APO shelf Q display.
- Review or undo pending edits and verify applied changes against the device.
- Save Melody presets as JSON and load presets from `.json` or `.txt` files.
- Check firmware and audio format, configure USB and hardware controls, and export diagnostic logs.
- Follow Windows app mode automatically or choose Walnut (dark) or Maple (light).

## Screenshots

Examples from the app's simulated UI checks. Device readings and EQ values are sample data. Click a screenshot to view it at full size.

**Overview · Walnut**

Device status, firmware, audio format and quick access to sound, equalizer and device controls.

[![Melody Control overview in the dark Walnut theme, showing device information and control shortcuts](docs/images/overview-walnut.png)](docs/images/overview-walnut.png)

**Equalizer · Walnut**

An editable EQ curve with the combined response graph, master gain and individual band controls.

[![Equalizer in the dark Walnut theme, showing a sample response curve and band editors](docs/images/equalizer-walnut.png)](docs/images/equalizer-walnut.png)

**Sound controls · Maple**

Volume, gain, channel balance and digital processing settings in the light theme.

[![Sound controls in the light Maple theme, showing volume, gain, balance and DAC settings](docs/images/sound-maple.png)](docs/images/sound-maple.png)

## Build

On Windows, install .NET SDK 10.0.404 and run `.\build.ps1` in PowerShell from the repository root. The script runs the tests and creates `dist/Melody-Control-win-x64.zip`.
