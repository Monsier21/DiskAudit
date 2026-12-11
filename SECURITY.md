# Security policy

## Design
- Read-only: no deletion, move or modification APIs (enforced in CI).
- No network access, no telemetry, no third-party runtime dependencies.
- Runs as a normal user. Administrator rights are requested via UAC only when the user clicks "Fast mode" (needed to read the raw NTFS volume), and only a drive letter is passed to the elevated instance.
- Files are opened with `FileAccess.Read` and shared read/write/delete so other programs are not blocked.
- Exported HTML is HTML-encoded; reports contain local file paths.
- Crash details are written to `%TEMP%\DiskAudit-crash.log` (stack traces and paths, no other data).

## Reporting a vulnerability
Please use GitHub's **Private vulnerability reporting** (Security tab → Report a vulnerability) rather than a public issue. You can expect an initial reply within about a week.

## Supported versions
Only the latest release.
