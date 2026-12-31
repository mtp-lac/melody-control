# Using Melody Control

Extract the Windows x64 ZIP into a writable folder and run **Melody Control.exe**. The runtime is included. This is an independent utility for the SNOWSKY Melody USB DAC.

## Connect and edit

1. Plug in one Melody using a USB data cable. The app reads its settings on startup. Select **Connect device** to retry or **Refresh** to read again.
2. Open **Sound**, **Equalizer** or **Device**. A dot marks each section with unsent edits. Volume and balance accept slider movements or exact values.
3. Select **Review** to inspect pending values. **Undo** removes one edit. **Discard** restores every local edit to the last reading.
4. Select **Apply changes** to send edits and check the returned values. A USB mode change asks for confirmation because it may interrupt playback. If verification fails, refresh before making further changes.

**Save preset** saves the current setup including valid edits. **Load preset** lets you review a compatible file before applying it. A file can contain the selected user curve and all three slot names. It does not back up all three curves at once.

## Equalizer

Choose a preset and select **Apply changes** to read its bands. With EQ off, the device may return no active bands.

To edit a factory curve, choose a target user slot and select **Copy curve to slot**. **New flat curve** starts all ten bands and master gain at 0 dB. Check the target before applying. Saving a replacement curve overwrites that slot.

### Edit the graph

Click a point to find its row. Drag left or right to change frequency. Drag up or down to adjust gain for peaking and shelf filters. Band-pass, low-pass, high-pass and all-pass points move horizontally along 0 dB. Press **Esc** during a drag to cancel it. Use the rows for precise values, Q, filter selection or points that overlap.

The points show individual settings. The line estimates the combined magnitude response at 48 kHz, including master gain. It updates with the rows and disappears while inputs are invalid. All-pass changes phase and has a flat magnitude response. Arrows mark portions outside the ±12 dB display range. The estimate uses standard biquad filters and the app’s shelf Q conversion. The DAC’s internal processing rate and acoustic response have not been verified.

### Import an Equalizer APO or AutoEQ file

1. Connect Melody. In **Equalizer**, choose a **Target slot** from USER1 through USER3. Use **Load preset…** or **Import EQ…** to open a text file such as AutoEQ’s `ParametricEQ.txt` or `FixedBandEQ.txt`.
2. Review the resulting curve, bands and adjustments. Frequency is rounded to whole Hz, gain to 0.1 dB and FiiO Q to 0.01. The preview warns when values are capped at 20–20,000 Hz, ±12 dB or FiiO Q 0.25–8. Check headroom if a negative preamp is capped.
3. **Stage curve** replaces pending EQ selection and curve edits. Slot names and unrelated edits stay intact. **Cancel** leaves the editor unchanged. Use **Review** to undo the staged curve or **Apply changes** to save all pending edits and activate the selected slot.

The importer reads one optional `Preamp` (default 0 dB) and up to ten active `Filter` lines in file order. It skips `OFF` entries and `#` comments and fills unused bands with flat peaking filters. It accepts PK/PEQ, LS/LSC, HS/HSC, BP, LP/LPQ, HP/HPQ and AP, using Fc in Hz, Gain in dB for peaks and shelves, and Q. Peaks and all-pass require Q. Other filters default to 1/√2 when Q is omitted. Shelf Q is converted from Equalizer APO units regardless of the display preference.

Files over 1 MiB, unsupported commands, malformed active lines, more than ten active filters and files with no active filters are rejected. For GraphicEQ, bandwidth or slope syntax, convolution, channel routing or includes, export a standalone parametric filter file first.

**Load preset…** also accepts native Melody JSON presets saved with either a `.json` or `.txt` extension.

## App settings

By default, Melody Control follows Windows app mode, switching to **Walnut** for dark mode and **Maple** for light mode. Under **App settings → Appearance**, turn off **Follow Windows theme** to restore your last manual choice or pick a different theme. The app saves these preferences and the shelf Q display setting in `Melody.settings.json` alongside the executable. These settings never write to the DAC.

FiiO Q is the default. The EqualizerAPO option divides low and high shelf Q by √2 for display and converts edits back automatically. Other filter types retain their native Q. Preset files store FiiO units. Acoustic equivalence on firmware 1.3.0 has not been verified.

## Troubleshooting

The **Diagnostics** tab is hidden by default. Turn on **App settings → Troubleshooting → Show Diagnostics tab** to view and export the local USB log. Hiding the tab leaves local logging enabled.

**Device** opens FiiO’s official updater website or locates the installer folder. The app does not install firmware. **Advanced** contains a separately confirmed factory reset. A reset can erase device settings and user curves immediately.

Device reads have been tested on firmware 1.3.0. Setting writes, USB changes and reset have been tested only with simulated hardware. EQ persistence after power loss remains unverified. Start with a low listening level.
