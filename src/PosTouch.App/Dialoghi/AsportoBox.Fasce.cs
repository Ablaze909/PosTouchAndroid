using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Sale;

namespace PosTouch.App.Dialoghi
{
    /// <summary>
    /// AsportoBox — passo 2, ORARIO: proposta in grande (si conferma con un tocco), sotto le fasce dalla corrente in avanti
    /// (ora, barra di riempimento, ordini/massimo) per cambiarla, nota dell'ordine. Le fasce sono in un elenco "virtuale"
    /// (si creano solo le righe a video: veloce anche sui tablet economici); cambiando giorno la scelta passa al giorno
    /// nuovo (stessa ora se c'è). Piena o già iniziata si sceglie con conferma.
    /// </summary>
    public partial class AsportoBox
    {
        /// <summary>Una fascia nell'elenco: la riga a video si ricolora quando cambia la scelta.</summary>
        private sealed class VoceFascia
        {
            public FasciaOraria F;
            public double Quota;
            public event Action Cambiato;
            public void Avvisa() => Cambiato?.Invoke();
        }

        private View _passo2;
        private readonly CollectionView _fasce = new CollectionView { SelectionMode = SelectionMode.None, ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem };
        private List<VoceFascia> _vociFasce = new List<VoceFascia>();
        private readonly Label _grandeOra = new Label { FontSize = 46, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        private readonly Label _grandeInfo = new Label { FontSize = 14, VerticalOptions = LayoutOptions.Center };
        /// <summary>Avviso sulla fascia scelta (quasi piena / piena): si vede subito, senza spostare l'orario.</summary>
        private readonly Label _grandeAvviso = new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Colors.White };
        private readonly Border _grandeAvvisoPill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, Padding = new Thickness(10, 3), HorizontalOptions = LayoutOptions.Start, Margin = new Thickness(0, 4, 0, 0), IsVisible = false };
        private readonly Label _giornoTesto = new Label { FontSize = 14, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center, WidthRequest = 110 };
        private Border _grande;
        private Button _conferma;
        private Entry _nota;
        private Label _errore2;
        private DateTime? _orario;
        private bool _orarioPronto;
        private int _giorno;                    // 0 = oggi (giornata lavorativa), fino a 6 giorni avanti
        private bool _orarioToccato;            // fascia o giorno cambiati a mano
        private DateTime? _pienaConfermata;     // fascia piena già accettata con la domanda
        private DateTime? _passataConfermata;   // fascia già iniziata accettata con la domanda
        private int _caricamento;               // giro di caricamento in corso (i risultati vecchi si scartano)
        private bool _inCaricamento;            // mentre arrivano le fasce del giorno nuovo i tocchi si ignorano

        private DateTime Oggi => FasceAsporto.Giornata(CfgSale, DateTime.Now);
        private int Passo => ConfigAsporto.Intervalli.Contains(Cfg.IntervalloMinuti) ? Cfg.IntervalloMinuti : ConfigAsporto.IntervalloPredefinito;

        private Action _mostraFasce;          // tastiera chiusa dal sistema con la nota ancora a fuoco: fasce di nuovo visibili
        private long _passo2Dal;              // il 2° tocco del doppio tocco sul cliente non deve scegliere una fascia

