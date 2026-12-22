#!/bin/bash
# Monta o Alvis Home.app neste Mac. Uso: mac/build.sh [arm64|x64]
set -euo pipefail
cd "$(dirname "$0")"
arch="${1:-$([ "$(uname -m)" = arm64 ] && echo arm64 || echo x64)}"
case "$arch" in arm64) name=AppleSilicon;; x64) name=Intel;; *) echo "Use arm64 ou x64."; exit 1;; esac
version=$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' AlvisHome.Mac.csproj)
out="dist/$arch"; app="$out/Alvis Home.app"
rm -rf "$out"; mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

dotnet publish AlvisHome.Mac.csproj -c Release -r "osx-$arch" --self-contained true -p:PublishSingleFile=true -p:DebugType=none -o "$out/files" -v q --nologo
cp "$out"/files/* "$app/Contents/MacOS/"
chmod 755 "$app/Contents/MacOS/AlvisHome"
sed "s/@VERSAO@/$version/g" Info.plist > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
cp AlvisHome.icns "$app/Contents/Resources/"
python3 licencas.py "osx-$arch" "$app/Contents/Resources/Licencas.txt"

# Sem uma conta de desenvolvedor da Apple, a assinatura só garante que o pacote está inteiro.
xattr -cr "$app"
find "$app/Contents/MacOS" -name '*.dylib' -exec codesign --force -s - {} \;
codesign --force -s - "$app"
codesign --verify --deep --strict --verbose=1 "$app"
rm -rf "$out/files"
ditto -c -k --keepParent "$app" "dist/AlvisHome-Mac-$name.zip"
shasum -a 256 "dist/AlvisHome-Mac-$name.zip"
