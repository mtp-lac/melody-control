# Melody Control: discovery and approved scope

The product design was approved after the scope interview. Implementation is underway; this document records the agreed behavior, supplied evidence, and limits of completed validation.

## Supplied material

- `FiiO+Control_5.0.0_APKPure.xapk`: Android reference bundle, 83,934,813 bytes.
- `Melody V1.3.0/Firmware/SNOWSKY_Melody_V1.3.0.bin`: firmware image, 218,740 bytes.
- `Melody V1.3.0/Instruction.docx`: manufacturer's upgrade instructions.
- `Melody V1.3.0/FIIO UPGRADE TOOL/FIIO_UPGRADE_TOOL_Setup_V1.07.exe`: supplied updater installer; not executed during analysis.

The firmware package was available through a local junction to a Downloads folder. Original inputs remain unchanged and are excluded from the repository. Hashes and sizes are recorded in `reference-inputs.json`.

The Android profile advertises version 1.1.0; the supplied firmware and connected device identify themselves as 1.3.0. The official web implementation supplies functional evidence for framing and EQ encoding. These sources establish command intent; successful device reads establish returned behavior on the connected firmware.

## Approved product decisions

1. Dedicated Melody utility for personal use before preparing a public release.
2. Portable Windows 10/11 x64 desktop app with its runtime included; settings control needs no Python, Android app, or browser runtime.
3. Include controls established by the Melody profile and functional reference, including ten-band parametric EQ and three user slots. Enable controls according to valid capability reads, and report unsupported responses.
4. Stage changes locally. Apply explicitly sends them and verifies returned values; partial failure remains visible.
5. Save and load named preset files. Loading stages compatible values for review without sending commands.
6. Export a local diagnostic log.
7. Keep settings, EQ, presets, and diagnostics offline. Online EQ searches and cloud sharing are outside the first release.
8. Hand firmware updating to the official updater through an explicit user action. Native flashing is outside this implementation.
9. Confirm disruptive USB audio mode changes and handle reconnection.
10. Expose factory reset under Advanced with a separate confirmation explaining that saved settings and user EQ may be erased. Do not invoke it during agent validation.
11. Offer an optional EqualizerAPO shelf-Q display while preserving FiiO units on the wire and in presets.

The user also authorized one reversible non-audio display-setting test with restoration. No such change was performed. Desktop automation was stopped following physical Escape input, and no hardware write test continued afterward. This is a validation limit, not a pending design approval.

## Implementation

Native C# / WPF views cover overview, sound, equalizer, device/advanced actions, app settings, and diagnostics. Device state comes from actual reads; inactive or unsupported responses are not replaced with simulated device values.

Windows HID communication uses the existing interface. Opening shared handles and reading the unit worked without changing the audio driver. Commands use `HidD_SetOutputReport` control transfers; ordinary interrupt output did not produce replies in the initial probe. A continuously pending overlapped read receives input reports.

Requests are serialized and matched by operation and command, plus a band/slot selector where applicable. The device maintains an independent response counter. SET commands use explicit GET readback because no reliable SET acknowledgement format was established. Firmware 1.3.0 version and name replies require narrow parsing exceptions; see [PROTOCOL.md](PROTOCOL.md).

## Control coverage and evidence

Commands below are decimal. Scalar settings, selected EQ, master gain, names, version, and sample-rate status returned readable values. With EQ off, the band command returned inactive parameters; active bands and saved user curves have not been validated on hardware. Setter encodings are reference-derived. No setting write was exercised on hardware.

| Feature | Command | Choices / encoding |
| --- | --- | --- |
| Firmware version | 11 | Numeric reply identifies 1.3.0 |
| Sample-rate status | 9 | PCM and DSD labels |
| Device volume | 2 | Range follows volume mode |
| Volume mode | 12 | 0 = 60 steps A, 1 = 120 steps B |
| DAC filter | 3 | Five values, 0–4 |
| Gain | 4 | 0 high, 1 low |
| DAC operating class | 5 | 0 AB, 1 H |
| LED | 6 | Reference toggle |
| Channel balance | 7 | -12…+12; two-byte encoding, see protocol notes |
| S/PDIF | 8 | Reference toggle |
| Button/HID mode | 13 | A / B |
| Microphone detection | 18 | Reference toggle |
| EQ band | 21 | Ten bands; gain tenths, integer Hz, Q hundredths, filter type |
| EQ preset | 22 | Factory 0–6, user 160–162, off 240 |
| EQ master gain | 23 | Signed 16-bit big-endian dB tenths |
| Save user EQ | 25 | User-slot selector; persistence unvalidated |
| USB audio mode | 32 | 0 UAC 1.0, 1 UAC 2.0 |
| Factory reset | 33 | SET payload 0; not tested |
| User EQ slot name | 48 | Slot plus up to eight ASCII letters, digits, or underscores |
| DRE | 50 | Reference toggle |

