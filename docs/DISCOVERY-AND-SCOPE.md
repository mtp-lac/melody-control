# Melody Control: discovery and agreed scope

This document records the supplied material, observations, and product decisions. Application implementation awaits the final shared-understanding confirmation requested by the grilling skill.

## Supplied material

- `FiiO+Control_5.0.0_APKPure.xapk`: Android reference application bundle, 83,934,813 bytes.
- `Melody V1.3.0/Firmware/SNOWSKY_Melody_V1.3.0.bin`: firmware image, 218,740 bytes.
- `Melody V1.3.0/Instruction.docx`: manufacturer's upgrade instructions.
- `Melody V1.3.0/FIIO UPGRADE TOOL/FIIO_UPGRADE_TOOL_Setup_V1.07.exe`: supplied updater installer; not executed.

`Melody V1.3.0` is a directory junction to the user's Downloads folder. Supplied files are reference inputs and have not been modified.

## Confirmed product decisions

1. Dedicated Snowsky Melody utility.
2. Portable Windows 10/11 x64 desktop application; no Python, Android, or browser runtime dependency for settings control.
3. Personal use and validation on the user's device precede any public release.
4. Settings control and device information are in scope. Firmware updating uses a handoff to the supplied official updater; native flashing is out of scope for the first release.
5. Edits are staged locally. Apply explicitly sends changes, and readback verifies success.
6. Named settings presets can be saved to and loaded from files. Loading stages values for review.
7. Diagnostic logs can be exported.
8. After final design approval, hardware validation may change one reversible non-audio display setting and restore its original value. This does not authorize a volume increase, factory reset, firmware flash, or USB mode switch.
9. Include every verified Melody control exposed by the Android profile, including the full 10-band parametric EQ editor and its three user slots. Unsupported or unexpected device responses must be reported clearly.
10. Settings, EQ, presets, and diagnostics operate offline. Online EQ lookup and cloud sharing are out of scope. Official updater/help actions may explicitly open web resources.
11. Include factory reset in Advanced with a separate confirmation and an explanation of its effect. Do not invoke it during agent testing.

## Proposed implementation for final confirmation

- Native C# / WPF desktop GUI, published with its .NET runtime for Windows x64.
- Native Windows HID transport using the existing interface. A metadata-only probe confirmed that shared synchronous and overlapped read/write handles can be opened as a non-elevated process on this host. Exact data is in `windows-hid-analysis/hid-metadata-result.json`. Actual command exchange still needs validation.
- Device overview, sound controls, parametric equalizer, device/advanced controls, and diagnostics views.
- Device connection and status are always visible. Controls require a successfully read device value; no simulated values are presented as device state.
- Pending changes remain distinguishable from read device values. Apply performs serialized commands and validates their results by readback. A partial failure is reported per setting.
- USB mode changes and factory reset receive their own explicit confirmation. Reconnection is handled when a mode change causes device re-enumeration.
- Presets are local files and stage edits rather than immediately writing the device.
- The official updater is a user-initiated handoff. The app does not implement firmware flashing.

## Android reference feature coverage

The extracted configuration is in `android-reference-analysis/sc_func_info-melody.json` and `sc_product_info-melody.json`, originating from the bundled Android configuration database. The profile advertises firmware version `1.1.0`; the supplied firmware identifies itself as `1.3.0`. Capability validation on the actual device is therefore required.

| Feature | Reference command (decimal) | Reference choices / notes |
| --- | --- | --- |
| Firmware version | 11 | Product configuration version query |
| Sample-rate status | 9 | PCM and DSD state labels |
| Volume | 2 | Range depends on volume mode |
| DAC filter | 3 | Five choices, values 0 through 4 |
| Gain | 4 | 0 high, 1 low |
| DAC operating class | 5 | 0 AB, 1 H |
| LED | 6 | Toggle in reference configuration |
| Channel balance | 7 | Maximum magnitude 12 in reference configuration; wire encoding still to establish |
| S/PDIF | 8 | Toggle |
| Volume steps | 12 | 60A / 120B |
| Button / HID mode | 13 | A / B |
| Microphone detection | 18 | Toggle |
| EQ bands | 21 | Ten bands |
| EQ preset | 22 | Factory 0-6, user slots 160-162, off 240 |
| EQ master gain | 23 | Supported |
| UAC mode | 32 | 0 UAC 1.0, 1 UAC 2.0 |
| Factory reset | 33 | Advertised reset action; do not invoke during validation |
| User EQ slot name | 48 | Supported |
| DRE | 50 | Toggle |

The EQ profile advertises seven filter types and gain from -12 to +12 dB in 0.1 dB steps. Exact framing, EQ field encodings, and response validation remain protocol discovery work. Firmware menu-only labels such as brightness do not establish a remote control command and must not be implemented by guessing.

## Local device observations

Windows `pnputil /enum-devices /connected /deviceids` reports:

- Product: `SNOWSKY Melody`.
- USB vendor/product: `2972:0126`, revision `0130`.
- HID interface: `MI_00`, usage page `000C`, usage `0001`, described as a HID consumer control device.
- HID drivers: Microsoft `input.inf` and `hidserv.inf`.
- Audio interface: FiiO/Thesycon audio driver, reported separately from HID.

The manufacturer's supplied upgrade instructions independently identify Melody as VID `2972`, PID `0126`.

## Firmware evidence

All offsets below are file offsets in the supplied `.bin`. Menu strings establish that the firmware contains the labels; they do not by themselves establish a remote command or value encoding.

| Offset | Observation |
| --- | --- |
| `0x14830` | Rotation label |
| `0x14898` | Class H / Class AB labels |
| `0x148CC` | Language and theme/style labels |
| `0x148EC` | Filter, EQ, volume mode, DAC labels |
| `0x14914` | Balance, S/PDIF, UAC, key mode labels |
| `0x14944` | Brightness, display-off, voltage/current display labels |
| `0x14968` | Microphone, version, reset labels |
| `0x149F0` | FAST-LL, FAST-PC, SLOW-LL, SLOW-PC, NON-OS filter labels |
| `0x1D5A8` | Embedded build date text `Nov 18 2026` |
| `0x2F3D8` | EQ preset labels including JAZZ, POP, ROCK, DANCE, R&B, CLASSICAL, HIP-HOP |
| `0x2F494` | USB string descriptor containing `SNOWSKY Melody` |
| `0x2F4D8` | USB string descriptor containing `FIIO` |
| `0x35592` | HID vendor-defined usage page `FF01`, report IDs `4B` and `07`, input/output payload count 63 bytes |
| `0x35648` | Version string `1.3.0` |

## Remaining discovery

- Trace Android commands, values, request/response matching, and exact remote feature coverage.
- Establish native Windows access to the existing HID interface using metadata-only probing.
- Present the verified control list and resolve any resulting scope decisions.
- Obtain final confirmation of shared understanding before implementing the app.

## Intended validation

- Verify protocol encoding and parsing using reference-derived examples.
- Build and publish the portable x64 executable.
- Check that the GUI opens and reports disconnected/connected states correctly.
- Read device identity and current settings using verified commands.
- If the authorized display test is feasible, capture its original value, apply a reversible change, verify it, restore the original value, and verify restoration.
- Report any commands or controls that could not be tested on hardware.
