# Validation

## Automated checks

The Windows build runs protocol and editing tests against a recorded read-only fixture and simulated transports. Coverage includes packet framing, reply matching, timeouts, reconnection, input ranges, preset compatibility, EQ slot ownership, partial writes, verification failures and recovery. All automated writes use a simulator.

The WPF smoke test runs with `--simulate`. It renders the production views at standard and compact sizes, exercises Walnut and Maple, and checks volume controls, switches, pending edits, undo, validation and discard. It checks that previewing and discarding edits sends no setting writes. Results and screenshots go to `.build/ui/`.

EQ tests cover combined response, all seven filter shapes, Q and master gain, text parsing, precision, limits, unsupported commands and writing an imported curve to a simulated user slot. The WPF checks exercise the plot’s gesture handlers, including drag limits, click selection, horizontal-only pass filters and read-only factory curves. They render the import preview and check staging with a simulated DAC. They do not automate the Windows file picker or physical mouse capture.

## Physical device evidence

Earlier read-only testing on Windows x64 identified a SNOWSKY Melody running firmware 1.3.0. All 12 scalar settings, the firmware version, audio format, EQ selection, master gain and three slot names were readable. With EQ off, all ten bands returned inactive values. The recorded reports are in [hardware-readback.log](hardware-readback.log).

Physical setting writes, active EQ curves, persistence after power loss, negative balance, USB mode changes, factory reset and recovery from a stalled driver remain unverified. Readback after saving a slot checks its active values only. EqualizerAPO shelf Q is a display conversion whose acoustic equivalence on firmware 1.3.0 remains untested.

## Test limits

Offscreen WPF tests do not cover all live keyboard, pointer, DPI or accessibility behavior. A clean Windows 10 machine without a preinstalled .NET runtime has not been tested. See [build instructions](BUILDING.md) for the self-contained x64 package and individual test commands.

Windows cannot cancel an already running native HID transfer through the managed timeout. An incomplete transfer marks the transport unavailable and defers handle cleanup until the transfer returns. A timed-out read triggers a different read-only probe before the next request to consume a late response. Recovery from out-of-order replies after a failed probe remains unverified on hardware.
