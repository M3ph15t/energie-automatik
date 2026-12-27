@echo off
rem Baut die Energie-Automatik nach ..\ausgabe (braucht das .NET SDK ab 8).
cd /d "%~dp0"
dotnet publish EnergieAutomatik.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ..\ausgabe --nologo
