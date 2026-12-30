#!/bin/bash
# Installs a test build on this Mac: unpacks ~/dev/RockHero/app.tar, keeps only the Apple silicon code, and signs it for this Mac only.
# A build to publish is signed with scripts/sign-mac.sh of the Server repo instead.
set -e
cd ~/dev/RockHero
rm -rf universal && mkdir universal
tar -xf app.tar -C universal
rm -rf Game/RockHero.app
ditto --arch arm64 universal/RockHero.app Game/RockHero.app
rm -rf universal app.tar
app=Game/RockHero.app
chmod +x "$app"/Contents/MacOS/*
xattr -cr "$app"
security unlock-keychain -p "$(cat ~/.appstoreconnect/build-keychain-pass)" build.keychain
sign() { codesign -f --timestamp=none --keychain build.keychain-db -s "Apple Development" "$@" 2>&1 | grep -v 'replacing existing' || true; }
find "$app/Contents/PlugIns" "$app/Contents/Frameworks" -type f \( -name '*.dylib' -o -name '*.bundle' -o -name '*.so' \) | while read -r f; do sign "$f"; done
sign "$app"
find "$app/Contents/MacOS" "$app/Contents/PlugIns" "$app/Contents/Frameworks" -type f \( -name '*.dylib' -o -name '*.bundle' -o -path '*/MacOS/*' \) | while read -r f; do echo "$(lipo -archs "$f") ${f#"$app/Contents/"}"; done
codesign --verify --deep --strict --verbose=1 "$app"
du -sh "$app"
