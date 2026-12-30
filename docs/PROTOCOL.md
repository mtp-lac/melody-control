# Melody HID settings protocol

Command encodings below come from the supplied Android profile and the official web implementation. Read-only exchanges were captured from a connected SNOWSKY Melody reporting firmware 1.3.0. No settings writes, resets, mode changes, or firmware updates were performed during hardware validation.

## Interface and transport

The connected unit identifies as USB VID `2972`, PID `0126`, revision `0130`, product `SNOWSKY Melody`, manufacturer `FIIO`. Its consumer-control HID collection has usage page `000C`, usage `0001`; the descriptor also defines vendor reports on page `FF01`.

Input/output buffers are 64 bytes including report ID. Settings use ID `07`, leaving 63 bytes for the frame. ID `4B` also occurs in the descriptor but is not used by this app.

On the tested Windows system, `HidD_SetOutputReport` control transfers produced replies; ordinary interrupt-output writes did not. The transport keeps an overlapped input read pending, serializes commands, and spaces output reports by at least 100 ms. Each GET exchange and SET write has an internal two-second timeout that surfaces as `TimeoutException`; caller cancellation remains `OperationCanceledException`. A native control transfer that has not completed when the timeout expires marks the transport unavailable, so later requests fail and the app must reconnect; disposal detaches from a still-pending transfer instead of waiting indefinitely, deferring handle cleanup until the transfer returns. Before a GET request is written, after the pacing delay, queued input reports are drained. Replies whose device response counter is duplicate or older than the last accepted counter are rejected. After a GET timeout, the client sends a different read-only probe command (9 or 11) and consumes its reply; a late reply from the timed-out command is rejected by the probe predicate and by the response-counter ordering before the next user request. This assumes replies advance the device counter in order; an out-of-order late reply with a higher counter than the probe remains a residual hardware-unvalidated case. If the probe itself cannot complete, late-reply recovery also remains unvalidated. This path uses the existing HID interface without installing an audio driver.

## Framing

Offsets exclude the report ID. Multi-byte integers are big-endian unless stated otherwise.

| Offset | Field |
| --- | --- |
| 0–1 | GET `BB 0B`; SET `AA 0A` |
| 2–3 | Outbound sequence counter |
| 4 | Command |
| 5 | Payload byte count |
| 6 onward | Payload, at most 55 bytes |
| 6 + count | CRC |
| 7 + count | Trailer `EE` |

Full reports are padded to 64 bytes. CRC is CRC-8/MAXIM: reflected polynomial `8C`, initial zero, final XOR zero, covering the operation header through payload. It excludes report ID, CRC, and final `EE`. ASCII `123456789` yields `A1`.

A version query with outbound sequence zero starts:

```text
07 BB 0B 00 00 0B 00 AC EE
```

The device uses its own response counter instead of echoing the outbound sequence. Requests are serialized and replies match operation/command, plus the band or slot selector where applicable. A reliable SET acknowledgement/status format was not established, so setters send then perform a separate GET for readback.

## Firmware 1.3.0 reply quirks

Ordinary replies carry CRC and `EE`, which the parser checks. Bytes beyond the expected frame may contain stale data and are ignored. Two narrow exceptions were observed:

- **Version, command 11:** a full report declares three numeric payload bytes, `01 03 00`, without a normal CRC/`EE` trailer. Remaining bytes can be stale. The parser permits this shape only for command 11 with a three-byte payload and 64-byte report, and only when each payload byte is at most 99; other three-byte payloads are rejected.
- **Slot name, command 48:** the reply declares nine payload bytes: slot plus eight name bytes. An extra `EE` appears between payload and CRC; the CRC includes it, and a final `EE` follows. The alternative trailer is verified rather than accepting unchecked name data.

With EQ off (`240`), command 21 returned the requested index followed by zero-valued gain, frequency, Q, and filter fields. Zero frequency/Q indicate inactive parameters, not an editable saved curve. These replies do not establish the contents of a saved user slot. Captured reports in `hardware-readback.log` provide regression fixtures.

A malformed reply for an individual control (for example an unexpected sample-rate length or an invalid slot-name payload) is isolated to that control and marks it unavailable; it does not by itself drop the connection. Transport read/write failures and a failed status poll still disconnect.

## Scalar commands

Scalar GET requests have empty payloads, and replies normally contain one byte. SET normally takes the selected byte. Balance is an exception.

