<#
 Builds librtklib_enc.so with the Android NDK clang (no CMake needed) and copies it to
 RTCMLogger\libs\<abi>\ . Run:  build_so.cmd        (or: powershell -File build_so.ps1)
 Options: -Abis arm64-v8a,x86_64   -Api 24   -NdkDir <path>   -RtklibDir <path to RTKLIB checkout>
#>
param(
  [string]$RtklibDir = "$PSScriptRoot\third_party\RTKLIB",
  [string]$NdkDir,
  [string[]]$Abis = @("arm64-v8a", "x86_64"),
  [int]$Api = 24,
  [string]$NdkVersion = "27.2.12479018"
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

# ---- 1. RTKLIB sources (rtklibexplorer fork by default; any RTKLIB checkout works) ----
function Find-Git {
  $g = Get-Command git -ErrorAction SilentlyContinue
  if ($g) { return $g.Source }
  $cands = @("$env:ProgramFiles\Git\cmd\git.exe", "${env:ProgramFiles(x86)}\Git\cmd\git.exe", "$env:LOCALAPPDATA\Programs\Git\cmd\git.exe")
  # Git that ships with Visual Studio
  foreach ($vs in @("$env:ProgramFiles\Microsoft Visual Studio", "${env:ProgramFiles(x86)}\Microsoft Visual Studio")) {
    if (Test-Path $vs) {
      Get-ChildItem $vs -Recurse -Filter git.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like "*\Git\cmd\git.exe" } | ForEach-Object { $cands += $_.FullName }
    }
  }
  foreach ($c in $cands) { if (Test-Path $c) { return $c } }
  return $null
}

if (-not (Test-Path "$RtklibDir\src\rtklib.h")) {
  $git = Find-Git
  if ($git) {
    Write-Host "Cloning RTKLIB with $git ..."
    & $git clone --depth 1 https://github.com/rtklibexplorer/RTKLIB.git $RtklibDir
    if ($LASTEXITCODE -ne 0) { throw "git clone failed" }
  } else {
    Write-Host "git not found - downloading RTKLIB as a zip ..."
    $tmp = Join-Path $env:TEMP "rtklib_ex.zip"
    $ext = Join-Path $env:TEMP "rtklib_ex_unzip"
    if (Test-Path $ext) { Remove-Item $ext -Recurse -Force }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri "https://github.com/rtklibexplorer/RTKLIB/archive/refs/heads/main.zip" -OutFile $tmp
    Expand-Archive -Path $tmp -DestinationPath $ext -Force
    New-Item -ItemType Directory -Force (Split-Path $RtklibDir) | Out-Null
    Move-Item (Get-ChildItem $ext -Directory | Select-Object -First 1).FullName $RtklibDir
    Remove-Item $tmp -Force
  }
}
$src = "$RtklibDir\src"
$defs = @("-DENAGLO", "-DENAGAL", "-DENAQZS", "-DENACMP", "-DNFREQ=3")
if (Select-String -Path "$src\rtklib.h" -Pattern "code2freq" -Quiet) {
  $defs += "-DRTKW_RTKLIB_EX"; Write-Host "RTKLIB flavour: EX"
} else { Write-Host "RTKLIB flavour: 2.4.3-b34" }

# ---- 2. Android NDK (r18 or newer; older ones in Visual Studio's ndk-bundle usually lack a usable clang) ----
function Get-SdkRoots {
  @($env:ANDROID_HOME, $env:ANDROID_SDK_ROOT, "$env:LOCALAPPDATA\Android\Sdk",
    "${env:ProgramFiles(x86)}\Android\android-sdk", "$env:ProgramFiles\Android\android-sdk") |
    Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique
}
function Get-NdkMajor($p) {
  $f = "$p\source.properties"
  if (Test-Path $f) {
    $m = Select-String -Path $f -Pattern '^Pkg\.Revision\s*=\s*(\d+)' | Select-Object -First 1
    if ($m) { return [int]$m.Matches[0].Groups[1].Value }
  }
  return 0
}
# 64-bit NDKs use windows-x86_64, old 32-bit ones use windows
function Get-NdkBin($p) {
  foreach ($h in "windows-x86_64", "windows") {
    $b = "$p\toolchains\llvm\prebuilt\$h\bin"
    if (Test-Path "$b\clang.exe") { return $b }
  }
  return $null
}
function Test-Ndk($p) {
  if (-not $p) { return $false }
  if (-not (Get-NdkBin $p)) { return $false }
  return (Get-NdkMajor $p) -ge 18
}
function Find-Ndk {
  $cands = @($env:ANDROID_NDK_HOME, $env:ANDROID_NDK_ROOT)
  if (Test-Path "$root\third_party\ndk") {
    Get-ChildItem "$root\third_party\ndk" -Directory | Sort-Object Name -Descending | ForEach-Object { $cands += $_.FullName }
  }
  foreach ($s in Get-SdkRoots) {
    if (Test-Path "$s\ndk") { Get-ChildItem "$s\ndk" -Directory | Sort-Object Name -Descending | ForEach-Object { $cands += $_.FullName } }
    if (Test-Path "$s\ndk-bundle") { $cands += "$s\ndk-bundle" }
  }
  foreach ($c in $cands) {
    if ($c) {
      if (Test-Ndk $c) { return $c }
      if (Test-Path $c) { Write-Host "  skipping $c (no usable clang, or older than r18)" }
    }
  }
  return $null
}

