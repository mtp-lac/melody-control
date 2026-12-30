# Using Melody Control

Extract the Windows x64 ZIP into a writable folder and run **Melody Control.exe**. The runtime is included. This is an independent utility for the SNOWSKY Melody USB DAC.

## Connect and edit

1. Plug in one Melody using a USB data cable. The app reads its settings on startup. Select **Connect device** to retry or **Refresh** to read again.
2. Open **Sound**, **Equalizer** or **Device**. A dot marks each section with unsent edits. Volume and balance accept slider movements or exact values.
3. Select **Review** to inspect pending values. **Undo** removes one edit. **Discard** restores every local edit to the last reading.
4. Select **Apply changes** to send edits and check the returned values. A USB mode change asks for confirmation because it may interrupt playback. If verification fails, refresh before making further changes.

**Save preset** saves the current setup including valid edits. **Load preset** lets you review a compatible file before applying it. A file can contain the selected user curve and all three slot names. It does not back up all three curves at once.

## Equalizer

Choose a preset and select **Apply changes** to read its bands. Select a graph point to jump to its row. The graph shows individual band gains. It does not calculate the combined frequency response. With EQ off, the device may return no active bands.

To edit a factory curve, choose a target user slot and select **Copy curve to slot**. **New flat curve** starts all ten bands and master gain at 0 dB. Check the target before applying. Saving a replacement curve overwrites that slot.

## App settings

Choose **Walnut** or **Maple** under **Appearance**. The app saves the finish and shelf Q display preference in `Melody.settings.json` alongside the executable. Neither setting writes to the DAC.

FiiO Q is the default. The EqualizerAPO option divides low and high shelf Q by √2 for display and converts edits back automatically. Other filter types retain their native Q. Preset files store FiiO units. Acoustic equivalence on firmware 1.3.0 has not been verified.

## Troubleshooting

**Diagnostics** lets you export the local USB log. **Device** opens FiiO’s official updater website or locates the installer folder. The app does not install firmware. **Advanced** contains a separately confirmed factory reset. A reset can erase device settings and user curves immediately.

Device reads have been tested on firmware 1.3.0. Setting writes, USB changes and reset have been tested only with simulated hardware. EQ persistence after power loss remains unverified. Start with a low listening level.
