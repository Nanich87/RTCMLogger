# Carrier phase from the Qualcomm diagnostic port

[Български](diag-phase.bg.md)

What was found while adding the **Qualcomm DIAG measurements (root)** source. Everything here was measured in
December 2026 on a Sony Xperia XZ Premium (G8142, MSM8998) with LineageOS and root, and partly repeated on a Sony
Xperia X (MSM8956). The numbers are for the XZ Premium unless the Xperia X is named. None of it comes
from Qualcomm documentation: field meanings were worked out from the data and may be wrong for other modems.

## Summary

- The Android API of this phone reports no carrier phase, but the modem's measurement logs contain it.
- Next to a NEO-M8T with an RTK fix, the phone's FLOAT solution was **16 cm off horizontally and 8 cm vertically**
  (average of the final errors of three recordings, phone at rest, base 3 m away).
- An independent live session with the corrected timing ended 7 cm off horizontally and 2 cm vertically after 10 minutes.
- A Sony Xperia X, recorded for 20 minutes in the same place, ended **15 cm off horizontally and 9 cm vertically**.
- There is **no reliable integer fix**, even when the true position is known.

## Where the phase is

The logs are read from `/dev/diag` after selecting them with a log mask. Nothing is written to the modem.

| Log | System | Header | Per satellite | Satellite number | Phase |
| --- | --- | --- | --- | --- | --- |
| `0x1477` | GPS L1 | 28 B | 7 + 63 B | as is | yes |
| `0x1480` | GLONASS L1 | 29 B | 7 + 63 B | minus 64 | yes |
| `0x1756` | BeiDou B1I | 30 B | 7 + 63 B | minus 200 | yes |
| `0x1886` | Galileo E1 | 30 B | 8 + 63 B | minus 44 | present, but jumps; not used |

The last 63 bytes of a satellite record are the same for all systems (little endian):

| Offset | Type | Meaning |
| --- | --- | --- |
| 0 | u16 | C/N0, 0.01 dB-Hz |
| 2 | i16 | latency of the measurement, ms |
| 5 | u16 | number of 20 ms intervals added up, normally 47 |
| 7 | u32 | satellite time, whole ms |
| 11 | f32 | satellite time, fraction of a ms |
| 19 | f32 | range rate, m/s, positive when the range grows |
| 27 | u32 | status: `0x1F` time valid, `0x40` half-cycle polarity known, `0x80` polarity positive, `0x8000000` fresh |
| 44 | i32 | carrier phase, whole cycles |
| 48 | u16 | carrier phase, 1/65536 cycle |
| 58 | u8 | slip counter |

## What was not obvious

- **The phase is sign and magnitude.** The fraction follows the sign of the whole part: −5 and 0.25 mean −5.25.
- **Its sign is opposite to the range.**
- **Half cycles.** With negative polarity the phase is half a cycle off. While the polarity is unknown, the phase
  is left out.
- **Code and phase belong to different moments.** The code is measured *latency* ms before the epoch. The phase is
  about **21 ms** older than the last bit edge (20.4–21.3 ms in three sessions). Being 2.3 ms wrong moved the height
  by about 30 cm, because the error is multiplied by the speed of every satellite.
- **The code can move by 10 ms while the phase stays.** With 46 or 48 intervals instead of 47, the latency is 10 ms
  shorter or longer for the code only. Rare on the XZ Premium, frequent on the Xperia X, where missing it caused false
  jumps and a final error of about 70 cm.
- **The clock bias in the header applies to the code only.**
- **The slip counter is not enough.** It also moves while the phase is smooth. For a phone at rest, the change of the
  phase rate shows real jumps far better than Doppler does. Checked against the base over 20 minutes, false breaks
  went from 2039 to 182 and missed ones from 276 to 36.

## Power saving in the modem

The modem used to switch tracking off for part of every second (DPO, dynamic power optimization), which breaks the
phase. Android's *Force full GNSS measurements* and the full tracking request did not prevent it. On the test phone it
stopped after NV item 5596 was changed from 1 to 0, and the satellites were then tracked without gaps.

The app **does not** do this. Writing NV items can damage the modem, including the IMEI: make a copy of the `modemst1`,
`modemst2`, `fsg` and `fsc` partitions first, and do it only if you can restore them.

## Accuracy

The base was a UM982. A NEO-M8T, 15 cm from the phone, gave the true position: RTK fix with ratio above 9, the same
in four ways of processing.

| Solution, phone at rest | Horizontal | Vertical |
| --- | --- | --- |
| RTKLIB, delay 18.7 ms (wrong) | 30 cm | 32 cm |
| RTKLIB, delay 21.0 ms | **16 cm** | **8 cm** |

These are average final errors of three recordings of 8 to 20 minutes. The delay was found from the same recordings.

One more session was run afterwards, live in the app, as an independent check of the corrected delay:

| Time from the start | Horizontal | Vertical |
| --- | --- | --- |
| 2 min | 61 cm | 47 cm |
| 4 min | 21 cm | 13 cm |
| 7 min | 7 cm | 11 cm |
| 10 min | **7 cm** | **2 cm** |

It is a single session, and the position was read with a resolution of about 10 cm horizontally, so such a good
result should not be expected every time.

- The phone lay on a sloping roof, so part of the sky was blocked and reflections are likely.
- With the true position known, the double differences still miss whole cycles by about 0.16 cycle (3 cm). The offsets
  differ between satellites and their cause is unknown. The fixes RTKLIB reported were false, so the app keeps this
  mode at FLOAT.
- A moving phone is much worse: errors above 2 m were seen in kinematic mode.

## Other phones

| Phone | Android API | DIAG logs |
| --- | --- | --- |
| Sony Xperia XZ Premium (MSM8998) | no phase | phase on GPS, GLONASS and BeiDou |
| Sony Xperia X (MSM8956) | measurements not supported | phase on GPS, GLONASS and BeiDou; no Galileo records |
| OnePlus 7 (SM8150) | no phase, L1 + L5 code | same record layout, phase always 0 |

### Sony Xperia X

LineageOS 18.1 (Android 11), root through ADB. The recording was processed on a computer with the app's converter and
RTKLIB (GPS and BeiDou), against the position known from the NEO-M8T. The phone was put back in the same place by hand,
so a few centimetres may come from that.

| Time from the start | Horizontal | Vertical |
| --- | --- | --- |
| 2 min | 22 cm | 19 cm |
| 5 min | 1 cm | 18 cm |
| 10 min | 9 cm | 7 cm |
| 20 min | **15 cm** | **9 cm** |

- The phase delay measured on GPS is 21.0 ± 0.1 ms, the same as on the XZ Premium.
- The modem did not switch tracking off once in 20 minutes, although NV item 5596 is 1. The reason is not known.
- The GLONASS phase does not fit the known position, by decimetres and more. The cause is unknown. The app computes with
  GPS and BeiDou only in this mode.
- The phone must be kept awake, otherwise seconds are missing. The app's service does that.
- The app itself has not been run on this phone.

### OnePlus 7

On the OnePlus 7 the polarity bits are set, so the modem seems to track the carrier without giving out the phase. Setting
NV item 7165 (GNSS OEM Feature Mask) to 0 did not change that, and it was restored.
