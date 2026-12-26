#!/usr/bin/env sh
set -eu
app=$1
identity=${SUBNETLY_MAC_SIGN_IDENTITY:-}
profile=${SUBNETLY_MAC_PROFILE:-}
if [ -z "$identity$profile" ]; then
    codesign --force --deep --sign - "$app"
else
    if [ -z "$identity" ] || [ "$identity" = - ] || [ ! -f "$profile" ]; then
        echo "Set SUBNETLY_MAC_SIGN_IDENTITY and SUBNETLY_MAC_PROFILE together." >&2
        exit 1
    fi
    tmp=$(mktemp -d)
    trap 'rm -rf "$tmp"' EXIT
    security cms -D -i "$profile" > "$tmp/profile.plist"
    entitlement=com.apple.developer.networking.topology-observation
    read_claim() {
        /usr/libexec/PlistBuddy -c "Print :Entitlements:$1" "$tmp/profile.plist"
    }
    team=$(read_claim com.apple.developer.team-identifier)
    identifier=$(read_claim com.apple.application-identifier)
    bundle=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$app/Contents/Info.plist")
    if [ "$(read_claim "$entitlement")" != true ] || [ "$identifier" != "$team.$bundle" ]; then
        echo "Expected a Network Topology Observation profile for $bundle." >&2
        exit 1
    fi
    claims="$tmp/app.plist"
    plutil -create xml1 "$claims"
    /usr/libexec/PlistBuddy -c "Add :com.apple.application-identifier string $identifier" \
        -c "Add :com.apple.developer.team-identifier string $team" \
        -c "Add :$entitlement bool true" "$claims"
    cp "$profile" "$app/Contents/embedded.provisionprofile"
    # Only the application should carry the restricted entitlement.
    codesign --force --deep --sign "$identity" "$app"
    codesign --force --sign "$identity" --entitlements "$claims" "$app"
fi
codesign --verify --deep --strict "$app"
