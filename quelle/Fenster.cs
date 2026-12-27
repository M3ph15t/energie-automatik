using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;

namespace EnergieAutomatik;

public sealed class Fenster
{
	private const string Xaml = """
		<Window {{Kopf}} Title="Energie-Automatik" Width="560" Height="780" MinWidth="520" MinHeight="420"
				WindowStartupLocation="CenterScreen" Background="{DynamicResource Bg}" Foreground="{DynamicResource Text}">
			<Window.Resources>{{Ressourcen}}
				<Style x:Key="Wahl" TargetType="RadioButton">
					<Setter Property="Foreground" Value="{StaticResource Text}"/><Setter Property="Cursor" Value="Hand"/><Setter Property="FocusVisualStyle" Value="{x:Null}"/>
					<Setter Property="Template"><Setter.Value><ControlTemplate TargetType="RadioButton">
						<Border x:Name="R" Background="Transparent" BorderBrush="Transparent" BorderThickness="1" CornerRadius="7" Height="34"><ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/></Border>
						<ControlTemplate.Triggers>
							<Trigger Property="IsMouseOver" Value="True"><Setter TargetName="R" Property="Background" Value="{StaticResource FlaecheHover}"/></Trigger>
							<Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="R" Property="BorderBrush" Value="{StaticResource Akzent}"/></Trigger>
							<Trigger Property="IsChecked" Value="True"><Setter TargetName="R" Property="Background" Value="{StaticResource Akzent}"/><Setter Property="Foreground" Value="{StaticResource AkzentText}"/></Trigger>
						</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
				</Style>
			</Window.Resources>
			<ScrollViewer VerticalScrollBarVisibility="Auto" Background="{StaticResource Bg}">
			<StackPanel Margin="22,18,22,22">
				<TextBlock Text="Energie-Automatik" FontFamily="Segoe UI Variable Display, Segoe UI" FontSize="21" FontWeight="SemiBold"/>
				<TextBlock Text="Sparsam, solange nichts los ist. Volle Leistung, sobald du sie brauchst." Foreground="{StaticResource Gedaempft}" Margin="0,1,0,12"/>
				<Border Background="{StaticResource Flaeche}" BorderBrush="{StaticResource Rand}" BorderThickness="1" CornerRadius="10" Padding="4">
					<UniformGrid Columns="3">
						<RadioButton x:Name="BAuto" GroupName="B" Style="{StaticResource Wahl}" Content="Automatik"/>
						<RadioButton x:Name="BProbe" GroupName="B" Style="{StaticResource Wahl}" Content="Probebetrieb"/>
						<RadioButton x:Name="BAus" GroupName="B" Style="{StaticResource Wahl}" Content="Aus"/>
					</UniformGrid>
				</Border>
				<TextBlock x:Name="BText" Foreground="{StaticResource Gedaempft}" TextWrapping="Wrap" Margin="4,8,4,0"/>

				<TextBlock Text="JETZT" Style="{StaticResource Abschnitt}"/>
				<Border Style="{StaticResource Kasten}" Padding="16,12"><StackPanel>
					<TextBlock x:Name="Modus" FontSize="18" FontWeight="SemiBold"/>
					<TextBlock x:Name="Grund" Foreground="{StaticResource Gedaempft}" TextWrapping="Wrap" Margin="0,2,0,10"/>
					<UniformGrid Columns="4">
						<StackPanel><TextBlock Text="Chip" Foreground="{StaticResource Gedaempft}" FontSize="12"/><TextBlock x:Name="WChip" FontSize="16"/></StackPanel>
						<StackPanel><TextBlock Text="Grafik" Foreground="{StaticResource Gedaempft}" FontSize="12"/><TextBlock x:Name="WGpu" FontSize="16"/></StackPanel>
						<StackPanel><TextBlock Text="CPU" Foreground="{StaticResource Gedaempft}" FontSize="12"/><TextBlock x:Name="WCpu" FontSize="16"/></StackPanel>
						<StackPanel><TextBlock Text="Strom" Foreground="{StaticResource Gedaempft}" FontSize="12"/><TextBlock x:Name="WQuelle" FontSize="16"/></StackPanel>
					</UniformGrid>
					<Button x:Name="Weiter" Style="{StaticResource KnopfHaupt}" Content="Automatik fortsetzen" Margin="0,12,0,2" Visibility="Collapsed"/>
				</StackPanel></Border>

				<TextBlock Text="AKKU-BILANZ" Style="{StaticResource Abschnitt}"/>
				<Border Style="{StaticResource Kasten}" Padding="16,12"><StackPanel>
					<Grid><Grid.ColumnDefinitions><ColumnDefinition Width="120"/><ColumnDefinition/></Grid.ColumnDefinitions>
						<StackPanel><TextBlock Text="Gerade" Margin="0,2"/><TextBlock Text="Sonst in Ruhe" Margin="0,2"/><TextBlock Text="Sonst mit Last" Margin="0,2"/></StackPanel>
						<StackPanel Grid.Column="1"><TextBlock x:Name="AJetzt" Margin="0,2"/><TextBlock x:Name="ARuhe" Margin="0,2" Foreground="{StaticResource Gedaempft}"/><TextBlock x:Name="ALast" Margin="0,2" Foreground="{StaticResource Gedaempft}"/></StackPanel>
					</Grid>
					<TextBlock x:Name="VText" TextWrapping="Wrap" Foreground="{StaticResource Gedaempft}" Margin="0,10,0,10"/>
					<Button x:Name="VKnopf" Style="{StaticResource Knopf}"/>
				</StackPanel></Border>

				<TextBlock Text="PROGRAMME" Style="{StaticResource Abschnitt}"/>
				<Border Style="{StaticResource Kasten}" Padding="16,10"><StackPanel>
					<TextBlock TextWrapping="Wrap" Foreground="{StaticResource Gedaempft}" Margin="0,2,0,6"
						Text="Diese Programme schalten sofort um, solange sie laufen. Alles andere erkennt die Automatik an der Last. „Immer sparsam“ gilt, solange das Programm im Vordergrund ist."/>
					<StackPanel x:Name="Liste"/>
					<Grid Margin="0,8,0,4"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="8"/><ColumnDefinition/></Grid.ColumnDefinitions>
						<Button x:Name="NeuLaufend" Style="{StaticResource Knopf}" Content="Laufendes hinzufügen"/>
						<Button x:Name="NeuDatei" Grid.Column="2" Style="{StaticResource Knopf}" Content="Programm auswählen …"/>
					</Grid>
				</StackPanel></Border>

				<TextBlock Text="NETZ UND AKKU" Style="{StaticResource Abschnitt}"/>
				<Border Style="{StaticResource Kasten}"><Grid Margin="0,4">
					<Grid.ColumnDefinitions><ColumnDefinition Width="100"/><ColumnDefinition/><ColumnDefinition Width="10"/><ColumnDefinition/></Grid.ColumnDefinitions>
					<Grid.RowDefinitions><RowDefinition Height="24"/><RowDefinition Height="44"/><RowDefinition Height="44"/><RowDefinition Height="44"/></Grid.RowDefinitions>
					<TextBlock Grid.Column="1" Text="In Ruhe" Foreground="{StaticResource Gedaempft}"/><TextBlock Grid.Column="3" Text="Unter Last höchstens" Foreground="{StaticResource Gedaempft}"/>
					<TextBlock Grid.Row="1" Text="Netz" VerticalAlignment="Center"/><ComboBox x:Name="NetzRuhe" Grid.Row="1" Grid.Column="1" Style="{StaticResource Auswahlfeld}"/><ComboBox x:Name="NetzMax" Grid.Row="1" Grid.Column="3" Style="{StaticResource Auswahlfeld}"/>
					<TextBlock Grid.Row="2" Text="Akku" VerticalAlignment="Center"/><ComboBox x:Name="AkkuRuhe" Grid.Row="2" Grid.Column="1" Style="{StaticResource Auswahlfeld}"/><ComboBox x:Name="AkkuMax" Grid.Row="2" Grid.Column="3" Style="{StaticResource Auswahlfeld}"/>
					<TextBlock Grid.Row="3" Grid.ColumnSpan="2" Text="Bildrate im Akkubetrieb" VerticalAlignment="Center"/><ComboBox x:Name="Hz" Grid.Row="3" Grid.Column="3" Style="{StaticResource Auswahlfeld}"
						ToolTip="Nur der Notebook-Bildschirm. Am Netz und bei Spielen, die den Bildschirm füllen, gilt wieder die normale Bildrate."/>
				</Grid></Border>

				<TextBlock Text="AB WANN UMSCHALTEN" Style="{StaticResource Abschnitt}"/>
				<Border Style="{StaticResource Kasten}"><StackPanel x:Name="Regler"/></Border>

				<TextBlock Text="EXTRAS" Style="{StaticResource Abschnitt}"/>
				<Border Style="{StaticResource Kasten}"><StackPanel>
					<CheckBox x:Name="Spiele" Style="{StaticResource Schalter}" Margin="0,8" Content="Spiele im Vollbild sofort auf volle Leistung"/>
					<CheckBox x:Name="Dwm" Style="{StaticResource Schalter}" Margin="0,8" Content="Hängenden Fenstermanager (dwm) beheben"
						ToolTip="Lastet dwm eine Minute lang einen Kern aus, wird die Bildrate kurz gewechselt. Der Bildschirm kann dabei flackern."/>
					<CheckBox x:Name="Fresser" Style="{StaticResource Schalter}" Margin="0,8" Content="Stromfresser im Akkubetrieb melden"
						ToolTip="Meldet Programme, die fünf Minuten lang im Hintergrund rechnen. Beendet wird nichts."/>
					<StackPanel x:Name="FRegler"/><StackPanel x:Name="Nie"/>
					<Button x:Name="NieOrdner" Style="{StaticResource Knopf}" Content="Ordner vom Melden ausnehmen …" Margin="0,6,0,8"/>
					<Grid Margin="0,2,0,6"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="190"/></Grid.ColumnDefinitions>
						<TextBlock Text="Sprache / Language" VerticalAlignment="Center"/><ComboBox x:Name="Sprache" Grid.Column="1" Style="{StaticResource Auswahlfeld}" AutomationProperties.Name="Sprache / Language"/>
					</Grid>
				</StackPanel></Border>

				<TextBlock Text="VERLAUF" Style="{StaticResource Abschnitt}"/>
				<Border Style="{StaticResource Kasten}"><TextBlock x:Name="Verlauf" TextWrapping="Wrap" FontSize="12" LineHeight="19" Foreground="{StaticResource Gedaempft}" Margin="0,4"/></Border>
			</StackPanel></ScrollViewer>
		</Window>
		""";

