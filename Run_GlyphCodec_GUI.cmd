@echo off
setlocal
dotnet run --project "%~dp0GlyphCodec.Gui\GlyphCodec.Gui.csproj" -c Release
if errorlevel 1 pause
