@echo off
setlocal
cd /d "%~dp0.."
echo === DiskAudit build === > build.log
where dotnet >> build.log 2>&1
if errorlevel 1 (
  echo .NET SDK not found. Install it with:  winget install Microsoft.DotNet.SDK.8
  echo .NET SDK not found >> build.log
  goto :end
)
dotnet --list-sdks >> build.log 2>&1
echo Building, please wait... (full log: build.log)
dotnet publish "src\DiskAudit\DiskAudit.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "dist" >> build.log 2>&1
if errorlevel 1 (
  echo.
  echo BUILD FAILED. Errors:
  findstr /i /c:"error" build.log
  echo.
  echo Send the file build.log ^(it is next to build.cmd^).
  goto :end
)
echo.
echo OK: %~dp0dist\DiskAudit.exe
:end
echo.
pause
