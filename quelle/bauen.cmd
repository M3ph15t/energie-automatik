@echo off
rem Baut die Energie-Automatik nach ..\ausgabe (braucht das .NET SDK ab 8).
rem Builds Energie-Automatik into ..\ausgabe (requires .NET SDK 8 or later).
cd /d "%~dp0"
dotnet publish EnergieAutomatik.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ..\ausgabe --nologo
