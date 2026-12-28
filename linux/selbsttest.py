#!/usr/bin/env python3
"""Prüft die Entscheidungslogik mit gedachten Messwerten, ohne etwas umzuschalten. Aufruf: python3 selbsttest.py"""
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "gemeinsam"))
import modell
from messung import Bildrate, Messung
from modell import *

fehler = 0


def ok(was, ist, soll=True):
    global fehler
    gut = ist == soll
    fehler += not gut
    print(f"{'ok    ' if gut else 'FEHLER'} {was}" + ("" if gut else f": {ist}, erwartet {soll}"))


def nach(x, l, s):
    m = 0
    for _ in range(s):
        m = x.entscheide(l, 1)[0]
    return m


L = lambda kerne=0.2, gpu=3.0, **k: Lage(kerne, gpu, 8, **k)
E = lambda **k: Einstellungen(netz_ruhe=SPAREN, **k)      # Reihenfolge der Prüfungen wie im Original unter Windows

e = E(); x = Entscheider(e)
ok("Ruhe", nach(x, L(), 10), SPAREN)
ok("CPU-Spitze 2 s zählt nicht", nach(x, L(16), 2), SPAREN)
ok("wieder Ruhe", nach(x, L(), 5), SPAREN)
ok("1,5 Kerne 3 s", nach(x, L(1.5), 3), MITTEL)
ok("0,7 Kerne halten", nach(x, L(0.7), 100), MITTEL)
ok("alle Kerne 3 s", nach(x, L(30), 3), LEISTUNG)
ok("Pause 44 s hält", nach(x, L(), 44), LEISTUNG)
ok("Last setzt Wartezeit zurück", nach(x, L(8), 1), LEISTUNG)
ok("wieder 44 s hält", nach(x, L(), 44), LEISTUNG)
ok("45 s Ruhe", nach(x, L(), 1), SPAREN)
ok("Grafik 20 W 3 s", nach(x, L(gpu=20), 3), LEISTUNG)
x = Entscheider(e)
ok("Spiel sofort", nach(x, L(spiel=True), 1), LEISTUNG)
ok("Spiel zu Ende", nach(x, L(), 1), SPAREN)
x = Entscheider(e)
ok("langer Leerlauf-Takt mit Ausschlag zählt nur 1 s", x.entscheide(L(6), 5, 1.2)[0], SPAREN)
ok("... danach 2 s Last reichen", nach(x, L(6), 2), LEISTUNG)

e = E(programme={"spiel": LEISTUNG, "vlc": SPAREN, "editor": MITTEL})
ok("Programm sofort", nach(Entscheider(e), L(laufend={"spiel"}), 1), LEISTUNG)
x = Entscheider(e)
ok("Programm ausbalanciert", nach(x, L(laufend={"editor"}), 1), MITTEL)
ok("dazu Volllast", nach(x, L(20, laufend={"editor"}), 3), LEISTUNG)
ok("Videoplayer vorn trotz Grafik", nach(Entscheider(e), L(gpu=20, vorn="vlc"), 10), SPAREN)
ok("Grafik 60 % ohne Wattzähler", nach(Entscheider(E()), L(gpu_prozent=60), 3), LEISTUNG)
ok("Grafik 20 % ohne Wattzähler", nach(Entscheider(E()), L(gpu=30, gpu_prozent=20), 3), SPAREN)

# Vorgaben für Linux
s = Einstellungen()
ok("Vorgabe Netz in Ruhe: Beste Leistung wie PowerDevil", nach(Entscheider(s), L(), 5), LEISTUNG)
ok("Vorgabe Netz mit Last: Beste Leistung", nach(Entscheider(s), L(8), 3), LEISTUNG)
ok("Vorgabe Akku in Ruhe: Effizienz", nach(Entscheider(s), L(akku=True), 5), SPAREN)
x = Entscheider(s)
ok("Akku: 1,5 Kerne bleiben sparsam", nach(x, L(1.5, akku=True), 60), SPAREN)
ok("Akku: Lastspitze wird angehoben, höchstens Ausbalanciert", nach(x, L(20, akku=True), 3), MITTEL)
ok("Akku: nach 14 s Ruhe noch oben", nach(x, L(akku=True), 14), MITTEL)
ok("Akku: nach 15 s wieder sparsam", nach(x, L(akku=True), 1), SPAREN)

