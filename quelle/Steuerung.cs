using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace EnergieAutomatik;

/// <summary>Takt: messen, entscheiden, schalten. Kennt Probebetrieb, Eingriff von Hand und den dwm-Wächter.</summary>
public sealed class Steuerung : IDisposable
{
	public Einstellungen E { get; }
	private readonly Messung _m = new();
	private readonly Entscheider _ent;
	private readonly Timer _t = new() { Interval = 1000 };
	private Modus? _gesetzt, _probe;
	private bool _letzterAkku; private double _schonzeit = 5, _dwmSek; private bool _dwmLaeuft;
	private readonly List<DateTime> _dwmVersuche = new();
	private bool _hzWunsch; private double _hzSek; private int _hzZiel, _hzFehler; private string _spielVorn = "";

	private readonly Melder _melder = new();
	public Bilanz Bilanz { get; } = Bilanz.Laden();
	public Akkustand? Akku { get; private set; }
	public Vergleich? Vergleich { get; private set; }
	/// <summary>Beschreibung, Programmname, Kerne.</summary>
	public readonly Queue<(string Text, string Name, double Kerne)> Meldungen = new();

	public Lage? Lage { get; private set; }
	public Modus Ziel { get; private set; }
	public string Grund { get; private set; } = T("startet …");
	public bool VonHand { get; private set; }
	public double DwmKern => _m.DwmKern;
	public bool GrafikProzent => _m.GrafikProzent;
	public bool WattVorhanden => _m.WattVorhanden;
	private DateTime _naechsterVersuch;
	public event Action? Takt;

	public Steuerung(Einstellungen e)
	{
		E = e; _ent = new Entscheider(e); _letzterAkku = Energie.Quelle().Akku;
		Protokoll.Schreibe(T("gestartet, Betrieb: {0}", e.Betrieb.Text()) + (_m.WattVorhanden ? "" : T(", kein Wattzähler für den Chip")));
		VergleichZurueck();
		if (e.Betrieb == Betrieb.Automatik) MerkeOriginal();
		_t.Tick += (_, _) => { try { Schritt(); } catch (Exception x) { Grund = T("Fehler: {0}", x.Message); Protokoll.Schreibe(Grund); } Takt?.Invoke(); };
		_t.Start();
	}

	public void WechsleBetrieb(Betrieb b)
	{
		if (Vergleich != null) BeendeVergleich(T("Vergleich abgebrochen"));
		if (b == E.Betrieb && !VonHand) return;
		if (E.Betrieb == Betrieb.Automatik && b != Betrieb.Automatik) StelleOriginalHer();
		if (b == Betrieb.Aus) StelleBildrateHer();
		E.Betrieb = b; VonHand = false; _gesetzt = null; _probe = null; _ent.Zuruecksetzen();
		if (b == Betrieb.Automatik) MerkeOriginal();
		E.Speichern(); Protokoll.Schreibe(T("Betrieb: {0}", b == Betrieb.Probe ? T("Probebetrieb") : b.Text()));
	}

	private void MerkeOriginal()
	{
		if (E.OriginalNetz != null || E.OriginalAkku != null) return;
		E.OriginalNetz = Energie.Netz(); E.OriginalAkku = Energie.Akku(); E.Speichern();
	}

	public void StelleOriginalHer()
	{
		if (E.OriginalNetz is Guid n && !Energie.SetzeNetz(n)) Protokoll.Schreibe(T("Netz-Modus nicht wiederhergestellt"));
		if (E.OriginalAkku is Guid a && !Energie.SetzeAkku(a)) Protokoll.Schreibe(T("Akku-Modus nicht wiederhergestellt"));
		E.OriginalNetz = E.OriginalAkku = null; E.Speichern();
	}

	private bool IstSparsam(string name) { foreach (Regel r in E.Programme) if (r.Modus == Modus.Sparen && r.Name == name) return true; return false; }

