# Development
Use .NET 10, C# 14, Avalonia, CommunityToolkit.Mvvm and Microsoft.Data.Sqlite. Keep views separate from data logic. Use four spaces and nullable annotations. Localize every visible string in all four languages. Run dotnet test before each focused English Conventional Commit. Never commit databases or generated output.

## Repository workflow
- Keep the desktop project in src/Subnetly and xUnit coverage in tests/Subnetly.Tests. Use temporary files for tests. Never populate the user's default workspace.
- Store only meaningful address rows. Keep page work bounded, including /0. Preserve /31 and /32 behavior and group-specific uniqueness.
- Add UI strings to Resources/strings.txt with columns key, en-US, zh-CN, zh-HK, zh-TW separated by pipes. Keep CSV headers and enum values stable on disk. Verify runtime locale changes and English fallback.
- Run dotnet format whitespace, then scripts/build.sh. Use scripts/publish.sh for self-contained builds. Synchronize version changes in the project, About, plist, publish path and README.
- Work on main unless directed otherwise. Commit each verified feature separately. Preserve user edits, avoid global Git changes and never push without authorization.

- Keep only the latest successful artifacts per target. Clean temporary build outputs after verification and preserve user databases.