hz = lambda was, l, soll, spiel="", e=E(programme={"spiel": LEISTUNG}): ok("Bildrate niedrig, " + was, weniger_hz(e, l, spiel), soll)
hz("am Netz", L(), False)
hz("auf Akku", L(akku=True), True)
hz("auf Akku unter Last", L(30, 20, akku=True), True)
hz("Vollbildspiel auf Akku", L(akku=True, spiel=True), False)
hz("Programm mit Beste Leistung vorn", L(akku=True, vorn="spiel"), False)
v = spiel_vorn("", e, L(gpu=20, akku=True, vorn="gta", vollbild=True)); hz("randloses Spiel", L(akku=True, vorn="gta"), False, v)
v = spiel_vorn(v, e, L(akku=True, vorn="gta")); hz("randloses Spiel im Menü", L(akku=True, vorn="gta"), False, v)
v = spiel_vorn(v, e, L(akku=True, vorn="dolphin")); hz("Spiel verlassen", L(akku=True, vorn="dolphin"), True, v)
v = spiel_vorn("", e, L(gpu=4, akku=True, vorn="brave", vollbild=True)); hz("Video im Vollbild", L(akku=True, vorn="brave"), True, v)
hz("abgeschaltet", L(akku=True), False, e=E(akku_hz=0))
hz("Betrieb Aus", L(akku=True), False, e=E(betrieb="Aus"))
ok("48 Hz vorhanden", Bildrate.finde({120.0: 1, 60.0: 2, 48.0: 3}, 48, 120), 48.0)
ok("48 Hz fehlt, nimm 60", Bildrate.finde({120.0: 1, 59.99: 2}, 48, 120), 59.99)
ok("nichts Niedrigeres", Bildrate.finde({120.0: 1}, 48, 120), None)
ok("nie unter den Wunsch", Bildrate.finde({120.0: 1, 24.0: 2}, 48, 120), None)
ok("Proton-Fenster ist Spiel", ist_spiel("steam_app_1091500", True) and not ist_spiel("steam_app_1", False) and not ist_spiel("brave-browser", True))


def meld(me, k, vorn, minuten):
    return sum(len(me.nimm({"x": k}, vorn, 0.3)) for _ in range(minuten))


me = Melder()
ok("Melder: 4 Minuten reichen nicht", meld(me, 0.5, {"a"}, 4), 0)
ok("Melder: nach 5 Minuten eine Meldung", meld(me, 0.5, {"a"}, 1), 1)
ok("Melder: derselbe Vorfall nicht noch einmal", meld(me, 0.5, {"a"}, 120), 0)
meld(me, 0, {"a"}, 1)
ok("Melder: neuer Vorfall nach über einer Stunde", meld(me, 0.5, {"a"}, 10), 1)
meld(me, 0, {"a"}, 1)
ok("Melder: neuer Vorfall innerhalb der Stunde nicht", meld(me, 0.5, {"a"}, 10), 0)
ok("Melder: wenig Last nie", meld(Melder(), 0.2, {"a"}, 60), 0)
ok("Melder: Vordergrund nie", meld(Melder(), 3, {"x"}, 60), 0)


def verg(watt, ruhig=True):
    v = Vergleich()
    for _ in range(9999):
        if v.fertig:
            break
        v.nimm(watt(v), ruhig, 1)
    return auswerten({"punkte": v.punkte, "hz_niedrig": 48, "hz_normal": 120, "voll_wh": 69})


t = verg(lambda v: 10 + v.nr * 0.05 + (0 if v.jetzt[0] else 2) + (v.jetzt[1] == LEISTUNG))
ok("Vergleich: 2 W und 1 W trotz Drift", "Hz: spart 2,0 W" in t and "Leistung: spart 1,0 W" in t)
ok("Vergleich: gleich", verg(lambda v: 10).count("kein klarer Unterschied"), 2)
t = verg(lambda v: 10 + v.nr * 37 % 11 / 4)
ok("Vergleich: Zufall ist kein Ergebnis", "spart" not in t and "kostet" not in t)
ok("Vergleich: unruhig", verg(lambda v: 10, False), "Zu unruhig zum Vergleichen: Im Hintergrund lief zu viel.")
with tempfile.TemporaryDirectory() as o:
    b = Bilanz(Path(o) / "b.json")
    for _ in range(600):
        b.nimm(10, 69, True, 1)
    ok("Bilanz", b.schnitt(True), "10,0 W, voller Akku reicht 6 Std. 54 Min.")
    ok("Bilanz übersteht Neustart", Bilanz(Path(o) / "b.json").d["ruhe_sek"], 600)
    e = Einstellungen.laden(Path(o) / "e.json"); e.akku_hz = 60; e.speichern()
    ok("Einstellungen laden/speichern", Einstellungen.laden(Path(o) / "e.json").akku_hz, 60)
    (Path(o) / "e.json").write_text("{kaputt")
    ok("defekte Einstellungen: Standard", Einstellungen.laden(Path(o) / "e.json", lambda t: None).akku_hz, 48)

import time
m = Messung(); m.kerne(); m.programme(); time.sleep(1.2)
w = m.kerne()
ok("echte CPU-Messung", w is not None and w[0] >= 0 and 1 < w[1] < 5)
ok("echte Programmliste", len(m.programme()) > 0)
print("ALLES OK" if not fehler else f"{fehler} FEHLER")
sys.exit(bool(fehler))
