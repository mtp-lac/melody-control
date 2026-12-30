# Read-only Android and official web findings

Sources: supplied FiiO+Control_5.0.0_APKPure.xapk; official https://fiiocontrol.fiio.com/ and /static/js/index-BZZHTbUW.js retrieved during this task. Original inputs unchanged. No application or device code executed, no device commands sent. Tooling: official JADX 1.5.7 downloaded only into this analysis directory; decompiler emitted 106 errors, so missing Java methods cannot be treated as absent app behavior. The Android application is Flutter; much functional code lives outside Java.

## Local evidence

- sc_product_info-melody.json: exact SQLite row for SNOWSKY MELODY. Source database apk/assets/flutter_assets/assets/database/sc_config_default.db, table sc_product_info, row id54.
- sc_func_info-melody.json: exact parsed function_msg from sc_func_info row id72, device_type114, profile version1.1.0. This is not proof that firmware1.3.0 has no additional controls.
- web-index-BZZHTbUW.js: official current minified source snapshot. Offsets below are zero-based UTF-16 character offsets (ASCII ranges correspond to bytes only before non-ASCII text); use web-protocol-excerpts.txt for exact copied context.
- source-sha256.json: source integrity hashes; crc8-maxim-table.json: complete256-byte table recovered from ordinary frame checksum code.

## Transport and basic framing

- Product profile: device_type114; connect_mode3; command_builder_type101; version command0xb; Android/Web clients; no advertised Bluetooth address range (product JSON lines4-27).
- Official web Hm uses navigator.hid requestDevice/sendReport and event.data inputreport. pp at884502 maps special devices KA17=1,JA11=2,USB20=0, default7; Melody follows default7. Z4e at1134832 has no Melody-specific adapter.
- Frame builder $e at888135 creates [header,start,seqHi,seqLo,command,payloadLength,...payload,CRC,0xEE]. SET header AA0A; GET header BB0B (enums884616). Sequence starts0, increments modulo65536. Scalar GET payload is empty; scalar SET is one byte in common builders. Report ID is separate from this payload in WebHID; Windows report buffer must account for its report ID byte separately.
- Checksum at884731 uses table[crc XOR byte], initial0, across header through payload, before checksum and EE. Every table element verified equivalent to right-shifting reflected polynomial0x8C; xorout0. Check input ASCII123456789 produces0xA1. Firmware GET seq0 payload: BB 0B 00 00 0B 00 AC EE. This is ordinary CRC functionality, unrelated to security protection.
- Response convention: BB0B, payload length at offset5, payload starts6. qn at1182929 checks only BB0B and optional minimum array length. PEQ parser indexes listed below establish response payload fields.
- Hm waits2s. Its generic input listener does not validate sequence or report ID, and usually accepts any non-PEQ-name report. Newer su bus regex at967760 matches BB0B + any2-byte sequence + command, ignoring sequence. No verified SET ACK status schema or response sequence-echo guarantee was established. Modern generic adapter setters typically send without awaiting an ACK; explicit GET readback should confirm values.

## Melody settings advertised by Android profile

| Feature | Command decimal(hex) | Values / evidence lines |
|---|---|---|
| Sample rate read |9(09)| values0..14:32k,44.1k,48k,88.2k,96k,176.4k,192k,352.8k,384k,705.6k,768k,DSD64,128,256,512; lines34-109 |
| UAC version |32(20)|0=1.0,1=2.0; lines116-132 |
| Gain |4(04)|0=high,1=low; lines139-155 |
| HID/button mode |13(0D)|0=A,1=B; lines162-178 |
| LED switch |6(06)|UI switch; lines185-191 |
| Microphone detect |18(12)|UI switch; lines194-200 |
| S/PDIF/coaxial |8(08)|UI switch; lines330-336 |
| DRE |50(32)|UI switch; lines339-345 |
| DAC operation |5(05)|0=AB,1=H; lines348-364 |
| Volume steps |12(0C)|0=60A,1=120B; lines371-387 |
| Volume |2(02)|initial max60,min0,step1; max changes with command12; lines394-409 |
| Balance |7(07)|max12,step1; lines412-420 |
| DAC filter |3(03)|values0..4 map localized keys filter_3,filter_2,filter_1,filter_4,filter_5; lines423-458 |
| Factory reset |33(21)|advertised visible; lines485-488; web bk setter uses payload[0] at1179860 |

Switch truth polarity was not independently established by Android Dart code. Generic web setters transmit passed0/1 unchanged. Android command interval100ms (line504). Display brightness, display timeout and screen orientation are not advertised by this Melody1.1.0 profile; do not guess them from unrelated generic device command constants. Generic web FILTER_MODE=4 conflicts with Melody-specific Android filter3 and gain4: use the Melody profile for command selection.

## PEQ

- Android lines205-315:10bands; all7filter type integers0..6; gain -12..12dB step0.1. Presets0Jazz,1Pop,2Rock,3Dance,4R&B,5Classical,6Hip-hop; custom USER1=160(A0),USER2=161(A1),USER3=162(A2); EQ-off=240(F0). Separate eqSwitch command26 support=false.
- Commands:21(15)band,22(16)preset,23(17)master gain,24(18)band count,25(19)save preset,48(30)name. Android eqResetCmd=0 (disabled/unassigned), although generic web RESET_PRE=27 exists: do not assume reset27 is supported by Melody.
- Official Ge enum near881450:0Peaking,1Low shelf,2High shelf,3Band pass,4Low pass,5High pass,6All pass. No notch enum.
- Official function bounds near944674:frequency20..20000Hz integer; Q default0.25..8 at960900 with0.01 precision. Android does not independently list Q/frequency limits. Official web Md default permits gain -24..12 and omits Melody override, conflicting with Android -12..12; prefer the Melody-specific limit.
- QN at1177859:SET21 payload[index,gainHi,gainLo,freqHi,freqLo,qHi,qLo,filterType]. Gain is signed16-bit big-endian round(dB*10); frequency unsigned16-bit big-endian; Q unsigned16-bit big-endian round(Q*100). WT GET21 payload[index]. No floating-point wire fields.
- Response PEQ band indexes:6band index,7-8gain,9-10frequency,11-12Q,13filterType (Sn at1177260). Length field is8 for this payload.
- Global gain23:SET payload signed16BE tenths; GET empty; response payload first2bytes signed16BE divided10. Preset22:SET minimal-length big-endian integer; USER1..3 andF0 are1byte. GET empty; response entire payload is big-endian preset integer.
- Save25 sends preset byte. Name48:GET payload preset minimalBE; SET preset minimalBE + UTF8 name. Web UI strips non-word characters and limits8characters (vw default8);8ASCII is source-backed conservative interoperability limit. Response name parser checks preset prefix and decodes remaining UTF8 bytes, removing NUL.

## Uncertainties that require benign readback or a supplied protocol document

- Exact SET ACK/status and sequence echo behavior; common source simply consumes reply or sends without ACK.
- Balance negative direction: official common uk at1179159 uses positive->[0,x], negative->[x,0] and Uint8Array wraps negative into two-complement byte. Getter treats both bytes as unsigned attenuations. This appears inconsistent; do not silently claim either representation as hardware-proven.
- Firmware11 common helper at1146521 returns numeric payload bytes as an array; do not assume UTF8 version string until a real read shows it.
- Display-only controls and newer firmware features remain unverified.
- Bluetooth UUIDs are irrelevant to the demonstrated Melody WebHID path; no Melody BLE route or UUID established.
- Native firmware updating, protection handling and authentication are outside this fact investigation.