"""Fenster der Energie-Automatik. Farben und Schrift kommen von Plasma."""
import os

from PySide6.QtCore import Qt, QTimer
from PySide6.QtWidgets import (QButtonGroup, QCheckBox, QComboBox, QFileDialog, QFrame, QGridLayout, QHBoxLayout, QInputDialog,
                               QLabel, QPushButton, QScrollArea, QSlider, QVBoxLayout, QWidget)

import modell
from messung import Bildrate, akkustand
from modell import LEISTUNG, NAME, dauer, zahl

TEXT = {"Automatik": "Schaltet das Energieprofil selbst um. Änderst du es von Hand, pausiert die Automatik bis zum nächsten Wechsel zwischen Netz und Akku.",
        "Probe": "Lässt das Energieprofil in Ruhe und schreibt unten nur mit, was passieren würde. Die Bildrate im Akkubetrieb gilt trotzdem.",
        "Aus": "Es wird nichts umgeschaltet und nichts mitgeschrieben. Das vorherige Energieprofil gilt wieder."}


def leere(layout):
    while layout.count():
        w = layout.takeAt(0).widget()
        if w:
            w.deleteLater()


class Fenster(QWidget):
    def __init__(self, s, symbol, zu):
        super().__init__()
        self.s, self.e, self._zu, self._hinweis = s, s.e, zu, ""
        self.setWindowTitle("Energie-Automatik")
        self.setWindowIcon(symbol)
        self.setAttribute(Qt.WidgetAttribute.WA_DeleteOnClose)
        self.setMinimumSize(520, 420)
        self.resize(580, 800)
        self._spaeter = QTimer(self, singleShot=True, interval=400, timeout=self.e.speichern)
        rolle, innen, aussen = QScrollArea(widgetResizable=True), QWidget(), QVBoxLayout(self)
        rolle.setFrameShape(QFrame.Shape.NoFrame)
        rolle.setWidget(innen)
        aussen.setContentsMargins(0, 0, 0, 0)
        aussen.addWidget(rolle)
        self.v = QVBoxLayout(innen)
        self.v.setContentsMargins(22, 16, 22, 22)

        # Betrieb
        z, g = QHBoxLayout(), QButtonGroup(self)
        self.betrieb = {}
        for b, t in (("Automatik", "Automatik"), ("Probe", "Probebetrieb"), ("Aus", "Aus")):
            k = QPushButton(t, checkable=True)
            k.clicked.connect(lambda _=0, b=b: self.s.wechsle_betrieb(b))
            g.addButton(k)
            z.addWidget(k)
            self.betrieb[b] = k
        self.v.addLayout(z)
        self.btext = self._grau("")
        self.v.addWidget(self.btext)

        k = self._kasten("Jetzt")
        self.modus = QLabel()
        f = self.modus.font()
        f.setPointSizeF(f.pointSizeF() * 1.4)
        f.setBold(True)
        self.modus.setFont(f)
        self.grund = self._grau("")
        k.addWidget(self.modus)
        k.addWidget(self.grund)
        gr = QGridLayout()
        self.werte = {}
        for i, n in enumerate(("Chip", "Grafik", "CPU", "Strom")):
            gr.addWidget(self._grau(n), 0, i)
            self.werte[n] = QLabel("–")
            gr.addWidget(self.werte[n], 1, i)
        k.addLayout(gr)
        self.weiter = QPushButton("Automatik fortsetzen")
        self.weiter.clicked.connect(lambda: self.s.wechsle_betrieb("Automatik"))
        k.addWidget(self.weiter)

        k = self._kasten("Akku-Bilanz")
        gr = QGridLayout()
        self.bilanz = []
        for i, n in enumerate(("Gerade", "Sonst in Ruhe", "Sonst mit Last")):
            gr.addWidget(QLabel(n), i, 0)
            self.bilanz.append(QLabel())
            gr.addWidget(self.bilanz[i], i, 1)
        gr.setColumnStretch(1, 1)
        k.addLayout(gr)
        self.vtext = self._grau("")
        self.vknopf = QPushButton()
        self.vknopf.clicked.connect(self._vergleich)
        k.addWidget(self.vtext)
        k.addWidget(self.vknopf)

        k = self._kasten("Programme")
        k.addWidget(self._grau("Diese Programme schalten sofort um, solange sie laufen. Alles andere erkennt die Automatik an der Last. "
                               "„Immer sparsam“ gilt, solange das Programm im Vordergrund ist."))
        self.liste = QGridLayout()
        k.addLayout(self.liste)
        neu = QPushButton("Laufendes hinzufügen …")
        neu.clicked.connect(self._laufendes)
        k.addWidget(neu)

        k = self._kasten("Netz und Akku")
        gr = QGridLayout()
        gr.addWidget(self._grau("In Ruhe"), 0, 1)
        gr.addWidget(self._grau("Unter Last höchstens"), 0, 2)
        for i, (n, a, b) in enumerate((("Netz", "netz_ruhe", "netz_max"), ("Akku", "akku_ruhe", "akku_max")), 1):
            gr.addWidget(QLabel(n), i, 0)
            gr.addWidget(self._auswahl(a), i, 1)
            gr.addWidget(self._auswahl(b), i, 2)
        gr.addWidget(QLabel("Bildrate im Akkubetrieb"), 3, 0, 1, 2)
        self.hz = QComboBox()
        self.hz.setToolTip("Nur der Notebook-Bildschirm. Am Netz und bei Spielen, die den Bildschirm füllen, gilt wieder die normale Bildrate.")
        schirm = Bildrate.intern()
        oben = max(self.e.hz_normal, schirm["hz"]) if schirm else 0
        raten = [0] + sorted({round(h) for h in schirm["raten"] if h < oben - 1} if schirm else set())
        if self.e.akku_hz not in raten:
            raten.append(self.e.akku_hz)
        for h in raten:
            self.hz.addItem("Nicht ändern" if h == 0 else f"{h} Hz", h)
        self.hz.setCurrentIndex(raten.index(self.e.akku_hz))
        self.hz.activated.connect(lambda _: self._hz_neu())
        gr.addWidget(self.hz, 3, 2)
        k.addLayout(gr)

        k = self._kasten("Ab wann umschalten")
        kerne = lambda w: f"{zahl(w)} Kerne"
        sek = lambda w: f"{w:.0f} s"
        self._regler(k, "Netz: Ausbalanciert ab", "kerne_mittel", 0.5, 8, 0.1, kerne)
        self._regler(k, "Beste Leistung ab", "kerne_leistung", 0.5, (os.cpu_count() or 8) / 2, 0.1, kerne)
        if s.m.hat_watt:
            self._regler(k, "Beste Leistung ab Grafik", "gpu_watt", 5, 40, 1, lambda w: f"{w:.0f} W")
        else:
            self._regler(k, "Beste Leistung ab Grafik", "gpu_prozent", 10, 95, 1, lambda w: f"{w:.0f} %")
        self._regler(k, "Hochschalten nach", "hoch_sek", 1, 15, 1, sek)
        self._regler(k, "Netz: zurück nach Ruhe", "runter_sek", 5, 180, 1, sek)
        self._regler(k, "Akku: hoch ab", "akku_kerne_mittel", 0.5, 8, 0.1, kerne)
        self._regler(k, "Akku: zurück nach Ruhe", "akku_runter_sek", 5, 180, 1, sek)

        k = self._kasten("Extras")
        self._schalter(k, "Spiele im Vollbild sofort auf volle Leistung", "spiele_erkennen", "")
        self._schalter(k, "Stromfresser im Akkubetrieb melden", "fresser_melden",
                       "Meldet Programme, die fünf Minuten lang im Hintergrund rechnen. Beendet wird nichts.")
        self._regler(k, "Melden ab Dauerlast", "fresser_kerne", 0.1, 2, 0.1, kerne)
        self.nie = QGridLayout()
        k.addLayout(self.nie)
        b = QPushButton("Ordner vom Melden ausnehmen …")
        b.clicked.connect(self._ordner)
        k.addWidget(b)

        k = self._kasten("Verlauf")
        self.verlauf = self._grau("")
        k.addWidget(self.verlauf)
        self.v.addStretch()

        self.zeige_liste()
        self.zeige_nie()
        self.zeige()
        self._verlauf()
        s.takt.connect(self.zeige)
        s.p.neu = self._verlauf

    def closeEvent(self, ev):
        self.s.takt.disconnect(self.zeige)
        self.s.p.neu = None
        self.e.speichern()
        self._zu()
        ev.accept()

    # ---- Bausteine ----
    def _grau(self, t):
        l = QLabel(t, wordWrap=True)
        l.setForegroundRole(l.foregroundRole().PlaceholderText)
        return l

    def _kasten(self, titel):
        l = QLabel(f"<b>{titel}</b>")
        l.setContentsMargins(0, 12, 0, 2)
        self.v.addWidget(l)
        r = QFrame()
        r.setFrameShape(QFrame.Shape.StyledPanel)
        k = QVBoxLayout(r)
        k.setContentsMargins(14, 10, 14, 10)
        self.v.addWidget(r)
        return k

    def _auswahl(self, feld):
        c = QComboBox()
        c.addItems(NAME)
        c.setCurrentIndex(getattr(self.e, feld))
        c.activated.connect(lambda i: (setattr(self.e, feld, i), self.e.speichern()))
        return c

    def _schalter(self, k, text, feld, tipp):
        c = QCheckBox(text, toolTip=tipp)
        c.setChecked(getattr(self.e, feld))
        c.toggled.connect(lambda an: (setattr(self.e, feld, an), self.e.speichern()))
        k.addWidget(c)

    def _regler(self, k, text, feld, von, bis, stufe, zeige):
        z, t = QHBoxLayout(), QLabel(text)
        t.setFixedWidth(190)
        w, r = QLabel(zeige(getattr(self.e, feld))), QSlider(Qt.Orientation.Horizontal)
        w.setFixedWidth(76)
        w.setAlignment(Qt.AlignmentFlag.AlignRight | Qt.AlignmentFlag.AlignVCenter)
        r.setRange(round(von / stufe), round(bis / stufe))
        r.setValue(round(getattr(self.e, feld) / stufe))

        def neu(i):
            wert = round(i * stufe, 2) if stufe < 1 else i
            setattr(self.e, feld, wert)
            w.setText(zeige(wert))
            self._spaeter.start()
        r.valueChanged.connect(neu)
        for x in (t, r, w):
            z.addWidget(x)
        k.addLayout(z)

    # ---- Aktionen ----
    def _hz_neu(self):
        self.s.bildrate_zurueck()               # die Automatik senkt danach auf den neuen Wert
        self.e.akku_hz = self.hz.currentData()
        self.s._hz_fehlt = False
        self.e.speichern()

    def _vergleich(self):
        if self.s.vergleich:
            self.s.beende_vergleich("Vergleich abgebrochen")
            self._hinweis = ""
        else:
            self._hinweis = self.s.starte_vergleich() or ""
        self.zeige()

    def _laufendes(self):
        uid, namen = os.getuid(), set()
        for p in os.listdir("/proc"):
            try:
                if p.isdigit() and os.stat(f"/proc/{p}").st_uid == uid:
                    os.readlink(f"/proc/{p}/exe")
                    namen.add(open(f"/proc/{p}/comm").read().strip().lower())
            except OSError:
                pass
        n, ok = QInputDialog.getItem(self, "Laufendes Programm hinzufügen", "Programm:", sorted(namen - set(self.e.programme)))
        if ok and n:
            self.e.programme[n] = LEISTUNG
            self.e.speichern()
            self.s.p.schreibe(f"Programm hinzugefügt: {n}")
            self.zeige_liste()

    def _ordner(self):
        o = QFileDialog.getExistingDirectory(self, "Programme aus diesem Ordner nie melden")
        if o and o not in self.e.nie_melden_ordner:
            self.e.nie_melden_ordner.append(o)
            self.e.speichern()
            self.zeige_nie()

    # ---- Anzeige ----
    def zeige_liste(self):
        leere(self.liste)
        if not self.e.programme:
            self.liste.addWidget(QLabel("Noch keine Programme"), 0, 0)
        for i, n in enumerate(sorted(self.e.programme)):
            c, x = QComboBox(), QPushButton("Entfernen")
            c.addItems(["Immer sparsam", NAME[1], NAME[2]])
            c.setCurrentIndex(self.e.programme[n])
            c.activated.connect(lambda m, n=n: (self.e.programme.__setitem__(n, m), self.e.speichern()))
            x.clicked.connect(lambda _=0, n=n: (self.e.programme.pop(n, None), self.e.speichern(), self.zeige_liste()))
            for j, w in enumerate((QLabel(n), c, x)):
                self.liste.addWidget(w, i, j)
        self.liste.setColumnStretch(0, 1)

    def zeige_nie(self):
        leere(self.nie)
        for i, (n, l) in enumerate([(x, self.e.nie_melden) for x in self.e.nie_melden]
                                   + [(x, self.e.nie_melden_ordner) for x in self.e.nie_melden_ordner]):
            x = QPushButton("Wieder melden")
            x.clicked.connect(lambda _=0, n=n, l=l: (l.remove(n), self.e.speichern(), self.zeige_nie()))
            self.nie.addWidget(self._grau(f"Nie melden: {n}"), i, 0)
            self.nie.addWidget(x, i, 1)
        self.nie.setColumnStretch(0, 1)

    def _verlauf(self):
        self.verlauf.setText("\n".join(list(self.s.p.letzte)[:15]))

    def zeige(self):
        s, e, l, b = self.s, self.e, self.s.lage, self.s.bilanz
        self.betrieb[e.betrieb].setChecked(True)
        self.btext.setText(TEXT[e.betrieb])
        name = NAME[s.ziel] if s.ziel is not None else "–"
        self.modus.setText(f"Würde wählen: {name}" if e.betrieb == "Probe" else name)
        self.grund.setText(s.grund)
        self.weiter.setVisible(s.von_hand)
        self.werte["Chip"].setText(f"{zahl(l.chip_watt)} W" if l.chip_watt > 0 else "–")
        self.werte["Grafik"].setText(l.grafik_text)
        self.werte["CPU"].setText(f"{zahl(l.kerne)} Kerne")
        a = s.akku_info or (akkustand() if s.akku else None)
        self.werte["Strom"].setText("Netz" if not s.akku else f"Akku, {a[3]} %" if a else "Akku")
        self.bilanz[0].setText(f"{zahl(b.jetzt)} W, reicht noch {dauer(a[1] / b.jetzt)}" if s.akku and a and b.jetzt > 0
                               else "Akku meldet noch keinen Wert" if s.akku else "nur im Akkubetrieb messbar")
        self.bilanz[1].setText(b.schnitt(True))
        self.bilanz[2].setText(b.schnitt(False))
        if s.vergleich:
            t = f"Messung läuft, noch {dauer(s.vergleich.rest_sek / 3600)}. Lass das Notebook so lange liegen, der Bildschirm flackert zwischendurch kurz."
        elif self._hinweis:
            t = self._hinweis
        elif e.vergleich:
            t = f"Gemessen am {e.vergleich['am']}\n{modell.auswerten(e.vergleich)}"
        else:
            t = "Der Vergleich misst neun Minuten lang, was die niedrige Bildrate und der Effizienzmodus wirklich sparen."
        self.vtext.setText(t)
        self.vknopf.setText("Abbrechen" if s.vergleich else "Vergleich messen")
