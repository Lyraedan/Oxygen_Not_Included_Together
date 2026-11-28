#!/usr/bin/env sh
# Publish self-contained linux-x64 dedicated server.
set -eu

CONFIG="${1:-Release}"
RID="${3:-linux-x64}"
OUT="${2:-$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)/artifacts/$RID}"
PROJ="$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)/ONI_Together_DedicatedServer.csproj"
PKGDIR="$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)/packaging"

rm -rf "$OUT"
mkdir -p "$OUT"

dotnet publish "$PROJ" \
    -c "$CONFIG" \
    -r "$RID" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:PublishTrimmed=false \
    -o "$OUT"

cp "$PKGDIR/linux/ONI_Together_DedicatedServer.sh" "$OUT/"
cp "$PKGDIR/linux/make-appimage.sh" "$OUT/"
cp "$PKGDIR/linux/oni-dedicated-server.service" "$OUT/"
cp "$PKGDIR/../Assets/dedi-icon.png" "$OUT/"
chmod +x "$OUT/ONI_Together_DedicatedServer" "$OUT/ONI_Together_DedicatedServer.sh" "$OUT/make-appimage.sh" 2>/dev/null || true
tar --force-local --owner=0 --group=0 --mode=755 -czf "$OUT.tar.gz" -C "$OUT" . 2>/dev/null \
    || tar -czf "$OUT.tar.gz" -C "$OUT" .
echo "$RID published to $OUT and $OUT.tar.gz"