if ($NdkDir -and -not (Test-Ndk $NdkDir)) {
  Write-Warning "'$NdkDir' has no usable clang.exe (needs NDK r18+). Searching for another NDK ..."
  $NdkDir = $null
}
if (-not $NdkDir) { $NdkDir = Find-Ndk }

if (-not $NdkDir) {
  Write-Host "No usable NDK found - trying sdkmanager ..."
  foreach ($s in Get-SdkRoots) {
    $sm = @(Get-ChildItem "$s\cmdline-tools" -Directory -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName)\bin\sdkmanager.bat" }) +
          @("$s\tools\bin\sdkmanager.bat") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($sm) {
      try {
        "y`ny`ny`ny`ny`ny`ny`ny" | & $sm "--sdk_root=$s" "ndk;$NdkVersion"
      } catch { Write-Warning "sdkmanager failed: $($_.Exception.Message) (a folder under Program Files may need an administrator prompt)" }
      $NdkDir = Find-Ndk
      if ($NdkDir) { break }
    }
  }
}

if (-not $NdkDir) {
  $ndkZipUrl = "https://dl.google.com/android/repository/android-ndk-r27c-windows.zip"
  $answer = Read-Host "Download Android NDK r27c (~700 MB) into '$root\third_party\ndk'? [y/N]"
  if ($answer -match '^[yY]') {
    $zip = Join-Path $env:TEMP "android-ndk-r27c-windows.zip"
    $ProgressPreference = 'SilentlyContinue'
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Write-Host "Downloading $ndkZipUrl ..."
    Invoke-WebRequest -Uri $ndkZipUrl -OutFile $zip
    New-Item -ItemType Directory -Force "$root\third_party\ndk" | Out-Null
    Write-Host "Extracting (a few minutes) ..."
    Expand-Archive -Path $zip -DestinationPath "$root\third_party\ndk" -Force
    Remove-Item $zip -Force
    $NdkDir = Find-Ndk
  }
}

if (-not $NdkDir) {
  throw "No usable Android NDK (r18+). Install one (Visual Studio: Tools > Android > Android SDK Manager > Tools > Android NDK, or https://developer.android.com/ndk/downloads) and re-run, optionally with -NdkDir ""<path>""."
}
Write-Host "NDK: $NdkDir (r$(Get-NdkMajor $NdkDir))"
$NdkDir = (Resolve-Path $NdkDir).Path
$bin = Get-NdkBin $NdkDir

# ---- 3. compile per ABI ----
$triples = @{ "arm64-v8a" = "aarch64-linux-android"; "x86_64" = "x86_64-linux-android"; "armeabi-v7a" = "armv7a-linux-androideabi" }
$core = @("rtkcmn", "rtcm", "rtcm2", "rtcm3", "rtcm3e", "rtksvr", "stream", "rtkpos", "pntpos", "ephemeris", "solution", "sbas",
          "preceph", "lambda", "ppp", "ppp_ar", "rcvraw", "rinex", "options", "tides", "geoid", "ionex")
$rcv  = @("binex", "crescent", "javad", "novatel", "nvs", "rt17", "septentrio", "skytraq", "swiftnav", "ublox", "unicore")
$files = @("$root\native\rtkw_encoder.c", "$root\native\rtkw_rtk.c") +
         ($core | ForEach-Object { "$_.c" }) +
         ($rcv  | ForEach-Object { "rcv\$_.c" })

foreach ($abi in $Abis) {
  if (-not $triples.ContainsKey($abi)) { throw "unknown ABI $abi" }
  $outDir = "$root\RTCMLogger\libs\$abi"
  New-Item -ItemType Directory -Force $outDir | Out-Null
  $out = "$outDir\librtklib_enc.so"
  Write-Host "Building $abi ..."
  $ccArgs = @("--target=$($triples[$abi])$Api", "-shared", "-fPIC", "-O2", "-fvisibility=hidden", "-w") + $defs +
          @("-I.", "-I$root\native") + $files +
          @("-lm", "-Wl,--no-undefined", "-Wl,-soname,librtklib_enc.so", "-Wl,-z,max-page-size=16384", "-o", $out)
  # compile from the RTKLIB source folder: relative names keep local paths (__FILE__) out of the binary
  Push-Location $src
  try { & "$bin\clang.exe" @ccArgs } finally { Pop-Location }
  if ($LASTEXITCODE -ne 0) { throw "clang failed for $abi" }
  & "$bin\llvm-strip.exe" --strip-unneeded $out

  $syms = & "$bin\llvm-nm.exe" -D --defined-only $out | Out-String
  foreach ($n in "rtkw_enc_create", "rtkw_enc_destroy", "rtkw_enc_epoch", "rtkw_enc_last_dropped",
                "rtkw_rtk_create", "rtkw_rtk_destroy", "rtkw_rtk_start", "rtkw_rtk_stop", "rtkw_rtk_get_solution", "rtkw_rtk_set_position") {
    if ($syms -notmatch "\b$n\b") { throw "$abi : symbol $n is not exported" }
  }
  Write-Host ("  OK  {0}  ({1:N0} bytes)" -f $out, (Get-Item $out).Length)
}
Write-Host "`nDone. Rebuild the RTCMLogger project in Visual Studio."
