using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Sale;

namespace PosTouch.App.Dialoghi
{
    /// <summary>
    /// Maschera dell'ordine da asporto: RITIRO/CONSEGNA, cliente (cerca in archivio, solo nome, scheda), nota
    /// dell'ordine e fascia oraria (elenco con gli ordini già presi per fascia). Il pagamento NON si sceglie qui.
    /// Restituisce i dati confermati (Completo = true) o null se annullata.
    /// </summary>
    public partial class AsportoBox : DialogoBase<DatiAsporto>
    {
        private readonly DatiAsporto _d;
        private readonly long _tavoloId;
        private Cliente _cliente;               // scelto dall'archivio (Id > 0) o solo per questo ordine (Id 0)
        private readonly Entry _cerca, _nota;
        private readonly VerticalStackLayout _clienti = new VerticalStackLayout { Spacing = 4 };
        private readonly ContentView _scelto = new ContentView();
        private readonly Grid _tipo = new Grid { ColumnSpacing = 0 };
        private readonly Button _soloNome, _scheda;
        private readonly Label _errore;
        private IDispatcherTimer _timerCerca;
        /// <summary>Cliente "solo nome" dell'ordine in modifica: se resta lui, scala/piano/citofono restano quelli dell'ordine.</summary>
        private readonly Cliente _clienteIniziale;

        private static ConfigSale CfgSale => ContestoCassa.Impostazioni.Sale;
        private static ConfigAsporto Cfg => CfgSale.Asporto ?? new ConfigAsporto();
        private static Tavolozza T => StileFinestre.T;

