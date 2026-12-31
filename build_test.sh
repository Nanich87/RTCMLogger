#!/bin/sh
# Builds a test APK that installs next to the released app: own package name, name "RTCMLogger beta",
# debug key, arm64 only. Usage: ./build_test.sh [output folder, default build_test]
set -e
root=$(cd "$(dirname "$0")" && pwd)
out=${1:-$root/build_test}
mkdir -p "$out"
sed -e 's/package="com.gnnmobile.rtcmlogger"/package="com.gnnmobile.rtcmlogger.beta"/' \
    -e 's/android:label="@string\/app_name"/android:label="RTCMLogger beta"/' \
    "$root/RTCMLogger/AndroidManifest.xml" > "$out/AndroidManifest.xml"
# the project resolves this path against its own folder
manifest=$(realpath --relative-to="$root/RTCMLogger" "$out/AndroidManifest.xml")
dotnet build "$root/RTCMLogger/RTCMLogger.csproj" -c Debug -v q -nologo \
    -p:RuntimeIdentifier=android-arm64 -p:EmbedAssembliesIntoApk=true -p:AndroidManifest="$manifest" \
    -p:BaseIntermediateOutputPath="$out/obj/" -o "$out/bin"
ls -l "$out"/bin/*beta-Signed.apk