	private void Schritt()
	{
		Lage? l = _m.Miss(IstSparsam);
		if (l == null) { _schonzeit = 5; _dwmSek = 0; return; }
		Lage = l; double sek = _m.Sekunden;
		Akku = l.Akku ? Akkustand.Lies(l.ChipWatt) : null;
		if (Vergleich != null) { SchrittVergleich(l, sek); return; }
		if (!l.Akku) Bilanz.Netz(); else if (Akku is Akkustand a) Bilanz.Nimm(a, Ruhig(l), sek);
		PruefeFresser(l, sek); PruefeDwm(l, sek); PruefeBildrate(l, sek);
		if (E.Betrieb == Betrieb.Aus) { Grund = T("Automatik ist aus"); if (Energie.Jetzt() is Guid g0 && Modi.Von(g0) is Modus m0) Ziel = m0; return; }

		(Modus ziel, string grund) = _ent.Entscheide(l, sek);
		if (l.Akku != _letzterAkku) { _letzterAkku = l.Akku; _schonzeit = 5; _gesetzt = null; Protokoll.Schreibe(l.Akku ? T("Stromquelle: Akku") : T("Stromquelle: Netz")); }
		_schonzeit = Math.Max(0, _schonzeit - sek);

		if (E.Betrieb == Betrieb.Probe)
		{
			Ziel = ziel; Grund = grund;
			if (_probe != ziel) { _probe = ziel; Protokoll.Schreibe(T("Probe: würde schalten auf {0} – {1}", ziel.Text(), Werte(grund, l))); }
			return;
		}
		Guid? jetzt = Energie.Jetzt();
		if (VonHand) { if (jetzt is Guid g && Modi.Von(g) is Modus m) Ziel = m; Grund = T("von Hand gewählt"); return; }
		if (Energie.Quelle().Sparmodus) { Grund = T("Windows-Energiesparmodus ist an, greife nicht ein"); _gesetzt = null; return; }
		if (_gesetzt is Modus alt && _schonzeit <= 0 && jetzt is Guid j && j != Modi.Kennung[(int)alt])
		{
			VonHand = true; Protokoll.Schreibe(T("Modus wurde von Hand geändert, Automatik pausiert")); return;
		}
		Ziel = ziel; Grund = grund;
		if (jetzt != Modi.Kennung[(int)ziel])
		{
			if (DateTime.Now < _naechsterVersuch) return;
			if (Energie.Setze(ziel)) { _schonzeit = Math.Max(_schonzeit, 3); Protokoll.Schreibe($"{ziel.Text()} – {Werte(grund, l)}"); }
			else { _naechsterVersuch = DateTime.Now.AddMinutes(5); Protokoll.Schreibe(T("Umschalten auf {0} fehlgeschlagen, nächster Versuch in 5 Minuten. Der Energieplan muss „Ausbalanciert“ sein.", ziel.Text())); return; }
		}
		_gesetzt = ziel;
	}

	private static string Werte(string grund, Lage l) => T("{0} ({1:N1} Kerne, Grafik {2}{3}, {4})", grund, l.Kerne, l.GrafikText, l.ChipWatt > 0 ? T(", Chip {0:N0} W", l.ChipWatt) : "", l.Akku ? T("Akku") : T("Netz"));

	private bool Ruhig(Lage l) => l.Kerne < E.KerneMittel && !l.Grafik(E) && !l.Spiel;

	private void PruefeFresser(Lage l, double sek)
	{
		if (!E.FresserMelden || E.Betrieb == Betrieb.Aus || !l.Akku) { _melder.Zuruecksetzen(); return; }
		foreach (var (name, kerne) in _melder.Nimm(_m.Je, l.Vordergrund, E.FresserKerne, sek))
		{
			if (name.Length == 0 || name == "energie-automatik" || E.NieMelden.Contains(name) || Melder.Beschreibe(name, E.NieMeldenOrdner) is not string text) continue;
			Protokoll.Schreibe(T("Stromfresser: {0}, im Schnitt {1:N1} Kerne", text, kerne)); Meldungen.Enqueue((text, name, kerne));
		}
	}

	[System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint f);
	private int _vNiedrig, _vNormal; private string _vSchirm = "";

