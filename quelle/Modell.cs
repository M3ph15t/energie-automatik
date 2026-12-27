using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace EnergieAutomatik;

/// <summary>Windows-Energiemodi, aufsteigend nach Leistung.</summary>
public enum Modus { Sparen = 0, Mittel = 1, Leistung = 2 }

public enum Betrieb { Automatik, Probe, Aus }

public static class Modi
{
	public static readonly Guid[] Kennung =
	{
		new("961cc777-2547-4f9d-8174-7d86181b8a7a"), Guid.Empty, new("ded574b5-45a0-4f42-8737-46345c09c238")
	};
	public static readonly string[] Name = { N("Beste Energieeffizienz"), N("Ausbalanciert"), N("Beste Leistung") };
	public static string Text(this Modus m) => TName(Name[(int)m]);
	/// <summary>Kurzname des Betriebs für den Verlauf.</summary>
	public static string Text(this Betrieb b) => b switch { Betrieb.Automatik => T("Automatik"), Betrieb.Probe => T("Probe"), _ => T("Aus") };
	public static Modus? Von(Guid g) { int i = Array.IndexOf(Kennung, g); return i < 0 ? null : (Modus)i; }
}

public sealed class Regel
{
	public string Name { get; set; } = "";
	public Modus Modus { get; set; } = Modus.Leistung;
}

public sealed class Einstellungen
{
	public Betrieb Betrieb { get; set; } = Betrieb.Probe;
	public Modus NetzRuhe { get; set; } = Modus.Sparen;
	public Modus NetzMax { get; set; } = Modus.Leistung;
	public Modus AkkuRuhe { get; set; } = Modus.Sparen;
	public Modus AkkuMax { get; set; } = Modus.Leistung;
	/// <summary>Ausgelastete CPU-Kerne, ab denen hochgeschaltet wird.</summary>
	public double KerneMittel { get; set; } = 1;
	public double KerneLeistung { get; set; } = 4;
	public int GpuWatt { get; set; } = 12;
	/// <summary>Ersatz für GpuWatt, wenn das Gerät keinen passenden Wattzähler hat.</summary>
	public int GpuProzent { get; set; } = 40;
	public int HochSek { get; set; } = 3;
	public int RunterSek { get; set; } = 45;
	public bool SpieleErkennen { get; set; } = true;
	public bool DwmWaechter { get; set; } = true;
	/// <summary>Bildrate des Notebook-Bildschirms im Akkubetrieb, 0 = nicht ändern.</summary>
	public int AkkuHz { get; set; } = 48;
	/// <summary>Die Automatik hat die Bildrate gesenkt und muss sie noch zurückstellen (übersteht einen Absturz).</summary>
	public bool HzGesenkt { get; set; }
	public bool FresserMelden { get; set; } = true;
	/// <summary>Kerne, die ein Hintergrundprogramm im Schnitt belegen muss.</summary>
	public double FresserKerne { get; set; } = 0.3;
	public List<string> NieMelden { get; set; } = new();
	/// <summary>Programme aus diesen Ordnern meldet der Stromfresser-Melder nie.</summary>
	public List<string> NieMeldenOrdner { get; set; } = new();
	/// <summary>Vergleich aus Fassungen vor 1.2 (fertiger deutscher Text).</summary>
	public string VergleichText { get; set; } = "";
	public Messergebnis? VergleichErgebnis { get; set; }
	/// <summary>Energiemodi vor der Vergleichsmessung; nur gesetzt, solange sie läuft (übersteht einen Absturz).</summary>
	public Guid? VergleichNetz { get; set; }
	public Guid? VergleichAkku { get; set; }
	public List<Regel> Programme { get; set; } = new();
	/// <summary>Modi vor dem ersten Eingriff; „Aus“ und „Beenden“ stellen sie wieder her.</summary>
	public Guid? OriginalNetz { get; set; }
	public Guid? OriginalAkku { get; set; }

	/// <summary>auto, de oder en.</summary>
	public string Sprache { get; set; } = "auto";

	public static string Ordner { get; set; } = Path.Combine(AppContext.BaseDirectory, "daten");
	private static string Datei => Path.Combine(Ordner, "einstellungen.json");

	public static Einstellungen Laden() { Einstellungen e = Lies(); Sprachen.Waehle(e.Sprache); return e; }

	private static Einstellungen Lies()
	{
		try { if (File.Exists(Datei)) return JsonSerializer.Deserialize<Einstellungen>(File.ReadAllText(Datei)) ?? new(); }
		catch (Exception e) { Protokoll.Schreibe(T("Einstellungen nicht lesbar, nehme Standard: {0}", e.Message)); }
		return ErsterStart();
	}

	/// <summary>Vorgaben passend zum Gerät: Schwelle nach Zahl der CPU-Threads, Bildrate nach dem eingebauten Bildschirm.</summary>
	private static Einstellungen ErsterStart()
	{
		Einstellungen e = new() { KerneLeistung = Math.Clamp(Environment.ProcessorCount / 8.0, 2, 4), AkkuHz = 0 };
		try { if (Bildrate.Intern() is string g) e.AkkuHz = Bildrate.Niedrigste(g); } catch { }
		e.Speichern(); return e;
	}

	public void Speichern()
	{
		try
		{
			Directory.CreateDirectory(Ordner);
			string neu = Datei + ".neu";
			File.WriteAllText(neu, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
			File.Move(neu, Datei, true);
		}
		catch (Exception e) { Protokoll.Schreibe(T("Einstellungen nicht gespeichert: {0}", e.Message)); }
	}
}

/// <summary>Verlauf im Speicher (für das Fenster) und in daten\verlauf.log.</summary>
public static class Protokoll
{
	public static readonly LinkedList<string> Letzte = new();
	public static event Action? Neu;

