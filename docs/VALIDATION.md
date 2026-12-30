# Validation record

Local validation on December 30, 2026 used Windows x64, .NET SDK 10.0.404, and a connected SNOWSKY Melody reporting firmware 1.3.0.

## Automated checks

`build.ps1 -Offline` completed the test run and self-contained publish successfully. The test runner passed 50 check groups covering:

- Reference CRC/packet vectors, independently captured firmware replies, and rejection of implausible three-byte version payloads.
- Version and name reply quirks, malformed reports, bad CRCs, and inactive bands.
- Balance encodings, EQ fixed-point fields, numeric ranges and precision, null members, and preset schema/Q units.
- Shelf-only Q conversion and preservation of native Q across display-mode changes for every supported filter type, including invalid Q text that leaves canonical device Q unchanged.
- Legacy preset compatibility and import rejection before any partial staging.
- Selection-only exports that cannot attach the previously read slot's curve.
- Staging and export guards that keep wrong-slot band/master edits from crossing to another preset selection, and require bands-only imports to target the slot that owns the pending master (or carry an explicit master gain).
- Copy-curve refusal until a staged preset selection is loaded, and target-slot retargeting of a staged local curve.
- Invalid scalar, band, or master-gain text blocks Apply and preset export before any device write; unrepresentable gain/Q and a non-finite master gain also fail before any write.
- Partial-apply lockout that blocks editing and Revert until a fresh read restores the actual device state.
- Simulated removal, disconnection during the initial read, pending edits preserved across a status-poll disconnect, and USB-mode reconnection with matching/mismatching readback.
- Simulated user-curve import/apply/save and detection of master-gain changes after saving.
- Optional volume-refresh failure after a mode change that does not fail Apply and marks the stale volume row unavailable; slow factory reset reported as uncertain with a refresh lock; and slow USB-mode SET that still reconnects and verifies the new mode.
- Malformed per-item sample-rate and slot-name replies isolated to their controls instead of dropping the connection.
- Transport pacing that drains pending replies before the next request, duplicate/out-of-order response-counter rejection, a timed-out GET that resynchronizes with a read-only probe before the next same-command GET, a slow SET timeout that faults later requests, and bounded disposal while a native send is pending.

All write scenarios in these automated checks use a simulated transport. They do not send commands to the physical device.

## Read-only device and WPF smoke run

The separate `tests/Melody.UiSmoke` harness renders the production WPF visual tree offscreen. It shows no desktop window and performs no desktop automation. It connected to the actual device and confirmed:

- Firmware 1.3.0 and sample-rate status.
- All 12 scalar settings readable, with no pending edits after the read.
- Selected EQ off, valid master-gain/name replies, and explicit inactive responses for all ten bands.
- Local curve staging for preview, preservation of canonical Q and pending count when switching Q display, and complete discard afterward.
- No `AA 0A` setting-write command in the transport log.

Disconnected, overview, sound, current EQ, local EQ preview, and app-settings views were rendered. Rendered screenshots were inspected for layout and legibility. Local PNGs and detailed logs are generated under `docs/gui-*` and excluded from Git. The harness restores the original Q display preference.

## Portable package

The build publishes for `win-x64` with `--self-contained true` and single-file bundling. Runtime components are included in the executable; native components may be extracted into the user's temporary directory at launch. The ZIP contains the executable, documentation, and the captured `hardware-readback.log` fixture. SHA-256 hashes are written to `dist/SHA256SUMS.txt`.

The GitHub workflow runs fixture/simulated tests and packaging on Windows. It does not require an attached device or run the device smoke harness.

## Remaining limits

Interactive keyboard/mouse behavior, a clean machine without an installed .NET runtime, and Windows 10 specifically have not been exercised. No physical-device setting changes were made. In particular, EQ slot persistence after reconnection/power loss, negative-balance setters, USB-mode changes, and factory reset remain unvalidated on hardware.

EqualizerAPO shelf-Q scaling is a compatibility option based on earlier measurements; acoustic equivalence has not been tested on firmware 1.3.0. A saved-slot GET verifies active values, not long-term persistence. The synchronous Windows HID control transfer is awaited on a worker thread; Windows cannot cancel an already running native transfer through the managed timeout. Internal two-second GET and SET timeouts surface as `TimeoutException`. A native transfer that has not completed when the timeout expires is detached: the transport is marked unavailable, later requests fail and the app must reconnect, and disposal no longer waits indefinitely for it (underlying-handle cleanup is deferred until the transfer returns). After a timed-out GET, the client sends a different read-only probe (command 9 or 11) to consume a late reply and advance the response counter before the next user request; if the probe cannot complete, or a late reply arrives out of counter order with a higher counter, late-reply recovery remains unvalidated. Real driver stalls and recovery after an incomplete transfer remain unvalidated on hardware.