| Command decimal (hex) | Function | Values |
| --- | --- | --- |
| 2 (`02`) | Device volume | 0–60 or 0–120 according to volume mode |
| 3 (`03`) | DAC filter | Five profile values, 0–4 |
| 4 (`04`) | Gain | 0 high, 1 low |
| 5 (`05`) | DAC class | 0 AB, 1 H |
| 6 (`06`) | LED | Reference toggle 0/1 |
| 7 (`07`) | Balance | Two bytes; -12…+12 |
| 8 (`08`) | S/PDIF | Reference toggle 0/1 |
| 9 (`09`) | Sample-rate status | Read-only format index |
| 11 (`0B`) | Firmware version | Three numeric bytes observed |
| 12 (`0C`) | Volume mode | 0 = 60 A, 1 = 120 B |
| 13 (`0D`) | Button/HID mode | 0 A, 1 B |
| 18 (`12`) | Microphone detection | Reference toggle 0/1 |
| 32 (`20`) | USB audio mode | 0 UAC 1.0, 1 UAC 2.0 |
| 33 (`21`) | Factory reset | SET payload `00` |
| 50 (`32`) | DRE | Reference toggle 0/1 |

Format indices 0–14 are 32, 44.1, 48, 88.2, 96, 176.4, 192, 352.8, 384, 705.6, and 768 kHz, then DSD64, DSD128, DSD256, and DSD512.

The reference balance setter sends positive/right as `[0, magnitude]`, and negative/left as `[signed value wrapped to a byte, 0]`. Its getter also accepts unsigned left attenuation, such as `[5,0]` for -5. The app accepts both known left representations and rejects ambiguous nonzero pairs. Only neutral balance was read on hardware; negative writes remain unvalidated.

## Parametric EQ

| Command decimal (hex) | Function | Payload |
| --- | --- | --- |
| 21 (`15`) | Band GET | Index 0–9 |
| 21 (`15`) | Band SET / returned band | Eight bytes as below |
| 22 (`16`) | Select/read preset | Preset byte; GET request empty |
| 23 (`17`) | Master gain | Signed 16-bit dB tenths; GET request empty |
| 25 (`19`) | Save user slot | Slot 160–162 |
| 48 (`30`) | Slot-name GET | Slot 160–162 |
| 48 (`30`) | Slot-name SET | Slot followed by UTF-8 name |

A band payload is:

```text
index, gainHi, gainLo, frequencyHi, frequencyLo, qHi, qLo, filterType
```

Gain is signed 16-bit dB tenths, frequency is unsigned integer Hz, and native FiiO Q is unsigned 16-bit hundredths. The app accepts gain -12…+12 dB in 0.1 dB steps, frequency 20…20,000 Hz, and Q 0.25…8 in 0.01 steps. Values outside wire precision are rejected rather than silently changing the requested value.

Filter IDs are 0 peaking, 1 low shelf, 2 high shelf, 3 band pass, 4 low pass, 5 high pass, and 6 all pass. Factory IDs 0–6 are Jazz, Pop, Rock, Dance, R&B, Classical, and Hip-hop. User slots are 160–162 (`A0`–`A2`); off is 240 (`F0`).

Names have a conservative limit of eight ASCII letters, digits, or underscores. Name replies contain slot plus a fixed eight-byte field with trailing NUL removed. The GUI offers a local flat curve instead of assigning generic reset command 27, which is not assigned by the Melody profile.

The app writes active parameters, sends save command 25, and checks returned active values. Persistence across reconnecting or power loss remains unvalidated.

## Q display convention

Wire and preset values always use native FiiO Q. The optional EqualizerAPO compatibility display maps shelf Q as:

```text
APO displayed Q = native FiiO Q / sqrt(2)
native FiiO Q = APO displayed Q * sqrt(2), quantized to device precision
```

Other filter types retain Q. The mapping follows [original Melody measurements](https://eqpractice.pp.ua/en/fiio-snowsky-melody-equalizer-measurements/) and has not been acoustically validated on firmware 1.3.0. See the [EqualizerAPO configuration reference](https://sourceforge.net/p/equalizerapo/wiki/Configuration%20reference/) for its conventions. A display conversion does not establish identical responses across filter types or firmware revisions.

## Remaining validation

The read-only evidence establishes transport behavior and returned settings on one firmware 1.3.0 unit. Setter encodings are reference-derived; hardware writes, saved EQ persistence, mode changes, and reset remain untested. The timeout, transport-fault, drain, duplicate-counter, probe-resynchronization, and bounded-disposal behavior is covered by simulated checks, not by hardware fault injection; real driver stalls and recovery after an incomplete transfer remain unvalidated. Brightness, display timeout, and orientation are firmware-menu observations without established remote commands. Native firmware flashing is outside this implementation.
