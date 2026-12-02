using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    /// <summary>
    /// Scheda 🛵 ASPORTO della sala: ritiri a sinistra, consegne a destra, schede compatte ordinate per orario o nome.
    /// Tocco = apre l'ordine (si aggiunge come a un tavolo); se già pagato, menu RITIRATO/CONSEGNATA, AFFIDA, AGGIUNGI. Dito tenuto = menu dell'ordine.
    /// </summary>
    public partial class TavoliPage
    {
        public const string ColoreRitiro = "#8D6E63";
        public const string ColoreConsegna = "#1E88E5";

        private readonly Grid _vistaAsporto = new Grid { ColumnSpacing = 12, Margin = new Thickness(12, 8, 12, 10), IsVisible = false };
        private readonly HorizontalStackLayout _filtriAsporto = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, IsVisible = false };
        // elenchi "virtuali": si creano solo le schede a video (veloce anche sui tablet economici)
        private readonly CollectionView _listaRitiri = new CollectionView { SelectionMode = SelectionMode.None, ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem };
        private readonly CollectionView _listaConsegne = new CollectionView { SelectionMode = SelectionMode.None, ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem };
        private int _giroAsporto;
        private bool _asportoInCorso, _asportoDaRifare;
        private readonly Label _titoloRitiri = new Label(), _titoloConsegne = new Label();
        private View _colonnaConsegne;
        private Button _tastoSospesi;
        private string _firmaAsporto;
        private readonly List<Button> _tastiNuovo = new List<Button>();

        // filtri ricordati finché l'app è aperta
        private static int _ordine;          // 0 orario, 1 nome, 2 numero
        private static int _giorno;          // 0 oggi, 1 domani, 2 tutti
        private static bool _soloEvasi;   // ✓ EVASI: SOLO gli ordini già ritirati / consegnati / partiti (consultazione)

        private ConfigAsporto CfgAsporto => Cfg.Asporto ?? new ConfigAsporto();

        private void PreparaAsporto()
        {
            foreach (var l in new[] { _listaRitiri, _listaConsegne })
            {
                l.ItemTemplate = new DataTemplate(() => new VistaScheda(this));
                l.EmptyView = new Label { Text = l == _listaRitiri ? "Nessun ritiro" : "Nessuna consegna", FontSize = 14, TextColor = Ui.C("#90A4AE"), HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 24) };
            }
            _vistaAsporto.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _vistaAsporto.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _vistaAsporto.Add(Colonna(false, _titoloRitiri, _listaRitiri), 0, 0);
            _colonnaConsegne = Colonna(true, _titoloConsegne, _listaConsegne);
            _vistaAsporto.Add(_colonnaConsegne, 1, 0);
            DisegnaFiltri();
        }

        /// <summary>Colonna: testata colorata con il conteggio, elenco che scorre, tasto NUOVO in fondo.</summary>
        private View Colonna(bool consegna, Label titolo, CollectionView lista)
        {
            string colore = consegna ? ColoreConsegna : ColoreRitiro;
            titolo.FontSize = 15; titolo.FontAttributes = FontAttributes.Bold; titolo.TextColor = Colors.White; titolo.VerticalOptions = LayoutOptions.Center;
            var testa = new Border
            {
                BackgroundColor = Ui.C(colore), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 },
                Padding = new Thickness(12, 0), HeightRequest = 40, Content = titolo
            };
            var nuovo = Ui.Tasto(consegna ? "＋  NUOVA CONSEGNA" : "＋  NUOVO RITIRO", colore, fontSize: 16, raggio: 10, altezza: 54,
                                 clic: async (s, e) => await NuovoAsportoAsync(consegna));
            _tastiNuovo.Add(nuovo);
            var g = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, RowSpacing = 8 };
            g.Add(testa, 0, 0);
            g.Add(lista, 0, 1);
            g.Add(nuovo, 0, 2);
            return g;
        }

        // ══════════════ filtri ══════════════

        private void DisegnaFiltri()
        {
            _filtriAsporto.Children.Clear();
            _filtriAsporto.Add(Segmento(new[] { "ORARIO", "NOME", "N°" }, _ordine, i => _ordine = i));
            _filtriAsporto.Add(Segmento(new[] { "OGGI", "DOMANI", "TUTTI" }, _giorno, i => _giorno = i));
            var pagati = Ui.Tasto("✓ EVASI", _soloEvasi ? "#2E7D32" : "#FFFFFF", _soloEvasi ? "#FFFFFF" : "#2E7D32", 13, 8, altezza: 44);
            pagati.BorderColor = Ui.C("#A5D6A7"); pagati.BorderWidth = 1; pagati.Padding = new Thickness(12, 0);
            pagati.Clicked += (s, e) => { _soloEvasi = !_soloEvasi; RinfrescaAsporto(); };
            _filtriAsporto.Add(pagati);
            // fattorini: consegne chiuse con i soldi ancora da saldare
            _tastoSospesi = Ui.Tasto("🛵 SOSPESI", TavoliPage.ColoreConsegna, "#FFFFFF", 13, 8, altezza: 44);
            _tastoSospesi.Padding = new Thickness(12, 0);
            _tastoSospesi.Clicked += async (s, e) => await Navigazione.Apri(this, () => new SospesiPage(n => ApriAsportoAsync(n)));
            _tastoSospesi.IsVisible = CfgAsporto.UsaFattorini;
            _filtriAsporto.Add(_tastoSospesi);
        }

        /// <summary>Gruppo di tasti a scelta singola (stile "segmented").</summary>
        private View Segmento(string[] voci, int scelto, Action<int> scegli)
        {
            var riga = new HorizontalStackLayout { Spacing = 0 };
            for (int i = 0; i < voci.Length; i++)
            {
                int k = i;
                bool on = i == scelto;
                var b = Ui.Tasto(voci[i], on ? "#37474F" : "#FFFFFF", on ? "#FFFFFF" : "#546E7A", 13, 0, altezza: 44);
                b.Padding = new Thickness(12, 0);
                b.Clicked += (s, e) => { scegli(k); RinfrescaAsporto(); };
                riga.Add(b);
            }
            return new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 8 }, Stroke = new SolidColorBrush(Ui.C("#B0BEC5")), StrokeThickness = 1,
                Padding = 0, Content = riga
            };
        }

        private void RinfrescaAsporto()
        {
            DisegnaFiltri();
            _firmaAsporto = null;
            Aggiorna();
        }

        // ══════════════ elenco ══════════════

        /// <summary>Una scheda dell'elenco: ordine aperto (dal tavolo) o già pagato (dal registro della giornata).</summary>
        private sealed class VoceAsporto
        {
            public long TavoloId;
            public int Numero;
            public bool Consegna;
            public DateTime? Orario;
            public string Nome = "";
            public string Sotto = "";
            public int TotaleCent;
            public bool Pagato, DaComandare, Preconto, ErroreStampa;
            /// <summary>Pagato ma non ancora uscito (pagato in anticipo): resta in elenco da ritirare / da far partire.</summary>
            public bool DaEvadere;
            /// <summary>Aggiunta aperta: quanto dell'ordine è già pagato (la scheda è una sola, con PAGATO e DA PAGARE).</summary>
            public int GiaPagatoCent;
            /// <summary>Fattorino che ha il sacchetto (affidata, o partita coi soldi da portare).</summary>
            public string Fattorino = "";
            /// <summary>Ancora da fare: aperto, o pagato ma non uscito.</summary>
            public bool DaFare => !Pagato || DaEvadere;
            public TavoloAperto Tavolo;
            public OrdineAsporto Registro;
            /// <summary>Partita col fattorino coi soldi del cliente: il suo sospeso non è ancora saldato.</summary>
            public bool DaSaldare;
        }

        /// <summary>Pagata in anticipo con un'aggiunta incassata dopo (dal fattorino o al rientro).</summary>
        private static bool Misto(VoceAsporto v) => v.Registro?.Anticipo == true && v.Registro.AggiuntaDopoCent > 0;

        private List<VoceAsporto> VociAsporto()
        {
            var oggi = FasceAsporto.Giornata(Cfg, DateTime.Now);
            DateTime? giorno = _giorno == 0 ? oggi : _giorno == 1 ? oggi.AddDays(1) : null;
            bool NelGiorno(DateTime? orario, DateTime riserva) => giorno == null || FasceAsporto.Giornata(Cfg, orario ?? riserva) == giorno.Value;

            var errori = ContestoCassa.Tavoli.TavoliConErroreStampa();
            var l = new List<VoceAsporto>();
            // ordini pagati con un'aggiunta aperta: si vede UNA sola scheda (l'aggiunta), con già pagato e da pagare
            var conAggiunta = new Dictionary<long, OrdineAsporto>();
            var apertiAsporto = ContestoCassa.Tavoli.Aperti().Where(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato).ToList();   // una lettura sola
            foreach (var t in apertiAsporto.Where(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato && t.Asporto?.AggiuntaDi > 0))
            {
                var o = ContestoCassa.Tavoli.OrdineRegistro(t.Asporto.AggiuntaDi);
                if (o != null) conAggiunta[o.TavoloId] = o;
            }
            foreach (var t in apertiAsporto)
            {
                var a = t.Asporto ?? new DatiAsporto();
                // OGGI comprende anche gli ordini ancora aperti dei giorni prima (rimasti indietro: vanno visti e chiusi)
                bool arretrato = _giorno == 0 && FasceAsporto.Giornata(Cfg, a.Orario ?? t.Apertura) < oggi;
                if (!arretrato && !NelGiorno(a.Orario, t.Apertura)) continue;
                // affidata al fattorino (da incassare al rientro): è già uscita, si vede tra gli ✓ EVASI
                if ((a.Consegna && a.AffidatoId > 0) != _soloEvasi) continue;
                l.Add(new VoceAsporto
                {
                    TavoloId = t.Id, Numero = t.Numero, Consegna = a.Consegna, Orario = a.Orario,
                    Nome = string.IsNullOrWhiteSpace(a.Nome) ? "(cliente da inserire)" : a.Nome,
                    Sotto = a.Consegna ? (string.IsNullOrWhiteSpace(a.Indirizzo) ? "indirizzo da inserire" : a.Indirizzo) : a.Telefono,
                    TotaleCent = t.TotaleCent, DaComandare = t.DaComandare || t.StorniDaInviare, Preconto = t.Preconto,
                    ErroreStampa = errori.Contains($"{ConfigSale.SalaAsporto}:{t.Numero}"), Tavolo = t, Fattorino = a.AffidatoNome ?? "",
                    GiaPagatoCent = a.AggiuntaDi > 0 && conAggiunta.TryGetValue(a.AggiuntaDi, out var orig) ? orig.TotaleCent : 0
                });
            }
            VoceAsporto DaRegistro(OrdineAsporto o) => new VoceAsporto
            {
                TavoloId = o.TavoloId, Numero = o.Numero, Consegna = o.Consegna, Orario = o.Orario, Nome = o.Nome,
                Sotto = o.Consegna ? o.Indirizzo : o.Telefono, TotaleCent = o.TotaleCent, Pagato = true, DaEvadere = o.DaEvadere,
                Fattorino = o.Fattorino ?? "", Registro = o
            };
            if (_soloEvasi)
            {
                // pagati e già usciti della giornata scelta (quello con un'aggiunta aperta si vede come aggiunta)
                var daSaldare = ContestoCassa.Tavoli.OrdiniDaSaldare();
                var da0 = giorno ?? oggi.AddDays(-1);
                var a0 = giorno?.AddDays(1) ?? oggi.AddDays(7);
                var presi = new HashSet<long>();
                foreach (var o in ContestoCassa.Tavoli.OrdiniAsporto(da0.AddMinutes(Cfg.MinutiFineGiornata), a0.AddMinutes(Cfg.MinutiFineGiornata)))
                {
                    if (!o.Pagato || !o.Evaso || conAggiunta.ContainsKey(o.TavoloId)) continue;
                    var v = DaRegistro(o);
                    v.DaSaldare = o.DaFattorino && daSaldare.Contains(o.TavoloId);
                    l.Add(v);
                    presi.Add(o.TavoloId);
                }
                // TUTTI: anche le consegne più vecchie ancora DA SALDARE (soldi in mano al fattorino da giorni)
                if (giorno == null)
                    foreach (long id in daSaldare.Where(x => !presi.Contains(x) && !conAggiunta.ContainsKey(x)))
                    {
                        var o = ContestoCassa.Tavoli.OrdineRegistro(id);
                        if (o == null || !o.Pagato || !o.Evaso) continue;
                        var v = DaRegistro(o);
                        v.DaSaldare = true;
                        l.Add(v);
                    }
            }
            // pagati e non ancora usciti: sempre (come gli aperti, anche quelli rimasti indietro dei giorni prima)
            else foreach (var o in ContestoCassa.Tavoli.OrdiniDaEvadere())
            {
                if (conAggiunta.ContainsKey(o.TavoloId)) continue;
                bool arretrato = _giorno == 0 && FasceAsporto.Giornata(Cfg, o.Orario) < oggi;
                if (arretrato || NelGiorno(o.Orario, o.Orario)) l.Add(DaRegistro(o));
            }
            // senza orario (cliente a fine ordine) in fondo; i già usciti dopo quelli da fare a parità di ordine
            var aperti = l.OrderBy(v => !v.DaFare);
            return (_ordine == 1 ? aperti.ThenBy(v => v.Nome, StringComparer.CurrentCultureIgnoreCase).ThenBy(v => v.Orario ?? DateTime.MaxValue)
                    : _ordine == 2 ? aperti.ThenBy(v => v.Numero)
                    : aperti.ThenBy(v => v.Orario ?? DateTime.MaxValue).ThenBy(v => v.Numero)).ToList();
        }

        /// <summary>Letture dal database fuori dallo schermo, poi si aggiorna solo se è cambiato qualcosa.</summary>
        private async void CostruisciAsporto()
        {
            if (_asportoInCorso) { _asportoDaRifare = true; return; }   // filtro cambiato durante la lettura: si rifà subito dopo
            _asportoInCorso = true;
            _asportoDaRifare = false;
            int giro = ++_giroAsporto;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            List<VoceAsporto> voci = null;
            int sospesi = 0;
            bool errore = false;
            try
            {
                (voci, sospesi) = await Task.Run(() =>
                {
                    var v = VociAsporto();
                    int tot = 0;
                    try { tot = ContestoCassa.Tavoli.SospesiAperti().Sum(x => x.TotaleCent); } catch { }   // anche a fattorini spenti
                    return (v, tot);
                });
            }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Elenco asporto: {ex.Message}");
                errore = true;
            }
            finally { _asportoInCorso = false; }
            if (errore)
            {
                if (_asportoDaRifare) CostruisciAsporto();   // un aggiornamento chiesto nel frattempo non va perso
                return;
            }
            if (giro != _giroAsporto || !_vistaAsporto.IsVisible) return;
            long lettura = sw.ElapsedMilliseconds;
            MostraAsporto(voci, sospesi);
            if (sw.ElapsedMilliseconds > 150)
                PosTouch.Core.Diagnostica.LogManager.Info($"⏱ ASPORTO: {sw.ElapsedMilliseconds} ms (lettura {lettura} ms, {voci.Count} ordini)");
            if (_asportoDaRifare) CostruisciAsporto();
        }

        private void MostraAsporto(List<VoceAsporto> voci, int sospesi)
        {
            bool consegne = CfgAsporto.AbilitaConsegna || voci.Any(v => v.Consegna);
            // ogni 10 s: si ridisegna solo se cambia qualcosa
            string firma = $"{consegne}|{_ordine}|{_giorno}|{_soloEvasi}|" + string.Join(";", voci.Select(v =>
                $"{v.TavoloId}:{v.Consegna}:{v.Orario:yyyyMMddHHmm}:{v.Nome}:{v.Sotto}:{v.TotaleCent}:{v.GiaPagatoCent}:{v.Pagato}:{v.DaEvadere}:{v.Fattorino}:{v.DaSaldare}:{v.DaComandare}:{v.Preconto}:{v.ErroreStampa}"));
            int ritiri = voci.Count(v => !v.Consegna && v.DaFare), cons = voci.Count(v => v.Consegna && v.DaFare);
            string giorno = _giorno == 0 ? "oggi" : _giorno == 1 ? "domani" : "tutti";
            _info.Text = _soloEvasi ? $"Asporto ({giorno}) — ✓ EVASI: {voci.Count(v => !v.Consegna)} ritiri · {voci.Count(v => v.Consegna)} consegne"
                       : consegne ? $"Asporto ({giorno}) — {ritiri} ritiri · {cons} consegne da evadere" : $"Asporto ({giorno}) — {ritiri} ritiri da evadere";
            AggiornaTastoSospesi(sospesi);
            if (firma == _firmaAsporto) return;
            _firmaAsporto = firma;

            _colonnaConsegne.IsVisible = consegne;
            Grid.SetColumnSpan(_vistaAsporto.Children[0] as View, consegne ? 1 : 2);
            _titoloRitiri.Text = _soloEvasi ? $"✓ RITIRATI   {voci.Count(v => !v.Consegna)}" : $"🚶  RITIRI   {ritiri}";
            _titoloConsegne.Text = _soloEvasi ? $"🛵 CONSEGNE USCITE   {voci.Count(v => v.Consegna)}" : $"🛵  CONSEGNE   {cons}";
            // vista EVASI: solo consultazione (niente nuovi ordini da lì) e scritta chiara se è vuota
            foreach (var b in _tastiNuovo) b.IsVisible = !_soloEvasi;
            ((Label)_listaRitiri.EmptyView).Text = _soloEvasi ? "Nessun ritiro evaso" : "Nessun ritiro";
            ((Label)_listaConsegne.EmptyView).Text = _soloEvasi ? "Nessuna consegna evasa" : "Nessuna consegna";
            _listaRitiri.ItemsSource = voci.Where(v => !v.Consegna).ToList();
            _listaConsegne.ItemsSource = voci.Where(v => v.Consegna).ToList();
        }

        private void AggiornaTastoSospesi(int totale)
        {
            if (_tastoSospesi == null) return;
            // spenti i fattorini, il tasto resta finché ci sono sospesi da saldare (prima sparivano senza modo di saldarli)
            _tastoSospesi.IsVisible = CfgAsporto.UsaFattorini || totale > 0;
            if (!_tastoSospesi.IsVisible) return;
            string testo = totale > 0 ? $"🛵 SOSPESI {Importi.Euro(totale)}" : "🛵 SOSPESI";
            if (_tastoSospesi.Text != testo) _tastoSospesi.Text = testo;
            _tastoSospesi.BackgroundColor = Ui.C(totale > 0 ? "#E65100" : TavoliPage.ColoreConsegna);
        }

        /// <summary>
        /// Scheda compatta di un ordine: striscia e numero colorati, ORA, cliente, indirizzo o telefono, stato, totale.
        /// Creata solo quando è a video e riusata scorrendo: i dati arrivano dal BindingContext (nessun binding a riflessione).
        /// </summary>
        private sealed class VistaScheda : ContentView
        {
            private readonly TavoliPage _p;
            private readonly Border _riquadro, _numero, _stato;
            private readonly BoxView _striscia;
            private readonly Label _num, _ora, _nome, _sotto, _statoTesto, _totale;
            private VoceAsporto _v;

            public VistaScheda(TavoliPage p)
            {
                _p = p;
                var g = new Grid
                {
                    ColumnDefinitions = { new(new GridLength(6)), new(new GridLength(50)), new(new GridLength(66)), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
                    ColumnSpacing = 10, HeightRequest = 56
                };
                _striscia = new BoxView();
                g.Add(_striscia, 0, 0);
                // numero dell'ordine ben visibile: è quello che si dice al cliente e che si cerca per riaprirlo
                _num = new Label { FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
                _numero = new Border
                {
                    StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, WidthRequest = 46, HeightRequest = 40,
                    HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(6, 0, 0, 0), Content = _num
                };
                g.Add(_numero, 1, 0);
                _ora = new Label { FontSize = 19, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };
                g.Add(_ora, 2, 0);
                _nome = new Label { FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238"), LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
                _sotto = new Label { FontSize = 12, TextColor = Ui.C("#607D8B"), LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
                g.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 0, Children = { _nome, _sotto } }, 3, 0);
                _statoTesto = new Label { FontSize = 11, FontAttributes = FontAttributes.Bold };
                _stato = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 6 }, Padding = new Thickness(8, 3), VerticalOptions = LayoutOptions.Center, Content = _statoTesto };
                g.Add(_stato, 4, 0);
                _totale = new Label { FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238"), VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 12, 0) };
                g.Add(_totale, 5, 0);
                _riquadro = new Border { StrokeShape = new RoundRectangle { CornerRadius = 8 }, Content = g };
                Content = new ContentView { Padding = new Thickness(0, 0, 0, 6), Content = _riquadro };

                Ui.Tocco(_riquadro, async () =>
                {
                    if (Ui.ToccoDaIgnorare() || _v == null) return;
                    if (_v.DaEvadere) await _p.MenuPagatoAsync(_v);   // pagato, da ritirare / far partire: RITIRATO, AFFIDA…
                    else if (_v.Pagato || _soloEvasi) await _p.MenuEvasoAsync(_v);  // evaso / affidata: vedi, incassa, ↩ torna da fare
                    else await _p.ApriAsportoAsync(_v.Numero);
                });
                Ui.TenutoPremuto(_riquadro, () => { if (_v != null) _ = _p.MenuAsportoAsync(_v); });
            }

            protected override void OnBindingContextChanged()
            {
                base.OnBindingContextChanged();
                _v = BindingContext as VoceAsporto;
                if (_v == null) return;
                var v = _v;
                var colore = Ui.C(v.Consegna ? ColoreConsegna : ColoreRitiro);
                _striscia.Color = colore;
                _numero.BackgroundColor = colore;
                _num.Text = v.Numero.ToString();
                // giorno diverso da oggi (elenco TUTTI, arretrati): anche la data, sennò sembrano tutti di oggi
                bool altroGiorno = v.Orario.HasValue && FasceAsporto.Giornata(ContestoCassa.Impostazioni.Sale, v.Orario.Value) != FasceAsporto.Giornata(ContestoCassa.Impostazioni.Sale, DateTime.Now);
                _ora.Text = v.Orario == null ? "--:--" : altroGiorno ? v.Orario.Value.ToString("dd/MM\nHH:mm") : v.Orario.Value.ToString("HH:mm");
                _ora.TextColor = Ui.C(v.Orario.HasValue ? "#263238" : "#EF6C00");
                _nome.Text = v.Nome.ToUpperInvariant();
                _sotto.Text = v.Sotto ?? "";
                _sotto.IsVisible = !string.IsNullOrWhiteSpace(v.Sotto);
                (string testo, string sfondo, string col) s =
                    v.ErroreStampa ? ("⚠ STAMPA", "#212121", "#FF8A80")
                    : v.GiaPagatoCent > 0 ? ($"✓ PAGATO {Importi.Euro(v.GiaPagatoCent)} · DA PAGARE {Importi.Euro(v.TotaleCent)}" + (string.IsNullOrWhiteSpace(v.Fattorino) ? "" : $" · 🛵 {v.Fattorino.ToUpperInvariant()}"), "#FFF8E1", "#E65100")
                    : v.DaEvadere && !string.IsNullOrWhiteSpace(v.Fattorino) ? ($"✓ PAGATO · 🛵 {v.Fattorino.ToUpperInvariant()}", "#E8F5E9", "#2E7D32")
                    : v.DaEvadere ? ("✓ PAGATO", "#C8E6C9", "#1B5E20")
                    : v.DaSaldare ? ($"🛵 {v.Fattorino.ToUpperInvariant()} · " + (Misto(v) ? $"ANTICIPO + {Importi.Euro(v.Registro.AggiuntaDopoCent)} DA SALDARE" : "DA SALDARE"), "#FFF3E0", "#E65100")
                    : v.Pagato && v.Consegna && !string.IsNullOrWhiteSpace(v.Fattorino) ? ($"🛵 {v.Fattorino.ToUpperInvariant()} · " +
                        (Misto(v) ? $"ANTICIPO + {Importi.Euro(v.Registro.AggiuntaDopoCent)} INCASSATI" : v.Registro?.Anticipo == true ? "PAGATA IN ANTICIPO" : "INCASSATA"), "#E3F2FD", "#0D47A1")
                    : v.Pagato ? (v.Consegna ? "✓ CONSEGNATA" : "✓ RITIRATO", "#E8F5E9", "#2E7D32")
                    : !string.IsNullOrWhiteSpace(v.Fattorino) ? ($"🛵 {v.Fattorino.ToUpperInvariant()} · DA INCASSARE", "#FFF3E0", "#E65100")
                    : v.DaComandare ? ("DA INVIARE", "#FFF3E0", "#E65100")
                    : v.Preconto ? ("PRECONTO", "#FFF9C4", "#795548")
                    : (null, null, null);
                _stato.IsVisible = s.testo != null;
                if (s.testo != null) { _statoTesto.Text = s.testo; _statoTesto.TextColor = Ui.C(s.col); _stato.BackgroundColor = Ui.C(s.sfondo); }
                _totale.Text = $"€ {(v.TotaleCent + v.GiaPagatoCent) / 100m:N2}";   // ordine intero (anche con l'aggiunta)
                bool uscito = v.Pagato && !v.DaEvadere;
                _riquadro.BackgroundColor = Ui.C(uscito ? "#F5F7F8" : "#FFFFFF");
                _riquadro.Opacity = uscito ? 0.65 : 1;
                _riquadro.Stroke = new SolidColorBrush(Ui.C(v.DaComandare ? "#FF6F00" : "#E0E6EA"));
                _riquadro.StrokeThickness = v.DaComandare ? 2 : 1;
            }
        }
    }
}