	/// <summary>null = gestartet, sonst der Grund, warum es nicht geht.</summary>
	public string? StarteVergleich()
	{
		if (Vergleich != null) return null;
		if (Lage is not { Akku: true } || Akku == null) return T("Geht nur im Akkubetrieb: Zieh das Netzteil ab und versuch es nach ein paar Sekunden noch einmal.");
		if (Energie.Quelle().Sparmodus) return T("Der Windows-Energiesparmodus ist an und verfälscht den Vergleich.");
		if (Bildrate.Intern() is not string g) return T("Der Notebook-Bildschirm ist aus.");
		if (_dwmLaeuft) return T("Der Fenstermanager wird gerade behoben, gleich noch einmal versuchen.");
		_vSchirm = g; _vNormal = Bildrate.Normal(g); SortedSet<int> raten = Bildrate.Raten(g); _vNiedrig = E.AkkuHz > 0 && raten.Contains(E.AkkuHz) ? E.AkkuHz : Bildrate.Niedrigste(g);
		if (_vNiedrig <= 0 || _vNiedrig >= _vNormal) return T("Der Bildschirm hat keine niedrigere Bildrate.");
		E.VergleichNetz = Energie.Netz(); E.VergleichAkku = Energie.Akku(); E.HzGesenkt = true; E.Speichern();
		SetThreadExecutionState(0x80000000 | 2 | 1); // Bildschirm nicht abdunkeln lassen
		Vergleich = new(); Protokoll.Schreibe(T("Vergleich gestartet")); if (!StelleAbschnitt()) return T("Umschalten fehlgeschlagen."); return null;
	}

	private bool StelleAbschnitt()
	{
		(bool niedrig, Modus m) = Vergleich!.Jetzt;
		if (Energie.Setze(m) && Bildrate.Setze(_vSchirm, niedrig ? _vNiedrig : _vNormal)) return true;
		BeendeVergleich(T("Vergleich abgebrochen: Umschalten fehlgeschlagen")); return false;
	}

	private void SchrittVergleich(Lage l, double sek)
	{
		Vergleich v = Vergleich!; Ziel = v.Jetzt.Modus; Grund = T("Vergleich läuft, noch {0}", Bilanz.Dauer(v.RestSek / 3600));
		if (Akku is not Akkustand a) { BeendeVergleich(T("Vergleich abgebrochen: kein Akkubetrieb")); return; }
		if (!v.Nimm(a.Watt, Ruhig(l), sek)) return;
		if (!v.Fertig) { StelleAbschnitt(); return; }
		E.VergleichErgebnis = new() { Am = DateTime.Now, HzNiedrig = _vNiedrig, HzNormal = _vNormal, VollWh = a.VollWh, Punkte = v.Punkte.ToList() }; E.VergleichText = "";
		BeendeVergleich(T("Vergleich fertig: {0}", E.VergleichErgebnis.Text().Replace("\n", "; ")));
	}

	public void BeendeVergleich(string grund)
	{
		if (Vergleich == null) return;
		Vergleich = null; SetThreadExecutionState(0x80000000); VergleichZurueck(); StelleBildrateHer();
		_hzWunsch = false; _hzZiel = 0; _hzSek = 0; _gesetzt = null; _schonzeit = 5; _melder.Zuruecksetzen(); Protokoll.Schreibe(grund);
	}

	private void VergleichZurueck()
	{
		if (E.VergleichNetz == null && E.VergleichAkku == null) return;
		bool gut = E.VergleichNetz is not Guid n || Energie.SetzeNetz(n); if (E.VergleichAkku is Guid a) gut &= Energie.SetzeAkku(a);
		if (!gut) Protokoll.Schreibe(T("Energiemodus nach dem Vergleich nicht wiederhergestellt"));
		E.VergleichNetz = E.VergleichAkku = null; E.Speichern();
	}

