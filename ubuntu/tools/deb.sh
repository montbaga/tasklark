#!/bin/bash
# Makes the package for Ubuntu: ubuntu/dist/tasklark_<version>_amd64.deb. Needs the .NET SDK 10 and dpkg-deb. Usage: deb.sh [folder for the package]
set -euo pipefail
here=$(cd "$(dirname "$0")/.." && pwd)
out=${1:-$here/dist}
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$here/Directory.Build.props")
id=io.github.montbaga.Tasklark
extension=tasklark@montbaga.github.io
made=$(mktemp -d)
trap 'rm -rf "$made"' EXIT
root=$made/root
umask 022

echo "Tasklark $version for Ubuntu"
dotnet publish "$here/src/App" -c Release -r linux-x64 --self-contained -p:DebugType=none -p:GenerateDocumentationFile=false -o "$root/usr/lib/tasklark" -v q --nologo
rm -rf "$root"/usr/lib/tasklark/{*.pdb,*.h,*.metal,kernels,createdump}  # debugging, and parts for Apple

put() { install -D -m "$1" "$2" "$root/$3"; }
put 755 "$here/packaging/tasklark-update" usr/lib/tasklark/tasklark-update
put 644 "$here/packaging/$id.desktop" "usr/share/applications/$id.desktop"
put 644 "$here/packaging/$id.metainfo.xml" "usr/share/metainfo/$id.metainfo.xml"
put 644 "$here/packaging/$id.svg" "usr/share/icons/hicolor/scalable/apps/$id.svg"
put 644 "$here/shell/bird/tasklark-symbolic.svg" "usr/share/icons/hicolor/symbolic/apps/$id-symbolic.svg"
put 644 "$here/packaging/io.github.montbaga.tasklark.policy" usr/share/polkit-1/actions/io.github.montbaga.tasklark.policy
put 644 "$here/packaging/90-tasklark.conf" usr/lib/environment.d/90-tasklark.conf
mkdir -p "$root/usr/bin" "$root/usr/share/gnome-shell/extensions"
ln -s ../lib/tasklark/tasklark "$root/usr/bin/tasklark"
cp -r "$here/shell" "$root/usr/share/gnome-shell/extensions/$extension"
# The app compares this with its own version, to tell when the desktop still runs the old part.
sed -i "s/\"version-name\": \"[^\"]*\"/\"version-name\": \"$version\"/" "$root/usr/share/gnome-shell/extensions/$extension/metadata.json"
put 644 "$here/packaging/copyright" usr/share/doc/tasklark/copyright
put 644 "$here/THIRD_PARTY_NOTICES.md" usr/share/doc/tasklark/THIRD_PARTY_NOTICES.md
printf 'tasklark (%s) stable; urgency=medium\n\n  * See https://github.com/montbaga/tasklark/releases\n\n -- Monty Bagati <bagati.monty@gmail.com>  %s\n' "$version" "$(date -R)" | gzip -9n > "$made/changelog.gz"
put 644 "$made/changelog.gz" usr/share/doc/tasklark/changelog.gz
find "$root" -type d -exec chmod 755 {} +
find "$root/usr/lib/tasklark" "$root/usr/share" -type f -exec chmod 644 {} +
chmod 755 "$root/usr/lib/tasklark/tasklark" "$root/usr/lib/tasklark/tasklark-update"

mkdir "$root/DEBIAN"
install -m 755 "$here/packaging/prerm" "$root/DEBIAN/prerm"
cat > "$root/DEBIAN/control" <<X
Package: tasklark
Version: $version
Section: utils
Priority: optional
Architecture: amd64
Installed-Size: $(du -sk --exclude=DEBIAN "$root" | cut -f1)
Maintainer: Monty Bagati <bagati.monty@gmail.com>
Homepage: https://github.com/montbaga/tasklark
Depends: gnome-shell (>= 46), libc6 (>= 2.35), libstdc++6, libgcc-s1, zlib1g, libssl3t64 | libssl3, libicu78 | libicu77 | libicu76 | libicu75 | libicu74, libgomp1, libvulkan1, libpulse0, pulseaudio-utils, gjs, gir1.2-gtk-4.0, gir1.2-adw-1 (>= 1.5), at-spi2-core, libglib2.0-bin, desktop-file-utils, tesseract-ocr, espeak-ng, pkexec, ca-certificates
Recommends: mesa-vulkan-drivers, gnome-keyring, fonts-noto-core | fonts-deva
Description: say or type what you want, and it is done
 Taski is a small bird on the screen that works your apps for you: it opens,
 clicks and types, moves files, sets timers and answers questions about what is
 there. Speech and the AI model run on this PC. A long job can go to an AI of
 your choice, if you connect one.
X
(cd "$root" && find usr -type f -print0 | sort -z | xargs -0 md5sum > DEBIAN/md5sums)

mkdir -p "$out"
package=$out/tasklark_${version}_amd64.deb
dpkg-deb --root-owner-group -Zxz --build "$root" "$package" > /dev/null
echo "$package $(du -h "$package" | cut -f1)"
sha256sum "$package"
