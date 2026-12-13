@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "PROJECT=%~dp0GlyphCodec.Gui\GlyphCodec.Gui.csproj"
set "OUTPUT=%~dp0publish\GlyphCodecGui"

if not exist "%PROJECT%" (
    echo Project not found: "%PROJECT%"
    goto :failed
)
where dotnet.exe >nul 2>&1
if errorlevel 1 (
    echo The .NET SDK is required to build GlyphCodec.exe.
    goto :failed
)

echo Building GlyphCodec GUI for Windows x64...
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:DebugType=None -p:DebugSymbols=false -o "%OUTPUT%"
if errorlevel 1 goto :failed
if not exist "%OUTPUT%\GlyphCodec.exe" (
    echo Publish completed but GlyphCodec.exe was not found.
    goto :failed
)

echo(
echo Built: "%OUTPUT%\GlyphCodec.exe"
pause
exit /b 0

:failed
echo(
echo GlyphCodec GUI build failed. See the error above.
pause
exit /b 1
