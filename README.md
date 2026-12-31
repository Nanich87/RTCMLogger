# RTCMLogger

**English** | [Български](README.bg.md)

[![Build](https://github.com/Nanich87/RTCMLogger/actions/workflows/build.yml/badge.svg)](https://github.com/Nanich87/RTCMLogger/actions/workflows/build.yml)

Android app (.NET for Android, C#) that reads the phone's raw GNSS measurements,
encodes them as RTCM 3 MSM7 and, optionally, computes a DGNSS/RTK position on the
phone with an embedded [RTKLIB](https://github.com/rtklibexplorer/RTKLIB) engine.

## Features

- Raw measurements for GPS, GLONASS, Galileo, QZSS and BeiDou
- Recording to an `.rtcm3` file, with a `.diag.txt` file of signal statistics
- Live RTCM 3 stream over TCP port 5000, e.g. for RTKNAVI
- On-device positioning with corrections from an NTRIP caster: kinematic RTK or code-only DGNSS
- Optional separate ephemeris stream, from the same caster or from another server
- Optional publishing of the solution as Android's mock GPS location
- Keeps working while another app is on the screen
- Experimental: carrier phase from the diagnostic port of a Qualcomm modem, for rooted phones whose Android API reports none

Results depend on the phone: many models report no usable carrier phase, in which
case only the code-only DGNSS mode is useful.

## Download

Get the signed APK from the [latest release](https://github.com/Nanich87/RTCMLogger/releases/latest).

## Requirements

- Android 7.0 (API 24) or newer, on a phone that exposes raw GNSS measurements
- .NET 11 SDK with the `android` workload and JDK 21, or Visual Studio 2026 with the .NET mobile workload
- Only to rebuild the native library: Windows and Android NDK r18 or newer

## Build

```powershell
git clone https://github.com/Nanich87/RTCMLogger.git
cd RTCMLogger
dotnet workload install android
dotnet build RTCMLogger.sln -c Debug
```

Or open `RTCMLogger.sln` in Visual Studio, select the phone and run.

### GitHub Actions

[`.github/workflows/build.yml`](.github/workflows/build.yml) builds a Release APK on every
push to `main` and pull request, or when started manually. Download it from the
run's *Artifacts* (`RTCMLogger-apk`). The APK is signed with a temporary debug key that
changes between runs, so uninstall the previous build before installing a new one.

Pushing a version tag such as `v1.2.3` runs
[`release.yml`](.github/workflows/release.yml), which publishes a release with an APK signed with
the permanent key from the repository secrets. Release notes are read from `docs/releases/<tag>.md`.

### Native library

Prebuilt `librtklib_enc.so` files for `arm64-v8a` and `x86_64` are included.
Rebuild them after changing anything in `native/`:

```powershell
.\build_so.cmd
```

The script clones RTKLIB into `third_party/` if it is missing, finds an installed
NDK (or offers to download one) and writes to `RTCMLogger/libs/<abi>/`.
It takes the current RTKLIB `main`; the last checkout used here was commit
`755e6379ae600e71980b6b20d846d6d35ca8a1aa`.

## Usage

1. Press **Start** and grant *precise* location.
2. For on-device positioning, enable **Compute RTK on the phone** and fill in the NTRIP
   host, port, mountpoint, user and password. The user and password must not contain `@` or `:`.
3. If the base sends no ephemeris (RTCM 1019/1020/1045/1046), set an ephemeris mountpoint.
   If it is on another server, enable **Separate ephemeris server** and fill in that server's host, port and login.
   By default this is `AGROEKIP` (Bulgaria) on the free [Centipede](https://docs.centipede.fr/) caster; turn it off
   if the base sends ephemeris itself.
4. For mock location, select the app under *Developer options > Select mock location app*.
   **Mock: only FLOAT and FIX** leaves other apps without a position until RTK has one, instead of
   letting them fall back to the phone's own GPS.
5. **Phone is not moving** computes one point per session. Stop and start again at the next point.

### Qualcomm DIAG measurements

**Qualcomm DIAG measurements (root)** reads the modem's measurement logs from `/dev/diag` through `su`,
while the session runs. It selects which logs are sent and writes no modem settings. Turn
**Code-only DGNSS** off to use the phase. It was worked out and tested on a Sony Xperia XZ
Premium (MSM8998, LineageOS); there GPS, GLONASS and BeiDou have phase on L1 and Galileo has code only.
A recording from a Sony Xperia X was also checked, but the app itself has not been run on that phone.
Other modems may use another record layout, or leave the phase out. In this mode the solution stays FLOAT:
integer fixes were not reliable in the tests.

The record format, the timing and the measured accuracy are described in [docs/diag-phase.md](docs/diag-phase.md).

### Processing options

An RTKLIB configuration file named `rtk.conf` in the app's external files directory
replaces the built-in processing defaults.

### Connect from a PC

```
adb forward tcp:5000 tcp:5000
```

In RTKNAVI, set the rover input to *TCP Client*, `localhost:5000`, format *RTCM 3*.

## Privacy and security

- `.rtcm3` recordings contain raw measurements from which your position can be computed.
- While running, the TCP stream is unauthenticated and listens on all network interfaces,
  so other devices on the same network can read it.
- NTRIP credentials are stored unencrypted in the app's private preferences.

## Project layout

| Path | Contents |
| --- | --- |
| `RTCMLogger/` | Android app |
| `RTCMLogger/libs/` | Prebuilt native libraries |
| `native/` | C wrapper around RTKLIB (RTCM encoder and RTK server) |
| `.github/workflows/` | GitHub Actions build |
| `build_so.ps1`, `build_so.cmd` | Native build |

## License

The code of this project is released under the [MIT License](LICENSE).

## Third-party code

RTKLIB is distributed under the BSD 2-clause license; see
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
