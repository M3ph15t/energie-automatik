using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace EnergieAutomatik;

/// <summary>Verbrauch des ganzen Notebooks, wie ihn der Akku meldet. Nur ohne Netzteil verfügbar.</summary>
public readonly record struct Akkustand(double Watt, double RestWh, double VollWh)
{
	[StructLayout(LayoutKind.Sequential)]
	private struct SBS { public byte Ac, Da, Laedt, Entlaedt, S1, S2, S3, Tag; public uint Voll, Rest; public int Rate; public uint Zeit, A1, A2; }
	[DllImport("powrprof.dll")] private static extern int CallNtPowerInformation(int art, nint ein, uint n, out SBS aus, uint m);

	/// <summary>null am Netz oder solange der Akku noch keinen Wert meldet.</summary>
	public static Akkustand? Lies(double chipWatt)
	{
		if (CallNtPowerInformation(5, 0, 0, out SBS s, (uint)Marshal.SizeOf<SBS>()) != 0 || s.Da == 0 || s.Voll == 0) return null;
		if (Energie.AlsAkku) return new(chipWatt + 5, s.Rest / 1000.0, s.Voll / 1000.0); // Test: erfundener Aufschlag statt echter Akkumessung
		if (s.Entlaedt == 0 || s.Rate >= 0 || s.Rate == int.MinValue) return null;
		return new(-s.Rate / 1000.0, s.Rest / 1000.0, s.Voll / 1000.0);
	}
}

/// <summary>Durchschnittsverbrauch in Ruhe und unter Last über die letzten Stunden im Akkubetrieb (daten\bilanz.json).</summary>
public sealed class Bilanz
{
	public double RuheSek { get; set; }
	public double RuheWs { get; set; }
	public double LastSek { get; set; }
	public double LastWs { get; set; }
	public double VollWh { get; set; }

	private static string Datei => Path.Combine(Einstellungen.Ordner, "bilanz.json");
	private double _seit, _glatt;
	/// <summary>Geglättet über etwa eine Minute, 0 = noch kein Wert.</summary>
	public double Jetzt => _glatt;

	public static Bilanz Laden() { try { if (File.Exists(Datei)) return JsonSerializer.Deserialize<Bilanz>(File.ReadAllText(Datei)) ?? new(); } catch { } return new(); }
	public void Speichern()
	{
		_seit = 0;
		try { Directory.CreateDirectory(Einstellungen.Ordner); File.WriteAllText(Datei + ".neu", JsonSerializer.Serialize(this)); File.Move(Datei + ".neu", Datei, true); } catch { }
	}
	public void Netz() { if (_glatt > 0) Speichern(); _glatt = 0; }

	public void Nimm(Akkustand a, bool ruhe, double sek)
	{
		_glatt = _glatt <= 0 ? a.Watt : _glatt + (a.Watt - _glatt) * Math.Min(1, sek / 60); VollWh = a.VollWh;
		if (ruhe) { RuheSek += sek; RuheWs += a.Watt * sek; if (RuheSek > 36000) { RuheSek /= 2; RuheWs /= 2; } }
		else { LastSek += sek; LastWs += a.Watt * sek; if (LastSek > 36000) { LastSek /= 2; LastWs /= 2; } }
		if ((_seit += sek) >= 300) Speichern();
	}

	public static string Dauer(double stunden) { int m = (int)Math.Round(Math.Clamp(stunden, 0, 99) * 60); return m < 60 ? T("{0} Min.", m) : T("{0} Std. {1} Min.", m / 60, m % 60); }
	public string Schnitt(bool ruhe)
	{
		double s = ruhe ? RuheSek : LastSek, w = ruhe ? RuheWs : LastWs; if (s < 120 || w <= 0) return T("noch zu wenig Messzeit");
		return T("{0:N1} W, voller Akku reicht {1}", w / s, Dauer(VollWh / (w / s)));
	}
}