	private readonly Steuerung _s; private Einstellungen E => _s.E; private readonly Window _f; private bool _laden = true;
	private T X<T>(string n) where T : class => (T)_f.FindName(n);
	public Window Wpf => _f;
	public event Action? Geschlossen;
	/// <summary>Die Sprache wurde gewählt; Menü und Fenster müssen neu aufgebaut werden.</summary>
	public event Action? SpracheNeu;

	public Fenster(Steuerung s)
	{
		_s = s; _f = Design.LadeFenster(Xaml); ElementHost.EnableModelessKeyboardInterop(_f);
		if (_f.Height > SystemParameters.WorkArea.Height - 40) _f.Height = SystemParameters.WorkArea.Height - 40;
		foreach (var (n, b) in new[] { ("BAuto", Betrieb.Automatik), ("BProbe", Betrieb.Probe), ("BAus", Betrieb.Aus) })
			X<RadioButton>(n).Checked += (_, _) => { if (!_laden) { _s.WechsleBetrieb(b); Zeige(); } };
		X<Button>("Weiter").Click += (_, _) => { _s.WechsleBetrieb(Betrieb.Automatik); Zeige(); };
		Auswahl("NetzRuhe", () => E.NetzRuhe, m => E.NetzRuhe = m); Auswahl("NetzMax", () => E.NetzMax, m => E.NetzMax = m);
		Auswahl("AkkuRuhe", () => E.AkkuRuhe, m => E.AkkuRuhe = m); Auswahl("AkkuMax", () => E.AkkuMax, m => E.AkkuMax = m);
		ComboBox hz = X<ComboBox>("Hz"); List<int> raten = new() { 0 };
		if (Bildrate.Intern() is string intern) raten.AddRange(Bildrate.Raten(intern).Where(h => h < Bildrate.Normal(intern)).Reverse());
		if (!raten.Contains(E.AkkuHz)) raten.Add(E.AkkuHz);
		foreach (int h in raten) hz.Items.Add(h == 0 ? T("Nicht ändern") : h + " Hz");
		hz.SelectedIndex = raten.IndexOf(E.AkkuHz); hz.SelectionChanged += (_, _) => { if (_laden || hz.SelectedIndex < 0) return; E.AkkuHz = raten[hz.SelectedIndex]; E.Speichern(); };
		StackPanel r = X<StackPanel>("Regler");
		Slider mittel = null!, voll = null!;
		mittel = Regler(r, T("Ausbalanciert ab CPU-Last"), 5, 80, E.KerneMittel * 10, w => T("{0:N1} Kerne", w / 10), w => { E.KerneMittel = w / 10; if (voll != null && voll.Value < w) voll.Value = w; });
		voll = Regler(r, T("Beste Leistung ab CPU-Last"), 5, Math.Max(40, Environment.ProcessorCount * 5), E.KerneLeistung * 10, w => T("{0:N1} Kerne", w / 10), w => { E.KerneLeistung = w / 10; if (mittel.Value > w) mittel.Value = w; });
		if (_s.GrafikProzent) Regler(r, T("Beste Leistung ab Grafik"), 10, 95, E.GpuProzent, w => T("{0:N0} %", w), w => E.GpuProzent = (int)w);
		else Regler(r, T("Beste Leistung ab Grafik"), 5, 40, E.GpuWatt, w => F($"{w:N0} W"), w => E.GpuWatt = (int)w);
		Regler(r, T("Hochschalten nach"), 1, 15, E.HochSek, w => F($"{w:N0} s"), w => E.HochSek = (int)w);
		Regler(r, T("Zurückschalten nach Ruhe"), 5, 180, E.RunterSek, w => F($"{w:N0} s"), w => E.RunterSek = (int)w);
		Schalter("Spiele", E.SpieleErkennen, w => E.SpieleErkennen = w); Schalter("Dwm", E.DwmWaechter, w => E.DwmWaechter = w); Schalter("Fresser", E.FresserMelden, w => E.FresserMelden = w);
		Regler(X<StackPanel>("FRegler"), T("Melden ab Dauerlast"), 1, 20, E.FresserKerne * 10, w => T("{0:N1} Kerne", w / 10), w => E.FresserKerne = Math.Round(w) / 10); ZeigeNie();
		X<Button>("NieOrdner").Click += (_, _) =>
		{
			Microsoft.Win32.OpenFolderDialog d = new() { Title = T("Programme aus diesem Ordner nie melden") };
			if (d.ShowDialog(_f) == true && !E.NieMeldenOrdner.Contains(d.FolderName, StringComparer.OrdinalIgnoreCase)) { E.NieMeldenOrdner.Add(d.FolderName); E.Speichern(); ZeigeNie(); }
		};
		X<Button>("VKnopf").Click += (_, _) => { if (_s.Vergleich != null) { _s.BeendeVergleich(T("Vergleich abgebrochen")); _vHinweis = ""; } else _vHinweis = _s.StarteVergleich() ?? ""; Zeige(); };
		X<Button>("NeuLaufend").Click += (_, _) => WaehleLaufendes();
		X<Button>("NeuDatei").Click += (_, _) =>
		{
			Microsoft.Win32.OpenFileDialog d = new() { Filter = T("Programme (*.exe)|*.exe"), Title = T("Programm auswählen") };
			if (d.ShowDialog(_f) == true) Hinzu(Path.GetFileNameWithoutExtension(d.FileName));
		};
		ComboBox sp = X<ComboBox>("Sprache"); foreach (string n in Sprachen.Namen) sp.Items.Add(n);
		sp.SelectedIndex = Math.Max(0, Array.IndexOf(Sprachen.Werte, Sprachen.Erzwungen ?? E.Sprache));
		sp.SelectionChanged += (_, _) =>
		{
			if (_laden || sp.SelectedIndex < 0) return;
			Sprachen.Erzwungen = null; E.Sprache = Sprachen.Werte[sp.SelectedIndex]; E.Speichern(); Sprachen.Waehle(E.Sprache);
			_f.Dispatcher.BeginInvoke(() => SpracheNeu?.Invoke()); // erst nach dem Ereignis, das Fenster wird dabei ersetzt
		};
		ZeigeListe(); Zeige(); ZeigeVerlauf(); _laden = false;
		_s.Takt += Zeige; Protokoll.Neu += VerlaufNeu;
		_f.Closed += (_, _) => { _s.Takt -= Zeige; Protokoll.Neu -= VerlaufNeu; Geschlossen?.Invoke(); };
	}

