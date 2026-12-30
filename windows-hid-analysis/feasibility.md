# Native Windows HID feasibility

Probe run: 2026-12-30 06:33:02 UTC.

The attached Melody exposes a Windows HID interface that can be enumerated and opened for shared read/write access by the current, non-elevated x64 process. No driver change was needed for these tests. Command/response operation remains untested: the probe performed no input/output/feature report transactions.

## Exact observations

- Host OS description: `Microsoft Windows 10.0.28000`; OS/process architecture: x64; elevated administrator token: false. This exact OS string is recorded without deriving a marketing version from it.
- Enumerated 24 present HID interfaces; exactly one matched VID/PID `2972:0126`.
- Interface path: `\\?\hid#vid_2972&pid_0126&rev_0130&mi_00#8&274ff186&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}`. It is a machine/session-specific path and should be rediscovered instead of hard-coded.
- `HidD_GetAttributes`: vendor `0x2972`, product `0x0126`, version `0x0130`.
- Manufacturer string: `FIIO`; product string: `SNOWSKY Melody`.
- `HidP_GetCaps` returned `HIDP_STATUS_SUCCESS` (`0x00110000`).
- Top-level collection: usage page `0x000C`, usage `0x0001`. This consumer collection contains the vendor reports; there was no separate enumerated vendor top-level collection for this device.
- Input report byte length: 64. Output report byte length: 64. Feature report byte length: 0. These Windows report lengths include the report-ID byte.
- Number of link collection nodes: 1.
- Vendor input value capabilities: page `0xFF01`, report ID `0x4B`, usage `0x0001`; report ID `0x07`, usage `0x0003`.
- Vendor output value capabilities: page `0xFF01`, report ID `0x4B`, usage `0x0002`; report ID `0x07`, usage `0x0004`.
- Each vendor value capability reports 63 elements of 8 bits. The reported logical range is 0 through 3; this is the actual cached descriptor metadata, not a tested restriction on raw transfers.
- Consumer input buttons share report ID `0x03` and usages `0x00EA`, `0x00E9`, `0x00B6`, `0x00B5`, `0x00CF`, `0x00CD`.
- Zero-access `CreateFileW`: success. Shared synchronous `GENERIC_READ | GENERIC_WRITE` open: success. Shared overlapped read/write open: success. Both read/write handles were immediately closed without I/O.

## Compatible transport direction

Use the in-box Windows HID stack through native API calls, exposed to a GUI app with a small interop layer. Enumerate the HID interface class with SetupAPI; identify the device by attributes and the collection metadata; use `CreateFileW` with `FILE_SHARE_READ | FILE_SHARE_WRITE` and overlapped access for asynchronous raw report I/O. Discover and validate report lengths with `HidP_GetCaps`. The normal Windows report path uses `ReadFile` and `WriteFile`; use 64-byte raw report buffers with the report ID at byte zero, based on the observed caps and Microsoft's report-buffer rules.

The existing protocol's required USB transfer kind must still be checked during an explicitly authorized command test. Microsoft also exposes `HidD_SetOutputReport` for current-state output reports, and warns that some devices do not support it. This probe did not establish whether ordinary writes or that control-report path should carry Melody commands. It established enumerability, descriptor compatibility, and successful access only. Feature reports are absent from this device's current caps.

No replacement USB driver, direct audio-interface ownership, or audio-driver interaction was required to reach this point. Support on other Windows 10/11 machines still needs runtime testing; a successful handle-open on this host is not proof of protocol operation or every supported OS configuration.

## Probe scope and artifacts

`HidMetadataProbe.ps1` declares only enumeration, handle management, identity-string, and descriptor-parser functions. It declares no `ReadFile`, `WriteFile`, input report, feature report, output report, registry-write, or driver-install entry points. `HidD_GetManufacturerString` and `HidD_GetProductString` are identity metadata requests; `HidD_GetPreparsedData`/`HidP_*` inspect HID descriptor metadata. Source and raw JSON results are kept alongside this note.

## Official Microsoft references

- Opening HID collections: `https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/opening-hid-collections`
- HIDP_CAPS, including the report-ID byte in report lengths: `https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_caps`
- HIDP_VALUE_CAPS layout: `https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_value_caps`
- HIDP_BUTTON_CAPS layout: `https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_button_caps`
- Obtaining HID reports: `https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/obtaining-hid-reports`
- Sending HID reports: `https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/sending-hid-reports`
- HidD_SetOutputReport and compatibility caveat: `https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_setoutputreport`
