# DiskAudit

**A fast, strictly read-only disk space analyzer for Windows.** See what eats your SSD/HDD, get clear *safe / check / don't touch* recommendations, and clean up by hand. DiskAudit never deletes, moves or modifies anything.

[![CI](https://github.com/Monsier21/DiskAudit/actions/workflows/ci.yml/badge.svg)](https://github.com/Monsier21/DiskAudit/actions/workflows/ci.yml)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-0078D4)
![License](https://img.shields.io/badge/license-MIT-green)

<!-- Add screenshots to docs/screenshots/ and uncomment:
![Treemap](docs/screenshots/treemap.png)
![Recommendations](docs/screenshots/recommendations.png)
-->

## Features

- **Fast scan.** On NTFS the Master File Table is read directly (like WizTree/Everything), so a 1 TB disk takes seconds. Needs administrator rights and only reads. Without them, or on exFAT/FAT32/network drives, a multithreaded folder walk is used.
- **Clear picture.** Folder tree with sizes and percentages, treemap (squarified) coloured by file type, top 300 largest files, breakdown by category and extension.
- **Recommendations, advice only.** Rules grouped as *safe / check / don't touch*: Temp, Windows Update downloads, browser and GPU shader caches, crash dumps, Recycle Bin, `Windows.old`, `hiberfil.sys`, npm/pip/NuGet/Gradle/Cargo caches, `node_modules`, Steam shader cache, WSL/Docker/VM disks, old installers in Downloads, big files untouched for a year. Each item shows the size, why it can go, and how to remove it manually.
- **Duplicate finder.** Group by size, then partial hash, then full SHA-256.
- **Reports.** Export to HTML or CSV (Excel-friendly).
- **No installation, no telemetry, no network access.**

## Read-only guarantee

| Where | What happens |
|---|---|
| MFT scan | Volume opened with `GENERIC_READ` only |
| Duplicate search | Files opened with `FileAccess.Read` |
| UI | Only "Open in Explorer" and "Copy path"; there is no delete button |
| Disk writes | Only the report you save via the dialog, and `%TEMP%\DiskAudit-crash.log` if the app crashes |
| CI | A build step fails if file-deletion/move APIs appear in the source |

The app asks for administrator rights **only when you click "Fast mode"**, which relaunches it elevated to be allowed to read the raw volume. The default launch is a normal user process.

## Install

Download `DiskAudit-vX.Y.Z-win-x64.zip` from [Releases](../../releases), unzip and run `DiskAudit.exe`. Verify the `.sha256` file if you like.

> The exe is not code-signed, so Windows SmartScreen may show "Windows protected your PC". Click *More info → Run anyway*, or build it yourself (below) if you prefer.

## Build from source

Requirements: Windows 10/11 and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`winget install Microsoft.DotNet.SDK.8`).

```
git clone https://github.com/Monsier21/DiskAudit.git
cd DiskAudit
dotnet test
scripts\build.cmd          :: single-file exe in dist\DiskAudit.exe
```

Run during development: `dotnet run --project src/DiskAudit`.

## Project layout

```
src/DiskAudit/
  Scanning/   MftScanner (NTFS MFT), DirectoryScanner (folder walk)
  Analysis/   Analyzer, Recommendations (rules), Duplicates, FileTypes
  Models/     FsNode, FsTree (tree building and path lookup)
  UI/         TreemapControl, row view-models, formatting, Explorer launcher
  Export/     HTML and CSV reports
tests/DiskAudit.Tests/   xUnit tests
```

## Limitations

- Windows only. The MFT fast path supports NTFS; other file systems use the slower walk.
- Hard links and compressed/sparse files are counted by logical size, so totals can differ slightly from Explorer. `WinSxS` looks bigger than it really is.
- Cloud-only OneDrive placeholders are counted as 0 bytes.
- Reports contain full file paths. Check them before sharing publicly.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Security issues: [SECURITY.md](SECURITY.md). License: [MIT](LICENSE).

---

## По-русски

**DiskAudit** — быстрый анализатор места на дисках для Windows, который **только читает** и ничего не удаляет и не меняет. Показывает, что занимает больше всего места (дерево папок, карта диска, крупные файлы, типы файлов, дубликаты), и даёт рекомендации «безопасно / проверь / не трогай» с объяснением, как удалить вручную. Экспорт в HTML и CSV.

Быстрый режим (кнопка «Быстрый режим (от администратора)») читает таблицу MFT диска NTFS за секунды; права администратора запрашиваются только по этой кнопке. Сборка: установите .NET 8 SDK и запустите `scripts\build.cmd`, готовый файл будет в `dist\DiskAudit.exe`. Интерфейс программы на русском языке.