EQ filter types are peaking, low shelf, high shelf, band pass, low pass, high pass, and all pass. The app uses 20–20,000 Hz, gain -12…+12 dB in 0.1 dB steps, and native Q 0.25…8 in 0.01 steps. The conservative gain range follows the Melody-specific Android profile.

Brightness, display timeout, screen orientation, and other firmware labels do not establish remote commands. They are not implemented by guessing generic command numbers. The Melody profile does not assign a generic EQ-reset command.

## Local device observations

- Product `SNOWSKY Melody`, manufacturer `FIIO`.
- USB VID/PID `2972:0126`, revision `0130`; the supplied upgrade instructions independently identify these IDs.
- HID interface `MI_00`, top-level usage page `000C`, usage `0001` (consumer control). Vendor-defined reports use page `FF01`; input/output reports are 64 bytes including report ID.
- Existing Microsoft HID drivers and a separate FiiO/Thesycon audio driver.
- Settings use report ID `07`. ID `4B` also appears in the descriptor; no guessed function is assigned to it.
- Captured firmware version 1.3.0. The tracked read-only report fixture is `hardware-readback.log`; machine-specific JSON metadata remains local.

## Q display compatibility

The optional EqualizerAPO display divides low/high shelf Q by the square root of two and converts edits back to native precision. Other filter types retain Q. Switching the preference does not stage a device change; presets explicitly use FiiO device units.

The mapping follows [original Melody measurements](https://eqpractice.pp.ua/en/fiio-snowsky-melody-equalizer-measurements/) and has not been acoustically validated on firmware 1.3.0. The [EqualizerAPO configuration reference](https://sourceforge.net/p/equalizerapo/wiki/Configuration%20reference/) documents its filter conventions. This does not establish universal response equivalence across filter types or firmware versions.

## Firmware evidence

Offsets are file offsets in the supplied image. Strings establish that labels exist; they do not establish remote commands.

| Offset | Observation |
| --- | --- |
| `0x14830` | Rotation |
| `0x14898` | Class H / Class AB |
| `0x148CC` | Language and theme/style |
| `0x148EC` | Filter, EQ, volume mode, DAC |
| `0x14914` | Balance, S/PDIF, UAC, key mode |
| `0x14944` | Brightness, display-off, voltage/current display |
| `0x14968` | Microphone, version, reset |
| `0x149F0` | FAST-LL, FAST-PC, SLOW-LL, SLOW-PC, NON-OS |
| `0x1D5A8` | Embedded build date `Nov 18 2026` |
| `0x2F3D8` | JAZZ, POP, ROCK, DANCE, R&B, CLASSICAL, HIP-HOP |
| `0x2F494` | USB product string `SNOWSKY Melody` |
| `0x2F4D8` | USB manufacturer string `FIIO` |
| `0x35592` | Vendor descriptor, page `FF01`, IDs `4B` and `07`, 63-byte payloads |
| `0x35648` | Version string `1.3.0` |

## Validation status

Completed evidence includes device discovery and handle access, read-only exchanges with firmware 1.3.0, captured-reply parsing, and 30 passing protocol, input, staging, Q, preset, and simulated-device workflow checks. The runtime-bundled portable x64 package builds successfully. Offscreen WPF rendering and a read-only smoke run confirmed all 12 scalar controls, preservation of Q/pending edits when switching display mode, and no setting writes. See [VALIDATION.md](VALIDATION.md).

Remaining validation includes interactive GUI behavior and actual writes/readback. User EQ persistence, negative-balance writes, USB-mode changes, and reset have not been hardware-tested. No audio setting, indicator setting, reset, firmware update, or USB-mode switch was sent during read-only validation.
