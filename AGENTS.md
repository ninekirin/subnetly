# Development
Use .NET 10, C# 14, Avalonia, CommunityToolkit.Mvvm and Microsoft.Data.Sqlite. Keep views separate from data logic. Use four spaces and nullable annotations. Localize every visible string in all four languages. Run dotnet test before each focused English Conventional Commit. Never commit databases or generated output.

## Repository workflow
- Keep the desktop project in src/Subnetly and xUnit coverage in tests/Subnetly.Tests. Use synthetic site names and example networks in documentation, demos and tests. Use temporary files for tests. Never populate the user's default workspace.
- Store only meaningful address rows. Keep page work bounded, including /0. Preserve /31 and /32 behavior and group-specific uniqueness.
- Add UI strings to Resources/strings.txt with columns key, en-US, zh-CN, zh-HK, zh-TW separated by pipes. Keep CSV headers and enum values stable on disk. Verify runtime locale changes and English fallback.
- Run dotnet format whitespace, then scripts/build.sh. Use scripts/publish.sh for self-contained builds. Synchronize version changes in the project, About, plist, publish path and README.
- Work on main unless directed otherwise. Commit each verified feature separately. Preserve user edits, avoid global Git changes and never push without authorization.

- Keep only the latest successful artifacts per target. Preserve running app bundles until the next build after exit. Clean temporary build outputs after verification and preserve user databases.
- Excel covers the whole workspace and preserves subnet metadata, ordered fields, and choices. CSV stays scoped to the selected subnet and retains its five original headers. Verify round trips and schema upgrades with temporary databases.
- Keep menu gestures and keyboard handlers in Shortcuts.cs. Reuse the window's NativeMenu instance on macOS. Verify changes with a native window in addition to headless tests.
- Keep device discovery user-initiated under Toolbox. Address views may check registered devices and the gateway on demand without writing reachability to disk. Use synthetic inputs in tests and keep real inventory files out of Git.
- Read pasted ARP data only on explicit request. Match the interface and IP, skip conflicts and masked addresses, and leave existing MACs intact. Keep signing profiles and identities outside Git.
- Keep SQLite user_version independent of the app version. Require confirmation and a backup before in-place migrations. Test cancellation, newer formats, and per-file table preferences.
- Increment minor for features and patch for fixes. Package all six clean targets with scripts/package.sh and keep Release asset names compatible with ReleaseUpdate.
- Preserve the full Excel workbook for round trips. Single and grouped reports export saved addresses with selected columns and no extra parameter sheet.
- Test update replacement and rollback only in isolated temporary directories. Keep user data outside application bundles and preserve unrelated files during updates.
- Keep recent paths in application preferences and refresh both file menus together. Removing a missing entry must leave the filesystem untouched.
- Start STUN tests only on request. Test with synthetic responses or loopback UDP, keeping each RFC on its own socket and checking filtering before contacting alternate addresses.
