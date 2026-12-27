# Richtet Energie-Automatik für den angemeldeten Benutzer ein: Programmordner, Autostart, Startmenü.
#
#   powershell -ExecutionPolicy Bypass -File einrichten.ps1                                 # EXE neben dem Skript nehmen, sonst bauen (.NET SDK ab 8)
#   powershell -ExecutionPolicy Bypass -File einrichten.ps1 -Exe .\Energie-Automatik.exe    # diese EXE einrichten
#   powershell -ExecutionPolicy Bypass -File einrichten.ps1 -Entfernen                      # Autostart und Startmenü-Eintrag entfernen
#
# Adminrechte sind nicht nötig. Einstellungen in <Ziel>\daten bleiben beim Aktualisieren erhalten.
param([string]$Exe, [string]$Ziel = (Join-Path $env:LOCALAPPDATA 'Programs\Energie-Automatik'), [switch]$Entfernen)
$ErrorActionPreference = 'Stop'
$zielExe = Join-Path $Ziel 'Energie-Automatik.exe'
$menue = Join-Path ([Environment]::GetFolderPath('Programs')) 'Energie-Automatik.lnk'
$autostart = Join-Path ([Environment]::GetFolderPath('Startup')) 'Energie-Automatik.lnk'

function Beenden {
    if (Test-Path $zielExe) { Start-Process $zielExe '--beenden' -Wait }
    for ($i = 0; $i -lt 20 -and (Get-Process Energie-Automatik -ErrorAction SilentlyContinue | Where-Object Path -eq $zielExe); $i++) { Start-Sleep -Milliseconds 500 }
}
function Verknuepfe($lnk, $argumente) {
    $l = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
    $l.TargetPath = $zielExe; $l.Arguments = $argumente; $l.WorkingDirectory = $Ziel; $l.Description = 'Schaltet den Energiemodus nach Last um'; $l.Save()
}

if ($Entfernen) {
    Beenden
    Remove-Item $menue, $autostart -ErrorAction SilentlyContinue
    "Autostart und Startmenü-Eintrag entfernt. Den Ordner $Ziel (Programm, Einstellungen) kannst du von Hand löschen."
    return
}

if (-not $Exe) {
    $daneben = Join-Path $PSScriptRoot 'Energie-Automatik.exe'
    if (Test-Path $daneben) { $Exe = $daneben }
    else {
        $bau = Join-Path $PSScriptRoot 'ausgabe'
        & dotnet publish (Join-Path $PSScriptRoot 'quelle\EnergieAutomatik.csproj') -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $bau --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Bauen fehlgeschlagen.' }
        $Exe = Join-Path $bau 'Energie-Automatik.exe'
    }
}
$Exe = (Resolve-Path $Exe).Path
Beenden
New-Item -ItemType Directory -Force $Ziel | Out-Null
if ($Exe -ne $zielExe) { Copy-Item $Exe $zielExe -Force }
Verknuepfe $menue '--fenster'
Verknuepfe $autostart ''
Start-Process $zielExe '--fenster'
"Eingerichtet in $Ziel. Das Programm startet im Probebetrieb und sitzt im Infobereich neben der Uhr."
