# Carrier phase from the Qualcomm diagnostic port

[Български](diag-phase.bg.md)

What was found while adding the **Qualcomm DIAG measurements (root)** source. Everything here was measured in
December 2026 on **one** phone, a Sony Xperia XZ Premium (G8142, MSM8998) with LineageOS and root. None of it comes
from Qualcomm documentation: field meanings were worked out from the data and may be wrong for other modems.

## Summary

- The Android API of this phone reports no carrier phase, but the modem's measurement logs contain it.
- Next to a NEO-M8T with an RTK fix, the phone's FLOAT solution was **16 cm off horizontally and 8 cm vertically**
  (average of the final errors of three recordings, phone at rest, base 3 m away).
- An independent live session with the corrected timing ended 7 cm off horizontally and 2 cm vertically after 10 minutes.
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
| OnePlus 7 (SM8150) | no phase, L1 + L5 code | same record layout, phase always 0 |

On the OnePlus 7 the polarity bits are set, so the modem seems to track the carrier without giving out the phase. Setting
NV item 7165 (GNSS OEM Feature Mask) to 0 did not change that, and it was restored.