        /// <param name="dati">Dati di partenza (nuovo: solo il tipo; modifica: quelli dell'ordine).</param>
        /// <param name="tavoloId">Ordine in modifica (non conta nella sua fascia), 0 se nuovo.</param>
        public AsportoBox(DatiAsporto dati, long tavoloId)
        {
            _d = dati?.Copia() ?? new DatiAsporto();
            if (!Cfg.AbilitaConsegna) _d.Consegna = false;
            _tavoloId = tavoloId;
            if (_d.ClienteId > 0)
            {
                try { _cliente = ContestoCassa.Tavoli.LeggiCliente(_d.ClienteId); } catch { _cliente = null; }
            }
            if (_cliente == null && !string.IsNullOrWhiteSpace(_d.Nome))   // "solo nome" o cliente tolto dall'archivio
                _cliente = _clienteIniziale = new Cliente { Nome = _d.Nome, Telefono = _d.Telefono, Via = _d.Indirizzo, Note = _d.NotaCliente };

            // ── colonna sinistra: tipo, cliente, nota ──
            var sx = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, RowSpacing = 10 };
            sx.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Content = _tipo }, 0, 0);
            _cerca = new Entry { Placeholder = "Cerca cliente per nome o telefono", FontSize = 16, TextColor = T.Testo, PlaceholderColor = T.Muto, BackgroundColor = Colors.Transparent };
            _cerca.TextChanged += (s, e) => ProgrammaRicerca();
            sx.Add(Riquadro(new Grid
            {
                ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 6,
                Children = { new Label { Text = "\U000F0349", FontFamily = StileFinestre.FontIcone, FontSize = 20, TextColor = T.Muto, VerticalOptions = LayoutOptions.Center } }
            }.Con(_cerca, 1)), 0, 1);
            sx.Add(_scelto, 0, 2);
            sx.Add(new ScrollView { Content = _clienti }, 0, 3);
            _soloNome = StileFinestre.TastoSecondario("👤  SOLO NOME", async (s, e) => await SoloNomeAsync(), 46);
            _scheda = StileFinestre.TastoSecondario("✏️  NUOVO CLIENTE", async (s, e) => await SchedaAsync(), 46);
            var tasti = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 8 };
            tasti.Add(_soloNome, 0, 0); tasti.Add(_scheda, 1, 0);
            sx.Add(tasti, 0, 4);
            _nota = new Entry { Text = _d.NotaOrdine, Placeholder = "Nota per questo ordine (es. pizze tagliate)", FontSize = 15, TextColor = T.Testo, PlaceholderColor = T.Muto, BackgroundColor = Colors.Transparent, MaxLength = 120 };
            sx.Add(Riquadro(_nota), 0, 5);

            // ── colonna destra: fasce orarie e conferma ──
            var dx = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, RowSpacing = 8 };
            dx.Add(TestataFasce(), 0, 0);
            dx.Add(new ScrollView { Content = _fasce, Orientation = ScrollOrientation.Vertical }.Salva(out _scorriFasce), 0, 1);
            _errore = new Label { FontSize = 13, TextColor = Ui.C("#D32F2F"), IsVisible = false, LineBreakMode = LineBreakMode.WordWrap };
            dx.Add(_errore, 0, 2);
            dx.Add(StileFinestre.Azioni(StileFinestre.TastoSecondario("ANNULLA", (s, e) => Indietro(), 52),
                                        StileFinestre.TastoPrincipale("CONFERMA", async (s, e) => await ConfermaAsync(), altezza: 52)), 0, 3);

            var colonne = new Grid { ColumnDefinitions = { new(new GridLength(1.25, GridUnitType.Star)), new(GridLength.Star) }, ColumnSpacing = 16 };
            colonne.Add(sx, 0, 0);
            colonne.Add(dx, 1, 0);
            var corpo = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, RowSpacing = 12 };
            corpo.Add(StileFinestre.Intestazione(StileFinestre.IcoPersona, tavoloId > 0 ? "MODIFICA CLIENTE E ORARIO" : "NUOVO ORDINE ASPORTO",
                                                 "Cliente, orario e note · il pagamento si sceglie alla fine", () => Indietro()), 0, 0);
            corpo.Add(colonne, 0, 1);
            var riquadro = StileFinestre.Scheda(corpo, 18);
            Content = riquadro;
            Dimensiona(riquadro, 1000, 640);

            DisegnaTipo();
            DisegnaScelto();
            Cerca();
            PreparaFasce();
        }

        // ══════════════ RITIRO / CONSEGNA ══════════════

        private void DisegnaTipo()
        {
            _tipo.Children.Clear();
            _tipo.ColumnDefinitions.Clear();
            var voci = Cfg.AbilitaConsegna ? new[] { false, true } : new[] { false };
            for (int i = 0; i < voci.Length; i++)
            {
                bool consegna = voci[i];
                bool on = _d.Consegna == consegna;
                string colore = consegna ? "#1E88E5" : "#8D6E63";
                var b = new Button
                {
                    Text = consegna ? "🛵  CONSEGNA" : "🚶  RITIRO", FontSize = 16, FontAttributes = FontAttributes.Bold, HeightRequest = 48,
                    BackgroundColor = on ? Ui.C(colore) : T.Secondario, TextColor = on ? Colors.White : T.SecondarioTesto,
                    CornerRadius = 0, Padding = 0
                };
                b.Clicked += (s, e) => { if (_d.Consegna == consegna) return; _d.Consegna = consegna; DisegnaTipo(); DisegnaScelto(); _errore.IsVisible = false; };
                _tipo.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                _tipo.Add(b, i, 0);
            }
            _soloNome.Text = _d.Consegna ? "👤  SENZA SALVARE" : "👤  SOLO NOME";
        }

        // ══════════════ CLIENTE ══════════════

        private void ProgrammaRicerca()
        {
            if (_timerCerca == null)
            {
                _timerCerca = Dispatcher.CreateTimer();
                _timerCerca.Interval = TimeSpan.FromMilliseconds(250);
                _timerCerca.IsRepeating = false;
                _timerCerca.Tick += (s, e) => Cerca();
            }
            _timerCerca.Stop();
            _timerCerca.Start();
        }

        private void Cerca()
        {
            List<Cliente> l;
            try { l = ContestoCassa.Tavoli.CercaClienti(_cerca.Text, 40); }
            catch (Exception ex) { l = new List<Cliente>(); PosTouch.Core.Diagnostica.LogManager.Error($"Ricerca clienti: {ex.Message}"); }
            _clienti.Children.Clear();
            if (l.Count == 0)
            {
                _clienti.Add(new Label
                {
                    Text = string.IsNullOrWhiteSpace(_cerca.Text) ? "Archivio clienti vuoto: usa NUOVO CLIENTE o SOLO NOME." : "Nessun cliente trovato.",
                    FontSize = 13, TextColor = T.Muto, Margin = new Thickness(4, 8)
                });
                return;
            }
            foreach (var c in l) _clienti.Add(RigaCliente(c));
        }

        private View RigaCliente(Cliente c)
        {
            bool sel = _cliente != null && _cliente.Id > 0 && _cliente.Id == c.Id;
            var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, Padding = new Thickness(12, 7), RowSpacing = 0 };
            g.Add(new Label { Text = c.Nome.ToUpperInvariant(), FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = sel ? Colors.White : T.Testo, LineBreakMode = LineBreakMode.TailTruncation }, 0, 0);
            g.Add(new Label { Text = c.Telefono, FontSize = 13, TextColor = sel ? Colors.White : T.Muto, VerticalOptions = LayoutOptions.Center }, 1, 0);
            string sotto = string.Join(" · ", new[] { c.IndirizzoCompleto, c.Ordini > 0 ? $"{c.Ordini} ordini" : "" }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (sotto.Length > 0)
            {
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var l = new Label { Text = sotto, FontSize = 12, TextColor = sel ? Ui.C("#E3F2FD") : T.Muto, LineBreakMode = LineBreakMode.TailTruncation };
                g.Add(l, 0, 1);
                Grid.SetColumnSpan(l, 2);
            }
            var b = new Border
            {
                BackgroundColor = sel ? Ui.C("#1E88E5") : T.Tasto, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = g
            };
            Ui.Tocco(b, () => { _cliente = c; DisegnaScelto(); Cerca(); _errore.IsVisible = false; });
            return b;
        }

        /// <summary>Riquadro del cliente scelto (con indirizzo per la consegna) o invito a sceglierlo.</summary>
        private void DisegnaScelto()
        {
            _scheda.Text = _cliente != null && _cliente.Id > 0 ? "✏️  MODIFICA SCHEDA" : "✏️  NUOVO CLIENTE";
            if (_cliente == null)
            {
                _scelto.Content = new Label { Text = "Nessun cliente scelto", FontSize = 13, TextColor = T.Muto, Margin = new Thickness(4, 0) };
                return;
            }
            var v = new VerticalStackLayout { Spacing = 1 };
            v.Add(new Label
            {
                FormattedText = new FormattedString
                {
                    Spans =
                    {
                        new Span { Text = _cliente.Nome.ToUpperInvariant(), FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = T.Testo },
                        new Span { Text = _cliente.Id > 0 ? "" : "   (non in archivio)", FontSize = 12, TextColor = T.Muto }
                    }
                }
            });
            string riga2 = string.Join(" · ", new[] { _d.Consegna ? _cliente.IndirizzoCompleto : "", _cliente.Telefono }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (riga2.Length > 0) v.Add(new Label { Text = riga2, FontSize = 13, TextColor = T.Testo });
            if (_d.Consegna && !string.IsNullOrWhiteSpace(_cliente.DettagliIndirizzo)) v.Add(new Label { Text = _cliente.DettagliIndirizzo, FontSize = 12, TextColor = T.Muto });
            if (!string.IsNullOrWhiteSpace(_cliente.Note)) v.Add(new Label { Text = $"📝 {_cliente.Note}", FontSize = 12, TextColor = Ui.C("#F57C00") });
            _scelto.Content = new Border
            {
                BackgroundColor = Ui.C(StilePagine.Scuro ? (_d.Consegna ? "#1C3A52" : "#3E3330") : (_d.Consegna ? "#E3F2FD" : "#EFEBE9")),
                Stroke = new SolidColorBrush(Ui.C(_d.Consegna ? "#1E88E5" : "#8D6E63")), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 10 },
                Padding = new Thickness(12, 8), Content = v
            };
        }

        /// <summary>👤 SOLO NOME (ritiro): nome senza scheda. Per la consegna serve l'indirizzo: scheda senza salvarla.</summary>
        private async Task SoloNomeAsync()
        {
            if (_d.Consegna)
            {
                var temp = await ClienteBox.Mostra(_cliente != null && _cliente.Id == 0 ? _cliente : new Cliente(), true, salva: false);
                if (temp == null) return;
                temp.Id = 0;
                _cliente = temp;
            }
            else
            {
                var nome = await TestoBox.Chiedi("👤 NOME CLIENTE\nSolo per questo ordine (non salvato)", _cliente?.Id == 0 ? _cliente.Nome : "", 40);
                if (string.IsNullOrWhiteSpace(nome)) return;
                _cliente = new Cliente { Nome = nome.Trim() };
            }
            DisegnaScelto();
            Cerca();
            _errore.IsVisible = false;
        }

        /// <summary>✏️ Scheda cliente: nuova (con il testo cercato come nome o telefono) o quella del cliente scelto.</summary>
        private async Task SchedaAsync()
        {
            Cliente base_;
            if (_cliente != null && _cliente.Id > 0) base_ = _cliente;
            else
            {
                string t = (_cerca.Text ?? "").Trim();
                bool numero = t.Length > 0 && t.All(ch => char.IsDigit(ch) || ch == ' ' || ch == '+');
                base_ = _cliente?.Id == 0 ? _cliente.Copia() : new Cliente { Nome = numero ? "" : t, Telefono = numero ? t : "" };
            }
            var c = await ClienteBox.Mostra(base_, _d.Consegna, salva: true);
            if (c == null) return;
            _cliente = c;
            DisegnaScelto();
            Cerca();
            _errore.IsVisible = false;
        }

        // ══════════════ CONFERMA ══════════════

        private bool _conferma;

        private async Task ConfermaAsync()
        {
            if (_conferma) return;
            _conferma = true;
            try
            {
                await Ui.ChiudiTastieraAsync(this);
                string errore = null;
                if (_cliente == null || string.IsNullOrWhiteSpace(_cliente.Nome)) errore = "Scegli il cliente (o usa SOLO NOME).";
                else if (_cliente.Id > 0 || _d.Consegna)
                {
                    var mancanti = ConfigAsporto.ElencoCampi.Where(c => Cfg.Obbligatorio(c.chiave, _d.Consegna) && string.IsNullOrWhiteSpace(_cliente.Valore(c.chiave)))
                                                            .Select(c => c.nome.ToLowerInvariant()).ToList();
                    if (mancanti.Count > 0) errore = $"Nella scheda del cliente manca: {string.Join(", ", mancanti)}.\nApri la scheda e completala.";
                }
                bool serveOrario = _cliente?.Id > 0 || _d.Consegna || Cfg.ChiediOrarioSoloNome;
                if (errore == null && serveOrario && _orario == null) errore = "Scegli l'orario.";
                if (errore != null) { _errore.Text = errore; _errore.IsVisible = true; return; }

                var r = _d.Copia();
                string dettagli = r.Dettagli;
                r.DaCliente(_cliente);
                if (ReferenceEquals(_cliente, _clienteIniziale) && string.IsNullOrEmpty(r.Dettagli)) r.Dettagli = dettagli;
                r.Orario = _orario;
                r.NotaOrdine = (_nota.Text ?? "").Trim();
                r.Completo = true;
                Chiudi(r);
            }
            finally { _conferma = false; }
        }

        public override async void Indietro() { await Ui.ChiudiTastieraAsync(this); Chiudi(null); }

        private static Border Riquadro(View v) => new Border
        {
            BackgroundColor = T.Campo, Stroke = new SolidColorBrush(T.Bordo), StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 }, Padding = new Thickness(10, 0), Content = v
        };

        /// <summary>Maschera dell'ordine: null = annullata.</summary>
        public static Task<DatiAsporto> Chiedi(DatiAsporto dati, long tavoloId) => Dialogo.Mostra(new AsportoBox(dati, tavoloId));
    }

    internal static class EstensioniVista
    {
        /// <summary>Aggiunge una vista in una colonna della griglia e restituisce la griglia (costruzione in linea).</summary>
        public static Grid Con(this Grid g, View v, int colonna) { g.Add(v, colonna, 0); return g; }

        /// <summary>Restituisce la vista e la salva in una variabile (costruzione in linea).</summary>
        public static T Salva<T>(this T v, out T variabile) where T : View { variabile = v; return v; }
    }
}