/// <summary>
/// Vergleich auf Akku: Bildrate niedrig/normal × Effizienz/Beste Leistung, drei Runden, jede zweite rückwärts, damit sich langsame Drift aufhebt.
/// Zusammen 9 Minuten, damit übliche Bildschirmschoner-Zeiten ab 10 Minuten nicht dazwischenkommen.
/// </summary>
public sealed class Vergleich
{
	public const int Runden = 3;
	private static readonly (bool Niedrig, Modus Modus)[] Folge = { (true, Modus.Sparen), (false, Modus.Sparen), (false, Modus.Leistung), (true, Modus.Leistung) };
	public static double AbschnittSek = 45, EinschwingSek = 20;

	public sealed record Punkt(int Runde, bool Niedrig, Modus Modus, double Watt);
	private readonly List<Punkt> _punkte = new(); private readonly List<double> _werte = new();
	private double _zeit;
	public int Nr { get; private set; }
	public bool Fertig => Nr >= Runden * 4;
	public (bool Niedrig, Modus Modus) Jetzt => Folge[Nr / 4 % 2 == 0 ? Nr % 4 : 3 - Nr % 4];
	public double RestSek => (Runden * 4 - Nr) * AbschnittSek - _zeit;
	public IReadOnlyList<Punkt> Punkte => _punkte;

	/// <summary>true, wenn der nächste Abschnitt beginnt. Unruhige Sekunden (Hintergrundlast) zählen nicht mit.</summary>
	public bool Nimm(double watt, bool ruhig, double sek)
	{
		_zeit += sek; if (_zeit > EinschwingSek && ruhig) _werte.Add(watt);
		if (_zeit < AbschnittSek) return false;
		if (_werte.Count >= Math.Max(1, (AbschnittSek - EinschwingSek) / 4)) { _werte.Sort(); _punkte.Add(new(Nr / 4, Jetzt.Niedrig, Jetzt.Modus, _werte[_werte.Count / 2])); }
		_werte.Clear(); _zeit = 0; Nr++; return true;
	}

	public static string Auswerten(IReadOnlyList<Punkt> p, int hzNiedrig, int hzNormal, double vollWh)
	{
		List<double> hz = new(), modus = new();
		foreach (var r in p.GroupBy(x => x.Runde).Where(g => g.Count() == 4))
		{
			hz.Add(r.Where(x => !x.Niedrig).Average(x => x.Watt) - r.Where(x => x.Niedrig).Average(x => x.Watt));
			modus.Add(r.Where(x => x.Modus == Modus.Leistung).Average(x => x.Watt) - r.Where(x => x.Modus == Modus.Sparen).Average(x => x.Watt));
		}
		if (hz.Count < 2) return T("Zu unruhig zum Vergleichen: Im Hintergrund lief zu viel.");
		double grund = p.Average(x => x.Watt);
		string Satz(string was, List<double> d)
		{
			double m = d.Average();
			// nur melden, wenn die Runden sich einig sind: gleiche Richtung und Streuung kleiner als der Unterschied
			if (Math.Abs(m) < 0.2 || d.Any(x => Math.Sign(x) != Math.Sign(m)) || d.Max() - d.Min() > Math.Abs(m)) return T("{0}: {1} ({2:N1} bis {3:N1} W)", was, T("kein klarer Unterschied"), d.Min(), d.Max());
			double plus = vollWh / (grund - Math.Abs(m) / 2) - vollWh / (grund + Math.Abs(m) / 2);
			return T("{0}: {1} {2:N1} W, voller Akku in Ruhe {3}{4}", was, m > 0 ? T("spart") : T("kostet"), Math.Abs(m), m > 0 ? "+" : "−", Bilanz.Dauer(plus));
		}
		return Satz(T("{0} statt {1} Hz", hzNiedrig, hzNormal), hz) + "\n" + Satz(T("Effizienz statt Beste Leistung"), modus);
	}
}

/// <summary>Ergebnis der letzten Vergleichsmessung als Zahlen; der Text entsteht erst beim Anzeigen in der gewählten Sprache.</summary>
public sealed class Messergebnis
{
	public DateTime Am { get; set; }
	public int HzNiedrig { get; set; }
	public int HzNormal { get; set; }
	public double VollWh { get; set; }
	public List<Vergleich.Punkt> Punkte { get; set; } = new();
	public string Text() => Vergleich.Auswerten(Punkte, HzNiedrig, HzNormal, VollWh);
}
