# Contributing

Thanks for helping! A few ground rules:

1. **DiskAudit stays read-only.** No code that deletes, moves, renames or writes user files (apart from saving a report the user picked). CI enforces this with a source scan; PRs adding such APIs will be rejected.
2. Build and test before opening a PR: `dotnet build DiskAudit.sln -c Release` and `dotnet test`.
3. New recommendation rules (`src/DiskAudit/Analysis/Recommendations.cs`) must give: a safety level, *why* it is fine to remove, and *how to remove it manually* using official tools where possible. When unsure, choose "check" over "safe".
4. Keep code Nullable-clean and add a unit test for new logic that does not touch the disk (tests build `FsNode` trees in memory).
5. UI strings are currently Russian; English localization is welcome as a separate PR.

Use Issues for bugs and ideas; fill in the template. Do not paste personal file paths into public issues.
