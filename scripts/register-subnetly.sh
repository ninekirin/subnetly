#!/usr/bin/env sh
# Register this installation for the current Linux user. No system-wide changes.
set -eu
app=$(CDPATH= cd -P "$(dirname "$0")" && pwd)/Subnetly
test -x "$app"
data=${XDG_DATA_HOME:-"$HOME/.local/share"}
mkdir -p "$data/applications" "$data/mime/packages"
cat > "$data/mime/packages/kirin-subnetly.xml" <<'XML'
<?xml version="1.0" encoding="UTF-8"?>
<mime-info xmlns="http://www.freedesktop.org/standards/shared-mime-info">
  <mime-type type="application/x-subnetly">
    <comment>Subnetly</comment>
    <glob pattern="*.subnetly"/>
  </mime-type>
</mime-info>
XML
update-mime-database "$data/mime"
# Quote the executable path for the desktop entry's Exec field.
case "$app" in *'
'*) exit 1;; esac
escaped=$(printf '%s' "$app" | sed 's/[%]/%%/g; s/["$`\\]/\\&/g; s/\\/\\\\/g')
cat > "$data/applications/com.kirin.subnetly.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=Subnetly
Exec="$escaped" %f
Terminal=false
MimeType=application/x-subnetly;
Categories=Utility;
DESKTOP
if command -v update-desktop-database >/dev/null; then
    update-desktop-database "$data/applications"
fi
xdg-mime default com.kirin.subnetly.desktop application/x-subnetly