        private async void MostraPasso2()
        {
            _inPasso2 = true;
            _passo2Dal = Environment.TickCount64;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool primaVolta = _passo2 == null;
            _passo2 ??= CostruisciPasso2();
            long costruzione = sw.ElapsedMilliseconds;
            // tempo fino a schermata disegnata (log ⏱ per trovare la parte lenta sul dispositivo)
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1), () =>
                PosTouch.Core.Diagnostica.LogManager.Info($"⏱ ASPORTO ORARIO a schermo: {sw.ElapsedMilliseconds} ms (costruzione {costruzione}{(primaVolta ? "" : ", già pronta")})"));
            _icona.Text = "\U000F0150";   // orologio
            AggiornaTitolo();
            _errore2.IsVisible = false;
            _passo.Content = _passo2;
            Dissolvenza(_passo);   // passaggio cliente → orario morbido
            Dimensiona(_riquadro, 680, 640);
            if (_orarioPronto)
            {
                // tipo cambiato al passo 1 (ritiro ↔ consegna): testi e colori dell'orario aggiornati
                AggiornaGrande();
                _vociFasce.ForEach(v => v.Avvisa());
                ScorriAllaScelta();
                return;
            }
            _orarioPronto = true;
            if (_d.Orario.HasValue)
            {
                _orario = _d.Orario;
                _giorno = Math.Clamp((int)(FasceAsporto.Giornata(CfgSale, _d.Orario.Value) - Oggi).TotalDays, 0, 6);
                await CaricaGiornoAsync(tieniOrario: true);
            }
            else
            {
                // proposta: prima fascia libera di oggi; finite quelle di stasera, domani
                _giorno = 0;
                await CaricaGiornoAsync(tieniOrario: false);
                if (_orario == null) { _giorno = 1; await CaricaGiornoAsync(tieniOrario: false); }
            }
        }

        private View CostruisciPasso2()
        {
            var t = T;
            _grandeOra.TextColor = Colors.White;
            _grandeInfo.TextColor = Colors.White;
            _giornoTesto.TextColor = t.Testo;

            // orario proposto in grande, con il giorno
            _grandeAvvisoPill.Content = _grandeAvviso;
            var info = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { _grandeOra, _grandeInfo, _grandeAvvisoPill } };
            _grande = new Border
            {
                StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 14 }, Padding = new Thickness(18, 6),
                Content = info
            };
            var giorni = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { Freccia("‹", -1), _giornoTesto, Freccia("›", +1) } };
            var testa = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10 };
            testa.Add(_grande, 0, 0);
            testa.Add(giorni, 1, 0);

            _fasce.ItemTemplate = new DataTemplate(() => new VistaFascia(this));
            var titoloFasce = new Label
            {
                Text = Cfg.MaxOrdiniFascia > 0 ? $"CAMBIA ORARIO · max {Cfg.MaxOrdiniFascia} ordini per fascia" : "CAMBIA ORARIO",
                FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = t.Muto
            };

            _nota = new Entry
            {
                Text = _d.NotaOrdine, Placeholder = "Nota per questo ordine (facoltativa, es. pizze tagliate)", FontSize = 15,
                TextColor = t.Testo, PlaceholderColor = t.Muto, BackgroundColor = Colors.Transparent, MaxLength = 120
            };
            var nota = new Border
            {
                BackgroundColor = t.Campo, Stroke = new SolidColorBrush(t.Bordo), StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 10 }, Padding = new Thickness(10, 0), Content = _nota
            };
            _errore2 = new Label { FontSize = 13, TextColor = Ui.C("#D32F2F"), IsVisible = false };
            _conferma = StileFinestre.TastoPrincipale("CONFERMA", async (s, e) => await ConfermaOrarioAsync(), null, 56);
            _conferma.FontSize = 18;
            var indietro = StileFinestre.TastoSecondario("‹  CLIENTE", async (s, e) => { await Ui.ChiudiTastieraAsync(this); MostraPasso1(); }, 56);

            // l'elenco delle fasce prende lo spazio che resta (schermo piccolo o tastiera aperta: scorre, niente si sovrappone)
            var g = new Grid
            {
                RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) },
                RowSpacing = 10
            };
            g.Add(testa, 0, 0);
            g.Add(titoloFasce, 0, 1);
            g.Add(_fasce, 0, 2);
            g.Add(nota, 0, 3);
            g.Add(_errore2, 0, 4);
            g.Add(StileFinestre.Azioni(indietro, _conferma), 0, 5);
            // scrivendo la nota con la tastiera aperta CONFERMA restava coperto: si nascondono orario e fasce,
            // e Invio conferma
            _nota.ReturnType = ReturnType.Done;
            _nota.Completed += async (s, e) => await ConfermaOrarioAsync();
            _nota.Focused += (s, e) => { testa.IsVisible = titoloFasce.IsVisible = _fasce.IsVisible = false; };
            _mostraFasce = () => { if (!testa.IsVisible) { testa.IsVisible = titoloFasce.IsVisible = _fasce.IsVisible = true; ScorriAllaScelta(); } };
            _nota.Unfocused += (s, e) => { testa.IsVisible = titoloFasce.IsVisible = _fasce.IsVisible = true; ScorriAllaScelta(); };
            return g;
        }

        private Button Freccia(string testo, int passo)
        {
            var b = StileFinestre.TastoSecondario(testo, async (s, e) =>
            {
                int n = Math.Clamp(_giorno + passo, 0, 6);
                if (n == _giorno || _inCaricamento) return;
                _giorno = n;
                _orarioToccato = true;
                await CaricaGiornoAsync(tieniOrario: false);
            }, 44);
            b.WidthRequest = 46; b.FontSize = 22;
            return b;
        }

        private List<FasciaOraria> Fasce(DateTime giorno)
        {
            var da = giorno.AddMinutes(CfgSale.MinutiFineGiornata);
            Dictionary<DateTime, int> conteggi;
            try { conteggi = ContestoCassa.Tavoli.ConteggiFasce(CfgSale, da.AddHours(-1), da.AddDays(1).AddHours(1), _tavoloId); }
            catch (Exception ex) { conteggi = new Dictionary<DateTime, int>(); PosTouch.Core.Diagnostica.LogManager.Error($"Fasce asporto: {ex.Message}"); }
            return FasceAsporto.Genera(CfgSale, giorno, conteggi, DateTime.Now);
        }

        /// <summary>
        /// Fasce del giorno scelto (lettura dal database fuori dallo schermo). Oggi solo dalla fascia in corso in avanti.
        /// Cambiando giorno anche la scelta passa al giorno nuovo: stessa ora se c'è, altrimenti la prima libera.
        /// </summary>
        private async Task CaricaGiornoAsync(bool tieniOrario)
        {
            int giro = ++_caricamento;
            _inCaricamento = true;
            var giorno = Oggi.AddDays(_giorno);
            _giornoTesto.Text = (_giorno == 0 ? "oggi " : _giorno == 1 ? "domani " : giorno.ToString("ddd ", new System.Globalization.CultureInfo("it-IT"))) + giorno.ToString("dd/MM");
            var adesso = DateTime.Now;
            var orarioPrima = _orario;
            int passo = Passo;
            List<FasciaOraria> fasce;
            var swF = System.Diagnostics.Stopwatch.StartNew();
            try { fasce = await Task.Run(() => Fasce(giorno)); }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Error($"Fasce asporto: {ex}"); fasce = new List<FasciaOraria>(); }
            if (swF.ElapsedMilliseconds > 100) PosTouch.Core.Diagnostica.LogManager.Info($"⏱ ASPORTO FASCE: lettura {swF.ElapsedMilliseconds} ms ({fasce.Count} fasce)");
            if (giro != _caricamento) return;   // nel frattempo si è cambiato giorno di nuovo
            try
            {
            fasce = fasce.Where(f => f.Inizio.AddMinutes(passo) > adesso || (tieniOrario && f.Inizio == orarioPrima)).ToList();
            // orario dell'ordine fuori dalle fasce di oggi (intervallo/orario base cambiati): resta come voce a parte,
            // così ciò che si vede è ciò che si salva (prima lo si spostava da solo e usciva una VARIAZIONE in cucina)
            if (tieniOrario && orarioPrima.HasValue && (FasceAsporto.Giornata(CfgSale, orarioPrima.Value) == giorno || _giorno == 0 && FasceAsporto.Giornata(CfgSale, orarioPrima.Value) < giorno) && !fasce.Any(f => f.Inizio == orarioPrima))
            {
                fasce.Add(new FasciaOraria { Inizio = orarioPrima.Value, Passata = orarioPrima.Value < adesso });
                fasce = fasce.OrderBy(f => f.Inizio).ToList();
            }

            if (!tieniOrario || _orario == null || !fasce.Any(f => f.Inizio == _orario))
            {
                // la scelta segue il giorno mostrato (prima restava quella di oggi e la consegna finiva nel giorno sbagliato)
                var stessaOra = orarioPrima.HasValue ? fasce.FirstOrDefault(f => f.Inizio.TimeOfDay == orarioPrima.Value.TimeOfDay && !f.Piena) : null;
                _orario = (stessaOra ?? FasceAsporto.Proposta(fasce, adesso) ?? fasce.FirstOrDefault(f => !f.Passata) ?? fasce.FirstOrDefault())?.Inizio;
            }
            int scala = Math.Max(Cfg.MaxOrdiniFascia, Math.Max(5, fasce.Count == 0 ? 0 : fasce.Max(f => f.Ordini)));
            _vociFasce = fasce.Select(f => new VoceFascia { F = f, Quota = Math.Clamp(f.Ordini / (double)Math.Max(1, scala), 0, 1) }).ToList();
            _fasce.ItemsSource = _vociFasce;
            _fasce.EmptyView = new Label { Text = "Nessuna fascia libera in questo giorno: usa › per i giorni dopo.", FontSize = 13, TextColor = T.Muto, Margin = new Thickness(4, 8) };
            AggiornaGrande();
            ScorriAllaScelta();
            }
            finally { if (giro == _caricamento) _inCaricamento = false; }   // un errore a metà non blocca più la maschera
        }

        /// <summary>Riga di una fascia: creata solo quando è a video e riusata scorrendo (elenco virtuale).</summary>
        private sealed class VistaFascia : ContentView
        {
            private readonly AsportoBox _box;
            private readonly Border _riquadro;
            private readonly Label _ora, _conta;
            private readonly Border _contaPill;
            private readonly BoxView _fondo, _pieno;
            private readonly Grid _barra;
            private VoceFascia _voce;

            public VistaFascia(AsportoBox box)
            {
                _box = box;
                _ora = new Label { FontSize = 18, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
                _conta = new Label { FontSize = 14, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center };
                _contaPill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, Padding = new Thickness(6, 2), HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Content = _conta };
                _fondo = new BoxView { CornerRadius = 4 };
                _pieno = new BoxView { CornerRadius = 4 };
                _barra = new Grid { HeightRequest = 8, VerticalOptions = LayoutOptions.Center, ColumnSpacing = 0, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
                _barra.Add(_fondo, 0, 0); Grid.SetColumnSpan(_fondo, 2);
                _barra.Add(_pieno, 0, 0);
                var g = new Grid { ColumnDefinitions = { new(new GridLength(64)), new(GridLength.Star), new(new GridLength(56)) }, ColumnSpacing = 10, Padding = new Thickness(12, 0), HeightRequest = 48 };
                g.Add(_ora, 0, 0); g.Add(_barra, 1, 0); g.Add(_contaPill, 2, 0);
                _riquadro = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = g };
                Content = new ContentView { Padding = new Thickness(0, 0, 0, 5), Content = _riquadro };
                var tap = new TapGestureRecognizer();
                tap.Tapped += async (s, e) => { if (_voce != null) await _box.ScegliAsync(_voce.F); };
                _riquadro.GestureRecognizers.Add(tap);
            }

            protected override void OnBindingContextChanged()
            {
                base.OnBindingContextChanged();
                if (_voce != null) _voce.Cambiato -= Mostra;
                _voce = BindingContext as VoceFascia;
                if (_voce != null) _voce.Cambiato += Mostra;
                Mostra();
            }

            /// <summary>Testi e colori dalla fascia: scelta, piena, quasi piena, iniziata.</summary>
            private void Mostra()
            {
                if (_voce == null) return;
                var f = _voce.F;
                var t = T;
                bool scelta = _box._orario == f.Inizio;
                bool scuro = StilePagine.Scuro;
                string colTipo = _box.ColoreTipo;
                _ora.Text = f.Inizio.ToString("HH:mm");
                _conta.Text = f.Massimo > 0 ? $"{f.Ordini}/{f.Massimo}" : f.Ordini > 0 ? $"{f.Ordini}" : "—";
                _barra.ColumnDefinitions[0].Width = new GridLength(Math.Max(_voce.Quota, 0.0001), GridUnitType.Star);
                _barra.ColumnDefinitions[1].Width = new GridLength(Math.Max(1 - _voce.Quota, 0.0001), GridUnitType.Star);
                _pieno.IsVisible = f.Ordini > 0;
                _riquadro.BackgroundColor = scelta ? Ui.C(colTipo) : f.Piena ? Ui.C(scuro ? "#5A2F33" : "#FFEBEE") : t.Tasto;
                _riquadro.Stroke = new SolidColorBrush(scelta ? Ui.C(colTipo) : f.Piena ? Ui.C("#E57373") : t.Bordo);
                _riquadro.Opacity = f.Passata && !scelta ? 0.5 : 1;
                _ora.TextColor = scelta ? Colors.White : t.Testo;
                _fondo.Color = Ui.C(scelta ? "#40FFFFFF" : scuro ? "#263238" : "#E3E8EB");
                // pieno/quasi pieno restano rosso/arancio anche sulla fascia scelta
                string stato = f.Piena ? "#E53935" : f.QuasiPiena ? "#FB8C00" : null;
                _pieno.Color = Ui.C(stato ?? (scelta ? "#FDFEFF" : "#43A047"));
                _contaPill.BackgroundColor = scelta && stato != null ? Ui.C(stato) : Colors.Transparent;
                _conta.TextColor = scelta ? Colors.White
                    : f.Piena ? Ui.C(scuro ? "#FF8A80" : "#C62828") : f.QuasiPiena ? Ui.C("#FB8C00") : f.Ordini > 0 ? t.Testo : Ui.C("#90A4AE");
            }
        }

        /// <summary>Riquadro grande e tasto CONFERMA con l'orario scelto.</summary>
        private void AggiornaGrande()
        {
            _grande.BackgroundColor = Ui.C(_orario.HasValue ? ColoreTipo : "#90A4AE");
            if (_orario == null)
            {
                _grandeOra.Text = "--:--";
                _grandeInfo.Text = "scegli l'orario qui sotto";
                _conferma.Text = "CONFERMA";
                _grandeAvvisoPill.IsVisible = false;
                return;
            }
            var o = _orario.Value;
            int g = (int)(FasceAsporto.Giornata(CfgSale, o) - Oggi).TotalDays;
            string giorno = g == 0 ? "oggi" : g == 1 ? "domani" : o.ToString("ddd dd/MM", new System.Globalization.CultureInfo("it-IT"));
            _grandeOra.Text = o.ToString("HH:mm");
            var f = _vociFasce.FirstOrDefault(v => v.F.Inizio == o)?.F;
            string conteggio = f != null && f.Ordini > 0
                ? (f.Massimo > 0 ? $" · già {f.Ordini}/{f.Massimo} ordini" : $" · già {f.Ordini} ordini") : " · nessun altro ordine";
            _grandeInfo.Text = (_d.Consegna ? "consegna " : "ritiro ") + giorno + conteggio;
            _grandeAvvisoPill.IsVisible = f != null && (f.Piena || f.QuasiPiena);
            if (_grandeAvvisoPill.IsVisible)
            {
                _grandeAvviso.Text = f.Piena ? $"⚠  FASCIA PIENA ({f.Ordini}/{f.Massimo}): questo ordine va oltre il limite" : "⚠  QUASI PIENA: resta 1 posto";
                _grandeAvvisoPill.BackgroundColor = Ui.C(f.Piena ? "#C62828" : "#EF6C00");
            }
            // giorno diverso da oggi ben visibile anche sul tasto
            _conferma.Text = g == 0 ? $"CONFERMA {o:HH:mm}" : $"CONFERMA {giorno.ToUpperInvariant()} {o:HH:mm}";
        }

        /// <summary>Porta in vista la fascia scelta (con quella prima visibile sopra).</summary>
        private void ScorriAllaScelta()
        {
            int i = _vociFasce.FindIndex(v => v.F.Inizio == _orario);
            if (i < 0) return;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
            {
                try { _fasce.ScrollTo(Math.Max(0, i - 1), position: ScrollToPosition.Start, animate: false); } catch { }
            });
        }

        private async Task ScegliAsync(FasciaOraria f)
        {
            if (_inCaricamento || _orario == f.Inizio || Environment.TickCount64 - _passo2Dal < 400) return;
            if (f.Piena && !await MessaggioBox.Domanda("FASCIA PIENA", $"Alle {f.Inizio:HH:mm} ci sono già {f.Ordini} ordini (massimo {f.Massimo}).\n\nInserire comunque?")) return;
            if (f.Passata && !await MessaggioBox.Domanda("ORARIO GIÀ INIZIATO", $"La fascia delle {f.Inizio:HH:mm} è già iniziata.\n\nSceglierla comunque?")) return;
            if (f.Passata) _passataConfermata = f.Inizio;
            if (f.Piena) _pienaConfermata = f.Inizio;
            _orarioToccato = true;
            var prima = _vociFasce.FirstOrDefault(v => v.F.Inizio == _orario);
            _orario = f.Inizio;
            prima?.Avvisa();
            _vociFasce.FirstOrDefault(v => v.F == f)?.Avvisa();
            _errore2.IsVisible = false;
            AggiornaGrande();
        }

        private async Task ConfermaOrarioAsync()
        {
            await Ui.ChiudiTastieraAsync(this);
            if (_inCaricamento) return;
            if (_orario == null)
            {
                _errore2.Text = "Scegli l'orario.";
                _errore2.IsVisible = true;
                return;
            }
            // ordine di un giorno passato corretto senza toccare l'orario: resta il suo (prima finiva su oggi)
            if (!_orarioToccato && _d.Orario.HasValue && FasceAsporto.Giornata(CfgSale, _d.Orario.Value) < Oggi)
            {
                Concludi(_d.Orario, _nota.Text ?? "");
                return;
            }
            // fascia piena proposta da sola (es. l'unica rimasta): si chiede anche qui
            var f = _vociFasce.FirstOrDefault(v => v.F.Inizio == _orario)?.F;
            // proposta da sola ma già iniziata (es. alle 04:50 l'unica rimasta): si chiede anche qui
            if (f != null && f.Passata && _passataConfermata != f.Inizio && _orario != _d.Orario
                && !await MessaggioBox.Domanda("ORARIO GIÀ INIZIATO", $"La fascia delle {f.Inizio:HH:mm} è già iniziata.\n\nInserire comunque?")) return;
            if (f != null && f.Piena && _pienaConfermata != f.Inizio && _orario != _d.Orario
                && !await MessaggioBox.Domanda("FASCIA PIENA", $"Alle {f.Inizio:HH:mm} ci sono già {f.Ordini} ordini (massimo {f.Massimo}).\n\nInserire comunque?")) return;
            Concludi(_orario, _nota.Text ?? "");
        }
    }
}