	/// <summary>Schaltet nur, wenn sich der Wunsch ändert und hält (hoch 3 s, runter 15 s); eine Änderung von Hand bleibt dazwischen stehen.</summary>
	private void PruefeBildrate(Lage l, double sek)
	{
		if (E.Betrieb == Betrieb.Aus || _dwmLaeuft) return;
		_spielVorn = Entscheider.SpielVorn(_spielVorn, E, l);
		bool wunsch = Entscheider.WenigerHz(E, l, _spielVorn); int ziel = wunsch ? E.AkkuHz : 0;
		if (wunsch == _hzWunsch && ziel == _hzZiel && wunsch == E.HzGesenkt) { _hzSek = 0; return; }
		if ((_hzSek += sek) < (wunsch ? 15 : 3)) return;
		_hzSek = 0;
		if (!wunsch) { if (StelleBildrateHer()) { _hzWunsch = false; _hzZiel = 0; } return; }
		if (Bildrate.Intern() is not string g) return;
		int normal = Bildrate.Normal(g);
		if (E.AkkuHz >= normal || !Bildrate.Raten(g).Contains(E.AkkuHz)) return;
		E.HzGesenkt = true; E.Speichern();
		if (Bildrate.Setze(g, E.AkkuHz)) { _hzFehler = 0; Protokoll.Schreibe(T("Bildschirm auf {0} Hz (Akku)", E.AkkuHz)); }
		else if (_hzFehler++ < 3) { E.HzGesenkt = false; Protokoll.Schreibe(T("Bildschirm: {0} Hz nicht angenommen", E.AkkuHz)); return; }
		_hzWunsch = true; _hzZiel = ziel;
	}

	/// <summary>Zurück auf die in Windows eingestellte Bildrate, falls die Automatik sie gesenkt hat.</summary>
	public bool StelleBildrateHer()
	{
		if (!E.HzGesenkt) return true;
		if (Bildrate.Intern() is not string g) return false;
		int n = Bildrate.Normal(g); if (n <= 0 || !Bildrate.Setze(g, n)) { Protokoll.Schreibe(T("Bildschirm: normale Bildrate nicht wiederhergestellt")); return false; }
		E.HzGesenkt = false; E.Speichern(); Protokoll.Schreibe(T("Bildschirm wieder auf {0} Hz", n)); return true;
	}

	private void PruefeDwm(Lage l, double sek)
	{
		_dwmSek = _m.DwmKern >= 0.8 ? _dwmSek + sek : 0;
		if (!E.DwmWaechter || E.Betrieb == Betrieb.Aus || _dwmLaeuft || _dwmSek < 60 || l.Spiel) return;
		_dwmSek = 0; _dwmVersuche.RemoveAll(z => z < DateTime.Now.AddHours(-1));
		if (_dwmVersuche.Count >= 3) return;
		_dwmVersuche.Add(DateTime.Now);
		string vorher = T("dwm hängt ({0:N0} % eines Kerns, Chip {1:N0} W)", _m.DwmKern * 100, l.ChipWatt);
		if (E.Betrieb == Betrieb.Probe) { Protokoll.Schreibe(T("Probe: {0}, würde die Bildrate kurz wechseln", vorher)); return; }
		Screen[] s = Screen.AllScreens.OrderByDescending(x => x.Primary).ToArray();
		string geraet = s[(_dwmVersuche.Count - 1) % s.Length].DeviceName;
		_ = BehebeDwm(geraet, vorher);
	}

	public async Task BehebeDwm(string geraet, string vorher)
	{
		_dwmLaeuft = true;
		try
		{
			string r = await Task.Run(() => Bildrate.Wechsle(geraet));
			Protokoll.Schreibe(T("{0}: Bildrate {1}", vorher, r));
			await Task.Delay(8000);
			Protokoll.Schreibe(T("danach: dwm {0:N0} %, Chip {1:N0} W", _m.DwmKern * 100, Lage?.ChipWatt));
		}
		catch (Exception x) { Protokoll.Schreibe(T("dwm-Wächter: {0}", x.Message)); }
		finally { _dwmLaeuft = false; }
	}

	public void Dispose() { Bilanz.Speichern(); _t.Dispose(); _m.Dispose(); }
}
