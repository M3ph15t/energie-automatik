# Energie-Automatik

[English](README.md) | Deutsch

Schaltet unter Windows 11 den Energiemodus nach Last um: sparsam, solange nichts los ist, volle Leistung,
sobald sie gebraucht wird. Im Akkubetrieb senkt das Programm zusätzlich die Bildrate des Notebook-Bildschirms,
meldet Stromfresser und misst, was die Maßnahmen auf dem eigenen Gerät wirklich sparen. Alles mit Oberfläche
und Symbol im Infobereich, ohne Adminrechte.

![Fenster](docs/fenster.png)

## Schnellstart

1. **.NET Desktop Runtime** ab Version 8 (x64) installieren, falls nicht vorhanden
   ([Download](https://dotnet.microsoft.com/download/dotnet)).
2. ZIP aus den [Releases](../../releases/latest) laden und entpacken.
3. Im entpackten Ordner:
   ```powershell
   powershell -ExecutionPolicy Bypass -File einrichten.ps1
   ```
4. Das Programm startet im **Probebetrieb**: Es lässt den Energiemodus in Ruhe und schreibt nur mit, was es tun
   würde. Passt das, im Fenster auf **Automatik** stellen.

Wer selbst bauen will, braucht das .NET SDK ab 8 und startet `einrichten.ps1` im Repository. Entfernen:
`einrichten.ps1 -Entfernen`.

**Sprache:** Deutsch bei deutscher Windows-Anzeigesprache, sonst Englisch. Umstellen lässt sie sich im Fenster unter
„Sprache / Language“, beim Einrichten mit `-Sprache de` oder `-Sprache en`.

## Was es kann

| | |
|---|---|
| **Energiemodus nach Last** | Ruhe → Beste Energieeffizienz, mittlere Last → Ausbalanciert, viel CPU- oder Grafiklast → Beste Leistung. Hoch nach 3 s, zurück nach 45 s Ruhe. Grenzen für Netz und Akku getrennt wählbar |
| **Programme und Spiele** | Spiele im exklusiven Vollbild schalten sofort hoch, alles andere über die Last. Einzelne Programme lassen sich fest zuordnen, auch „immer sparsam“ |
| **Bildrate im Akkubetrieb** | Nur der eingebaute Bildschirm. Vorgabe ist die kleinste Rate, die Windows für ihn anbietet. Am Netz und in Spielen (auch randlos) gilt die normale Rate |
| **Stromfresser-Melder** | Meldet im Akkubetrieb Programme, die fünf Minuten lang im Hintergrund rechnen. Beendet nichts. Programme und ganze Ordner lassen sich ausnehmen |
| **Akku-Bilanz** | Verbrauch des ganzen Notebooks laut Akku, Restlaufzeit, Durchschnitt in Ruhe und unter Last |
| **Vergleich messen** | Wechselt neun Minuten lang zwischen niedriger und normaler Bildrate und zwischen Effizienz und Beste Leistung und zeigt den Unterschied in Watt |
| **Fenstermanager-Wächter** | Lastet `dwm` eine Minute lang einen Kern aus, löst ein kurzer Wechsel der Bildrate den Hänger |

Wird der Energiemodus von Hand geändert, pausiert die Automatik bis „Automatik fortsetzen“. „Aus“ und „Beenden“
stellen den vorherigen Zustand wieder her. Die Bildrate wird nie dauerhaft gespeichert; nach einem Absturz räumt
der nächste Start auf.

## Auf welchen Geräten

Windows 11, x64. Beim ersten Start richten sich die Vorgaben nach dem Gerät: die CPU-Schwelle nach der Zahl der
Threads, die Bildrate nach dem Bildschirm. Was ein Gerät nicht kann, lässt das Programm weg:

- **Grafiklast:** in Watt, wenn Windows einen Zähler „GPU Power“ anbietet und nur eine Grafikkarte da ist
  (AMD-Notebooks), sonst über die Auslastung in Prozent wie im Task-Manager.
- **Chip-Leistung:** nur Anzeige, über „Socket Power“ (AMD) oder „RAPL_Package0_PKG“ (Intel). Fehlt beides, steht dort ein Strich.
- **Bildrate:** Bietet der Bildschirm nur eine Rate an, bleibt sie unverändert.
- **Energiemodus:** Er wirkt nur mit dem Energieplan „Ausbalanciert“. Kann Windows ihn nicht umschalten, steht das im Verlauf.
- **Akku-Bilanz:** setzt voraus, dass der Akku seine Entladung meldet.

Entwickelt und getestet auf einem AMD-Notebook. **Intel-Geräte und Geräte mit zweiter Grafikkarte sind noch nicht erprobt**,
ebenso Messungen mit echtem Akkubetrieb; geprüft ist der Ablauf dort nur mit vorgetäuschtem Akku.

## Daten

Alles bleibt lokal im Ordner `daten` neben der EXE: `einstellungen.json`, `bilanz.json`, `verlauf.log`. Das Programm
baut keine Netzwerkverbindung auf.

## Prüfen

| Schalter | Zweck |
|---|---|
| `--selbsttest <Datei>` | Entscheidungslogik und eine echte Messung, schaltet nichts um |
| `--bildratentest <Datei>` | schaltet die Bildraten kurz durch (sichtbar) |
| `--als-akku` | täuscht Akkubetrieb vor, Verbrauch erfunden; mit `--schnell` im Zeitraffer |
| `--gpu-prozent` | Grafiklast in Prozent statt Watt |
| `--bild <PNG>` | bildet das Fenster ab |
| `--daten <Ordner>` | eigener Datenordner, zu allen Tests dazugeben |
| `--sprache auto\|de\|en` | Sprache für diesen Start, geht der Einstellung vor |
| `--sprachtest <Quellordner> <Datei>` | findet im Quelltext Texte ohne englische Übersetzung (`quelle\Englisch.cs`) |
| `--beenden` | beendet das laufende Programm sauber |

Lizenz: MIT