	public static void Schreibe(string text)
	{
		DateTime j = DateTime.Now;
		lock (Letzte) { Letzte.AddFirst($"{j:HH:mm:ss}   {text}"); while (Letzte.Count > 60) Letzte.RemoveLast(); }
		try
		{
			Directory.CreateDirectory(Einstellungen.Ordner);
			string d = Path.Combine(Einstellungen.Ordner, "verlauf.log");
			if (File.Exists(d) && new FileInfo(d).Length > 512 * 1024) File.WriteAllLines(d, File.ReadAllLines(d).TakeLast(2000));
			File.AppendAllText(d, $"{j:yyyy-MM-dd HH:mm:ss}  {text}{Environment.NewLine}");
		}
		catch { }
		Neu?.Invoke();
	}
}

/// <summary>Messwerte eines Takts.</summary>
public sealed record Lage(double Kerne, double GpuWatt, double ChipWatt, bool Akku, bool Spiel, IReadOnlySet<string> Laufend, string Vordergrund, bool Vollbild = false, double GpuProzent = -1)
{
	/// <summary>Rechnet die Grafik? Nach Watt, ohne brauchbaren Wattzähler nach Auslastung.</summary>
	public bool Grafik(Einstellungen e, double anteil = 1) => GpuProzent >= 0 ? GpuProzent >= e.GpuProzent * anteil : GpuWatt >= e.GpuWatt * anteil;
	public string GrafikText => GpuProzent >= 0 ? T("{0:N0} %", GpuProzent) : F($"{GpuWatt:N0} W");
}

/// <summary>Reine Entscheidungslogik ohne Windows-Aufrufe, damit sie sich prüfen lässt.</summary>
public sealed class Entscheider
{
	private readonly Einstellungen _e;
	private double _ab1, _ab2, _ruhig;
	private int _stufe;

	public Entscheider(Einstellungen e) => _e = e;
	/// <summary>Randloses Spiel: füllt den Bildschirm und lastet die Grafik aus. Gilt weiter (Menü, Ladebild), solange es vorn bleibt. Videos bleiben unter der Grenze.</summary>
	public static string SpielVorn(string bisher, Einstellungen e, Lage l) =>
		l.Vollbild && l.Grafik(e) ? l.Vordergrund : bisher == l.Vordergrund ? bisher : "";

	/// <summary>Niedrige Bildrate: nur auf Akku, nicht im Spiel und nicht, wenn ein Programm mit „Beste Leistung“ vorn ist.</summary>
	public static bool WenigerHz(Einstellungen e, Lage l, string spielVorn = "") => spielVorn == "" && e.Betrieb != Betrieb.Aus && e.AkkuHz > 0 && l.Akku && !l.Spiel
		&& !e.Programme.Any(r => r.Modus == Modus.Leistung && r.Name == l.Vordergrund);

	public void Zuruecksetzen() { _ab1 = _ab2 = _ruhig = 0; _stufe = 0; }

	public (Modus Modus, string Grund) Entscheide(Lage l, double sek)
	{
		// Last: hoch nach HochSek, runter erst nach RunterSek Ruhe; zum Halten genügen 60 % der Schwelle
		double h1 = _stufe >= 1 ? 0.6 : 1, h2 = _stufe >= 2 ? 0.6 : 1;
		bool gpu = l.Grafik(_e, h2);
		int roh = l.Kerne >= _e.KerneLeistung * h2 || gpu ? 2 : l.Kerne >= _e.KerneMittel * h1 ? 1 : 0;
		_ab1 = roh >= 1 ? _ab1 + sek : 0;
		_ab2 = roh >= 2 ? _ab2 + sek : 0;
		if (_ab2 >= _e.HochSek) _stufe = 2;
		else if (_ab1 >= _e.HochSek && _stufe < 1) _stufe = 1;
		_ruhig = roh < _stufe ? _ruhig + sek : 0;
		if (_ruhig >= _e.RunterSek) { _stufe = roh; _ruhig = 0; }

		Modus ruhe = l.Akku ? _e.AkkuRuhe : _e.NetzRuhe, max = l.Akku ? _e.AkkuMax : _e.NetzMax;
		if (max < ruhe) max = ruhe;
		int ziel = _stufe;
		string grund = _stufe == 0 ? T("Ruhe") : _ruhig > 0 ? T("Last vorbei, warte noch") : gpu ? T("Grafik rechnet") : T("CPU rechnet");

		Regel? sparsam = _e.Programme.FirstOrDefault(r => r.Modus == Modus.Sparen && r.Name == l.Vordergrund);
		if (sparsam != null) { ziel = 0; grund = T("{0} (immer sparsam)", sparsam.Name); }
		if (_e.SpieleErkennen && l.Spiel && sparsam == null) { ziel = 2; grund = T("Spiel im Vollbild"); }
		Regel? regel = _e.Programme.Where(r => r.Modus != Modus.Sparen && l.Laufend.Contains(r.Name)).OrderByDescending(r => r.Modus).FirstOrDefault();
		if (regel != null && (int)regel.Modus >= ziel) { ziel = (int)regel.Modus; grund = T("{0} läuft", regel.Name); }

		return ((Modus)Math.Clamp(ziel, (int)ruhe, (int)max), grund);
	}
}
