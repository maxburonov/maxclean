#!/bin/zsh
# Max Clean — Apple Silicon uchun .app va .dmg yig'ish
# Ishlatish:  ./build.sh            (versiya: 0.1.2)
#             ./build.sh 0.1.3      (yangi versiya)
set -e
setopt pipefail
cd "$(dirname "$0")"

VERSION="${1:-0.3.7}"
BUILD="$(date +%Y%m%d%H%M)"
APP="build/Max Clean.app"

# "Max Clean Dev" sertifikati bo'lsa — barqaror imzo (Full Disk Access har build'da yo'qolmaydi)
IDENTITY="-"
if security find-identity -p codesigning 2>/dev/null | grep -q "Max Clean Dev"; then IDENTITY="Max Clean Dev"; fi
if [ -n "$MAC_CERT_P12" ] && [ "$IDENTITY" = "-" ]; then
  echo "❌ MAC_CERT_P12 bor, lekin «Max Clean Dev» sertifikati topilmadi"; exit 1
fi

# Butunlik tekshiruvi: dastur faqat shu sertifikat bilan imzolangan bo'lsa ishlaydi
SHIELD="Sources/MaxClean/Core/Shield.swift"
mkdir -p build; cp "$SHIELD" build/shield.bak
trap 'mv -f build/shield.bak "$SHIELD" 2>/dev/null || true' EXIT
if [ "$IDENTITY" != "-" ]; then
  PEM="$(security find-certificate -c "Max Clean Dev" -p)"
  [ -n "$PEM" ] || { echo "❌ Sertifikat o'qilmadi"; exit 1; }
  CERT_HASH="$(printf '%s\n' "$PEM" | openssl x509 -outform der | shasum -a 256 | cut -d' ' -f1)"
  [ ${#CERT_HASH} -eq 64 ] || { echo "❌ Sertifikat xeshi olinmadi"; exit 1; }
  sed -i '' "s/__MAX_CERT_SHA256__/$CERT_HASH/" "$SHIELD"
  echo "▶ Butunlik tekshiruvi yoqildi (${CERT_HASH:0:12}…)"
fi

echo "▶ Kompilyatsiya (arm64, release)…"
swift build -c release --arch arm64

BIN="$(swift build -c release --arch arm64 --show-bin-path)/MaxClean"

echo "▶ .app paketi…"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/MaxClean"
sed -e "s/__VERSION__/$VERSION/" -e "s/__BUILD__/$BUILD/" Resources/Info.plist > "$APP/Contents/Info.plist"

echo "▶ Ikonka…"
ICONSET="build/AppIcon.iconset"
rm -rf "$ICONSET"; mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  sips -z $s $s Resources/AppIcon.png --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  d=$((s*2))
  sips -z $d $d Resources/AppIcon.png --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"

strip -x "$APP/Contents/MacOS/MaxClean" || true
echo "▶ Imzolash ($IDENTITY)…"
if [ "$IDENTITY" = "-" ]; then
  codesign --force --deep --sign - "$APP"
else
  # Sertifikat bilan imzolab bo'lmasa — build to'xtaydi (aks holda butunlik tekshiruvi dasturni qulflab qo'yardi)
  codesign --force --deep --sign "$IDENTITY" "$APP"
fi
codesign --verify --deep --strict "$APP"
if [ "$IDENTITY" != "-" ]; then
  # Ilovaga aynan o'sha sertifikat qo'yilganini tekshiramiz — aks holda foydalanuvchilar qulflanib qolardi
  rm -f build/leaf0 build/leaf1 build/leaf2 build/leaf3
  (cd build && codesign -d --extract-certificates=leaf "../$APP" 2>/dev/null)
  SIGNED="$(shasum -a 256 build/leaf0 | cut -d' ' -f1)"
  [ "$SIGNED" = "$CERT_HASH" ] || { echo "❌ Imzo sertifikati mos kelmadi ($SIGNED ≠ $CERT_HASH)"; exit 1; }
  rm -f build/leaf0 build/leaf1 build/leaf2 build/leaf3
fi

echo "▶ DMG…"
DMG="build/MaxClean-$VERSION.dmg"
rm -f "$DMG"
STAGE="build/dmg"
rm -rf "$STAGE"; mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
hdiutil create -volname "Max Clean" -srcfolder "$STAGE" -ov -format UDZO "$DMG" >/dev/null
rm -rf "$STAGE" "$ICONSET"

echo "✅ Tayyor: $APP"
echo "✅ DMG:    $DMG"
echo "Ishga tushirish: open \"$APP\""
