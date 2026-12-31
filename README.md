# Melody Control

Melody Control is an independent, portable Windows 10/11 x64 app for the SNOWSKY Melody USB DAC. It works offline over USB and needs no extra audio driver.

## Features

- Adjust volume, gain, channel balance, DAC filters and output settings.
- Edit a 10-band parametric EQ with factory presets, three user slots and optional EqualizerAPO shelf Q display.
- Review or undo pending edits and verify applied changes against the device.
- Save and load local preset files.
- Check firmware and audio format, configure USB and hardware controls, and export diagnostic logs.
- Choose a dark Walnut or light Maple theme inspired by the two device finishes.

## Build

On Windows, install .NET SDK 10.0.404 and run `.\build.ps1` in PowerShell from the repository root. The script runs the tests and creates `dist/Melody-Control-win-x64.zip`.