	private string _vHinweis = "";
	public void ZeigeNie()
	{
		StackPanel p = X<StackPanel>("Nie"); p.Children.Clear();
		foreach (var (n, liste) in E.NieMelden.Select(x => (x, E.NieMelden)).Concat(E.NieMeldenOrdner.Select(x => (x, E.NieMeldenOrdner))).OrderBy(x => x.x))
		{
			Grid g = new() { Margin = new Thickness(0, 4, 0, 4) }; g.Children.Add(new TextBlock { Text = T("Nie melden: {0}", n), VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)_f.FindResource("Gedaempft") });
			Button weg = new() { Style = (Style)_f.FindResource("KnopfKlein"), ToolTip = T("Wieder melden"), HorizontalAlignment = HorizontalAlignment.Right };
			System.Windows.Automation.AutomationProperties.SetName(weg, T("{0} wieder melden", n));
			weg.Click += (_, _) => { liste.Remove(n); E.Speichern(); ZeigeNie(); }; g.Children.Add(weg); p.Children.Add(g);
		}
	}

	private void VerlaufNeu() => _f.Dispatcher.BeginInvoke(ZeigeVerlauf);
	private void ZeigeVerlauf() { lock (Protokoll.Letzte) X<TextBlock>("Verlauf").Text = string.Join("\n", Protokoll.Letzte.Take(15)); }

	private void Zeige()
	{
		bool alt = _laden; _laden = true;
		X<RadioButton>(E.Betrieb switch { Betrieb.Automatik => "BAuto", Betrieb.Probe => "BProbe", _ => "BAus" }).IsChecked = true;
		_laden = alt;
		X<TextBlock>("BText").Text = E.Betrieb switch
		{
			Betrieb.Automatik => T("Schaltet den Windows-Energiemodus selbst um. Änderst du ihn von Hand, pausiert die Automatik."),
			Betrieb.Probe => T("Lässt den Energiemodus in Ruhe und schreibt unten nur mit, was passieren würde. Die Bildrate im Akkubetrieb gilt trotzdem."),
			_ => T("Es wird nichts umgeschaltet und nichts mitgeschrieben. Der vorherige Energiemodus gilt wieder.")
		};
		X<TextBlock>("Modus").Text = E.Betrieb == Betrieb.Probe ? T("Würde wählen: {0}", _s.Ziel.Text()) : _s.Ziel.Text();
		X<TextBlock>("Grund").Text = _s.Grund;
		X<Button>("Weiter").Visibility = _s.VonHand ? Visibility.Visible : Visibility.Collapsed;
		Bilanz b = _s.Bilanz; bool misst = _s.Vergleich != null;
		X<TextBlock>("AJetzt").Text = _s.Akku is Akkustand a && b.Jetzt > 0 ? T("{0:N1} W, reicht noch {1}", b.Jetzt, Bilanz.Dauer(a.RestWh / b.Jetzt)) : _s.Lage?.Akku == true ? T("Akku meldet noch keinen Wert") : T("nur im Akkubetrieb messbar");
		X<TextBlock>("ARuhe").Text = b.Schnitt(true); X<TextBlock>("ALast").Text = b.Schnitt(false);
		X<TextBlock>("VText").Text = misst ? T("Messung läuft, noch {0}. Lass das Notebook so lange liegen, der Bildschirm flackert zwischendurch kurz.", Bilanz.Dauer(_s.Vergleich!.RestSek / 3600))
			: _vHinweis.Length > 0 ? _vHinweis : E.VergleichErgebnis is Messergebnis v ? T("Gemessen am {0:dd.MM.yyyy}", v.Am) + "\n" + v.Text() : E.VergleichText.Length > 0 ? E.VergleichText : T("Der Vergleich misst neun Minuten lang, was die niedrige Bildrate und der Effizienzmodus wirklich sparen.");
		X<Button>("VKnopf").Content = misst ? T("Abbrechen") : T("Vergleich messen");
		if (_s.Lage is not Lage l) return;
		X<TextBlock>("WChip").Text = _s.WattVorhanden ? F($"{l.ChipWatt:N1} W") : "–"; X<TextBlock>("WGpu").Text = l.GpuProzent >= 0 ? l.GrafikText : F($"{l.GpuWatt:N1} W"); X<TextBlock>("WCpu").Text = T("{0:N1} Kerne", l.Kerne);
		X<TextBlock>("WQuelle").Text = l.Akku ? T("Akku, {0} %", Energie.Quelle().Prozent) : T("Netz");
	}

	private void Auswahl(string name, Func<Modus> lies, Action<Modus> setze)
	{
		ComboBox c = X<ComboBox>(name); foreach (string m in Modi.Name) c.Items.Add(TName(m));
		c.SelectedIndex = (int)lies(); c.SelectionChanged += (_, _) => { if (_laden || c.SelectedIndex < 0) return; setze((Modus)c.SelectedIndex); E.Speichern(); };
	}

	private void Schalter(string name, bool an, Action<bool> setze)
	{
		CheckBox c = X<CheckBox>(name); c.IsChecked = an; void Neu(object _, RoutedEventArgs __) { setze(c.IsChecked == true); E.Speichern(); } c.Checked += Neu; c.Unchecked += Neu;
	}

	private Slider Regler(Panel ziel, string text, double von, double bis, double wert, Func<double, string> zeige, Action<double> setze)
	{
		Grid g = new() { Margin = new Thickness(0, 7, 0, 7) };
		foreach (GridLength b in new[] { new GridLength(190), new GridLength(1, GridUnitType.Star), new GridLength(80) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = b });
		TextBlock t = new() { Text = text, VerticalAlignment = VerticalAlignment.Center }, w = new() { Style = (Style)_f.FindResource("Wert"), Text = zeige(wert) };
		Slider s = new() { Style = (Style)_f.FindResource("Regler"), Minimum = von, Maximum = bis, Value = wert, LargeChange = (bis - von) / 10 };
		System.Windows.Automation.AutomationProperties.SetName(s, text);
		Grid.SetColumn(s, 1); Grid.SetColumn(w, 2); g.Children.Add(t); g.Children.Add(s); g.Children.Add(w); ziel.Children.Add(g);
		System.Windows.Threading.DispatcherTimer spaeter = new() { Interval = TimeSpan.FromMilliseconds(400) }; spaeter.Tick += (_, _) => { spaeter.Stop(); E.Speichern(); };
		s.ValueChanged += (_, _) => { w.Text = zeige(s.Value); setze(s.Value); spaeter.Stop(); spaeter.Start(); };
		return s;
	}

	public void Hinzu(string name)
	{
		name = name.ToLowerInvariant();
		if (name.Length > 0 && !E.Programme.Any(r => r.Name == name)) { E.Programme.Add(new Regel { Name = name }); E.Speichern(); Protokoll.Schreibe(T("Programm hinzugefügt: {0}", name)); }
		ZeigeListe();
	}

	private void ZeigeListe()
	{
		StackPanel p = X<StackPanel>("Liste"); p.Children.Clear();
		if (E.Programme.Count == 0) p.Children.Add(new TextBlock { Text = T("Noch keine Programme"), Margin = new Thickness(0, 6, 0, 4) });
		foreach (Regel r in E.Programme.OrderBy(x => x.Name))
		{
			Grid g = new() { Margin = new Thickness(0, 4, 0, 4) };
			foreach (GridLength b in new[] { new GridLength(1, GridUnitType.Star), new GridLength(190), new GridLength(32) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = b });
			TextBlock t = new() { Text = r.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = r.Name };
			ComboBox c = new() { Style = (Style)_f.FindResource("Auswahlfeld") }; c.Items.Add(T("Immer sparsam")); c.Items.Add(T("Ausbalanciert")); c.Items.Add(T("Beste Leistung")); c.SelectedIndex = (int)r.Modus;
			c.SelectionChanged += (_, _) => { r.Modus = (Modus)c.SelectedIndex; E.Speichern(); };
			Button weg = new() { Style = (Style)_f.FindResource("KnopfKlein"), ToolTip = T("Entfernen"), HorizontalAlignment = HorizontalAlignment.Right };
			System.Windows.Automation.AutomationProperties.SetName(weg, T("{0} entfernen", r.Name));
			weg.Click += (_, _) => { E.Programme.Remove(r); E.Speichern(); ZeigeListe(); };
			Grid.SetColumn(c, 1); Grid.SetColumn(weg, 2); g.Children.Add(t); g.Children.Add(c); g.Children.Add(weg); p.Children.Add(g);
		}
	}

	private void WaehleLaufendes()
	{
		SortedDictionary<string, string> namen = new();
		foreach (Process q in Process.GetProcesses())
			using (q) try { if (q.MainWindowHandle != 0 && q.MainWindowTitle.Length > 0 && !E.Programme.Any(r => r.Name == q.ProcessName.ToLowerInvariant())) namen[q.ProcessName.ToLowerInvariant()] = q.MainWindowTitle; } catch { }
		Window w = Design.LadeFenster("""
			<Window {{Kopf}} Title="Laufendes Programm hinzufügen" Width="460" SizeToContent="Height" MaxHeight="560" ResizeMode="NoResize" WindowStartupLocation="CenterOwner" Background="{DynamicResource Bg}" Foreground="{DynamicResource Text}">
				<Window.Resources>{{Ressourcen}}</Window.Resources>
				<ScrollViewer VerticalScrollBarVisibility="Auto"><StackPanel x:Name="P" Margin="18"/></ScrollViewer>
			</Window>
			""");
		w.Owner = _f; StackPanel p = (StackPanel)w.FindName("P");
		if (namen.Count == 0) p.Children.Add(new TextBlock { Text = T("Kein weiteres Programm mit Fenster gefunden.") });
		foreach (var (n, titel) in namen)
		{
			StackPanel z = new(); z.Children.Add(new TextBlock { Text = n, FontWeight = FontWeights.SemiBold });
			z.Children.Add(new TextBlock { Text = titel, FontSize = 12, Foreground = (System.Windows.Media.Brush)w.FindResource("Gedaempft"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 380 });
			Button b = new() { Style = (Style)w.FindResource("Knopf"), Height = 52, Margin = new Thickness(0, 0, 0, 8), Content = z };
			b.Click += (_, _) => { Hinzu(n); w.Close(); }; p.Children.Add(b);
		}
		w.ShowDialog();
	}
}
