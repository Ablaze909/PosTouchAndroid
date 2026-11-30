using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Sale;

namespace PosTouch.App.Dialoghi
{
    /// <summary>
    /// Maschera dell'ordine da asporto in due passi leggeri:
    /// 1) CLIENTE: un solo campo (nome o telefono), clienti trovati sotto, 👤 = solo nome (anche Invio), ✏️ = nuova scheda;
    /// 2) ORARIO (solo se serve): orario proposto in grande da confermare con un tocco, fasce per cambiarlo, nota.
    /// Il pagamento NON si sceglie qui. Restituisce i dati confermati (Completo = true) o null se annullata.
    /// </summary>
    public partial class AsportoBox : DialogoBase<DatiAsporto>
    {
        private const int MaxRighe = 6;

        private readonly DatiAsporto _d;
        private readonly long _tavoloId;
        private Cliente _cliente;
        /// <summary>Cliente "solo nome" dell'ordine in modifica: se resta lui, scala/piano/citofono restano quelli dell'ordine.</summary>
        private readonly Cliente _clienteIniziale;

        private readonly ContentView _passo = new ContentView();
        private readonly Label _titolo = new Label { FontSize = 17, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.TailTruncation };
        private readonly Label _dettaglio = new Label { FontSize = 13, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
        private readonly Label _icona = new Label { FontFamily = StileFinestre.FontIcone, FontSize = 22, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        private View _passo1;
        private bool _inPasso2;
        private Border _riquadro;
        private Border _tipoRiquadro;

        private static ConfigSale CfgSale => ContestoCassa.Impostazioni.Sale;
        private static ConfigAsporto Cfg => CfgSale.Asporto ?? new ConfigAsporto();
        private static Tavolozza T => StileFinestre.T;
        private string ColoreTipo => _d.Consegna ? "#1E88E5" : "#8D6E63";

        /// <param name="dati">Dati di partenza (nuovo: solo il tipo; modifica: quelli dell'ordine).</param>
        /// <param name="tavoloId">Ordine in modifica (non conta nella sua fascia), 0 se nuovo.</param>
        public AsportoBox(DatiAsporto dati, long tavoloId)
        {
            var swApri = System.Diagnostics.Stopwatch.StartNew();
            Dispatcher?.DispatchDelayed(TimeSpan.FromMilliseconds(1), () =>
                PosTouch.Core.Diagnostica.LogManager.Info($"⏱ ASPORTO SCHEDA CLIENTE a schermo: {swApri.ElapsedMilliseconds} ms"));
            _d = dati?.Copia() ?? new DatiAsporto();
            if (!Cfg.AbilitaConsegna && tavoloId == 0) _d.Consegna = false;   // un ordine già fatto non cambia tipo da solo
            _tavoloId = tavoloId;
            if (_d.ClienteId > 0)
            {
                try { _cliente = ContestoCassa.Tavoli.LeggiCliente(_d.ClienteId); } catch { _cliente = null; }
            }
            if (_cliente == null && !string.IsNullOrWhiteSpace(_d.Nome))   // "solo nome" o cliente tolto dall'archivio
                _cliente = _clienteIniziale = new Cliente { Nome = _d.Nome, Telefono = _d.Telefono, Via = Cliente.DividiIndirizzo(_d.Indirizzo).via, Comune = Cliente.DividiIndirizzo(_d.Indirizzo).comune, Note = _d.NotaCliente };

            var t = T;
            _titolo.TextColor = t.Testo;
            _dettaglio.TextColor = t.Muto;
            _icona.TextColor = t.Icona;
            var testa = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10 };
            testa.Add(new Border
            {
                WidthRequest = 38, HeightRequest = 38, BackgroundColor = t.Secondario, StrokeThickness = 0, VerticalOptions = LayoutOptions.Center,
                StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = _icona
            }, 0, 0);
            testa.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 1, Children = { _titolo, _dettaglio } }, 1, 0);
            var x = new Button { Text = StileFinestre.IcoChiudi, FontFamily = StileFinestre.FontIcone, FontSize = 22, TextColor = t.Muto, BackgroundColor = Colors.Transparent,
                                 WidthRequest = 44, HeightRequest = 44, Padding = 0, CornerRadius = 10, VerticalOptions = LayoutOptions.Center };
            x.Clicked += async (s, e) => { await Ui.ChiudiTastieraAsync(this); Chiudi(null); };
            testa.Add(x, 2, 0);

            // altezza fissa (ridotta se lo schermo è piccolo o c'è la tastiera): l'elenco al centro scorre, niente si sovrappone
            var corpo = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, RowSpacing = 12 };
            corpo.Add(testa, 0, 0);
            corpo.Add(_passo, 0, 1);
            _riquadro = StileFinestre.Scheda(corpo, 18);
            // in alto: sotto si apre la tastiera di Android
            _riquadro.VerticalOptions = LayoutOptions.Start;
            _riquadro.Margin = new Thickness(0, 12, 0, 0);
            Content = _riquadro;

            MostraPasso1();
            // tastiera aperta: via selettore e sottotitolo, così restano in vista più clienti
            // solo a finestra mostrata: un dialogo rifiutato (doppio tocco) non resta agganciato alla tastiera
            Loaded += (s, e) => { TastieraSchermo.Cambiata -= AdattaTastiera; TastieraSchermo.Cambiata += AdattaTastiera; };
            Unloaded += (s, e) => TastieraSchermo.Cambiata -= AdattaTastiera;
            AdattaTastiera();
            // la tastiera NON si apre da sola (salita della tastiera + rimpaginazione proprio mentre la scheda compare:
            // sembrava lenta): si apre toccando il campo del cliente.
            // Comparsa morbida (0,12 s): il disegno della scheda non si vede "a pezzi"
            _riquadro.Opacity = 0;
            Loaded += (s, e) => Dissolvenza(_riquadro);
        }

        /// <summary>Dissolvenza breve in entrata; comunque visibile entro 0,4 s (animazioni di Android spente o interrotte).</summary>
        private void Dissolvenza(VisualElement v)
        {
            try
            {
                v.Opacity = 0;
                _ = v.FadeTo(1, 120, Easing.CubicOut);
                Dispatcher?.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => v.Opacity = 1);
            }
            catch { v.Opacity = 1; }
        }

        private void AdattaTastiera()
        {
            bool aperta = TastieraSchermo.Altezza > 0;
            if (!aperta) _mostraFasce?.Invoke();
            _dettaglio.IsVisible = !aperta;
            if (_tipoRiquadro != null) _tipoRiquadro.IsVisible = !aperta;
            _riquadro.Margin = new Thickness(0, aperta ? 4 : 12, 0, 0);
        }

        /// <summary>L'orario va chiesto? Sempre con cliente in archivio o consegna; con "solo nome" dipende dall'impostazione.</summary>
        private bool OrarioRichiesto => _cliente?.Id > 0 || _d.Consegna || Cfg.ChiediOrarioSoloNome || _d.Orario.HasValue;

        // ══════════════ PASSO 1: CLIENTE ══════════════

        private Entry _campo;
        private readonly Grid _tipo = new Grid { ColumnSpacing = 0, HeightRequest = 40 };
        private readonly ContentView _attuale = new ContentView();
        private readonly Label _etichettaTrovati = new Label { FontSize = 12, FontAttributes = FontAttributes.Bold };
        private readonly List<(Border riquadro, Label nome, Label telefono, Label sotto)> _righe = new();
        private List<Cliente> _trovati = new List<Cliente>();
        private Button _omino;
        private Label _errore1;
        private IDispatcherTimer _timerCerca;
        private int _ricerca;

        private void MostraPasso1()
        {
            _inPasso2 = false;
            _passo1 ??= CostruisciPasso1();
            _icona.Text = StileFinestre.IcoPersona;
            AggiornaTitolo();
            DisegnaAttuale();
            bool cambio = _passo.Content != null && _passo.Content != _passo1;
            _passo.Content = _passo1;
            if (cambio) Dissolvenza(_passo);
            _errore1.IsVisible = false;
            Dimensiona(_riquadro, 680, 560);
        }

        private void AggiornaTitolo()
        {
            if (_inPasso2)
            {
                _titolo.Text = _d.Consegna ? "ORARIO DI CONSEGNA" : "ORARIO DI RITIRO";
                _dettaglio.Text = string.Join(" · ", new[] { _cliente?.Nome?.ToUpperInvariant(), _d.Consegna ? _cliente?.IndirizzoCompleto : _cliente?.Telefono }
                                                     .Where(s => !string.IsNullOrWhiteSpace(s)));
                return;
            }
            _titolo.Text = _tavoloId > 0 ? "CLIENTE DELL'ORDINE" : _d.Consegna ? "NUOVA CONSEGNA" : "NUOVO RITIRO";
            _dettaglio.Text = _d.Consegna ? "Scrivi nome o telefono e scegli il cliente, oppure ✏️ per una scheda nuova"
                                          : "Scrivi nome o telefono · 👤 o Invio = solo nome, senza scheda";
        }

        private View CostruisciPasso1()
        {
            var t = T;
            var v = new Grid
            {
                RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
                RowSpacing = 10
            };
            if (Cfg.AbilitaConsegna)
            {
                DisegnaTipo();
                _tipoRiquadro = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = _tipo };
                v.Add(_tipoRiquadro, 0, 0);
            }

            _campo = new Entry
            {
                Placeholder = "Nome o telefono del cliente", FontSize = 20, TextColor = t.Testo, PlaceholderColor = t.Muto,
                BackgroundColor = Colors.Transparent, ReturnType = ReturnType.Done, MaxLength = 40,
                IsTextPredictionEnabled = false, IsSpellCheckEnabled = false
            };
            _campo.TextChanged += (s, e) => ProgrammaRicerca();
            _campo.Completed += async (s, e) => await OminoAsync();
            _omino = new Button
            {
                Text = StileFinestre.IcoPersona, FontFamily = StileFinestre.FontIcone, FontSize = 28, TextColor = Colors.White,
                BackgroundColor = Ui.C(ColoreTipo), CornerRadius = 12, Padding = 0, HeightRequest = 52, WidthRequest = 64
            };
            SemanticProperties.SetDescription(_omino, "Solo nome");
            _omino.Clicked += async (s, e) => await OminoAsync();
            var scheda = StileFinestre.TastoIcona(StileFinestre.IcoMatita, "Nuovo cliente", async (s, e) => await NuovaSchedaAsync(), 52);
            scheda.WidthRequest = 64;
            var riga = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 8 };
            riga.Add(new Border
            {
                BackgroundColor = t.Campo, Stroke = new SolidColorBrush(Ui.C("#00897B")), StrokeThickness = 2,
                StrokeShape = new RoundRectangle { CornerRadius = 12 }, Padding = new Thickness(10, 0), HeightRequest = 52, Content = _campo
            }, 0, 0);
            riga.Add(_omino, 1, 0);
            riga.Add(scheda, 2, 0);
            v.Add(riga, 0, 1);
            v.Add(_attuale, 0, 2);

            _etichettaTrovati.TextColor = t.Muto;
            v.Add(_etichettaTrovati, 0, 3);
            // clienti su due colonne: con la tastiera aperta se ne vedono di più
            var lista = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 6, RowSpacing = 6 };
            for (int i = 0; i < (MaxRighe + 1) / 2; i++) lista.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int i = 0; i < MaxRighe; i++)
            {
                int k = i;
                var nome = new Label { FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = t.Testo, LineBreakMode = LineBreakMode.TailTruncation };
                var tel = new Label { FontSize = 13, TextColor = t.Muto, VerticalOptions = LayoutOptions.Center };
                var sotto = new Label { FontSize = 12, TextColor = t.Muto, LineBreakMode = LineBreakMode.TailTruncation };
                var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) }, Padding = new Thickness(10, 5), ColumnSpacing = 6 };
                g.Add(nome, 0, 0); g.Add(tel, 1, 0); g.Add(sotto, 0, 1); Grid.SetColumnSpan(sotto, 2);
                var b = new Border { BackgroundColor = t.Tasto, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = g, IsVisible = false };
                Ui.Tocco(b, async () => await ScegliTrovatoAsync(k));
                _righe.Add((b, nome, tel, sotto));
                lista.Add(b, i % 2, i / 2);
            }
            v.Add(new ScrollView { Content = lista }, 0, 4);
            _errore1 = new Label { FontSize = 13, TextColor = Ui.C("#D32F2F"), IsVisible = false, LineBreakMode = LineBreakMode.WordWrap };
            v.Add(_errore1, 0, 5);
            Cerca();
            return v;
        }

        private void DisegnaTipo()
        {
            _tipo.Children.Clear();
            _tipo.ColumnDefinitions.Clear();
            foreach (bool consegna in new[] { false, true })
            {
                bool on = _d.Consegna == consegna;
                var b = new Button
                {
                    Text = consegna ? "🛵  CONSEGNA" : "🚶  RITIRO", FontSize = 15, FontAttributes = FontAttributes.Bold, HeightRequest = 40,
                    BackgroundColor = on ? Ui.C(consegna ? "#1E88E5" : "#8D6E63") : T.Secondario, TextColor = on ? Colors.White : T.SecondarioTesto,
                    CornerRadius = 0, Padding = 0
                };
                b.Clicked += (s, e) =>
                {
                    if (_d.Consegna == consegna) return;
                    _d.Consegna = consegna;
                    DisegnaTipo();
                    AggiornaTitolo();
                    DisegnaAttuale();
                    if (_omino != null) _omino.BackgroundColor = Ui.C(ColoreTipo);
                    _errore1.IsVisible = false;
                };
                _tipo.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                _tipo.Add(b, consegna ? 1 : 0, 0);
            }
        }

        /// <summary>Ordine in modifica: il cliente attuale, da tenere con un tocco.</summary>
        private void DisegnaAttuale()
        {
            if (_cliente == null) { _attuale.Content = null; return; }
            var t = T;
            var v = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
            v.Add(new Label { Text = _cliente.Nome.ToUpperInvariant() + (_cliente.Id > 0 ? "" : "   (solo nome)"), FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = t.Testo, LineBreakMode = LineBreakMode.TailTruncation });
            string sotto = string.Join(" · ", new[] { _d.Consegna ? _cliente.IndirizzoCompleto : "", _cliente.Telefono }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (sotto.Length > 0) v.Add(new Label { Text = sotto, FontSize = 12, TextColor = t.Muto, LineBreakMode = LineBreakMode.TailTruncation });
            var avanti = StileFinestre.TastoPrincipale("CONTINUA  ›", async (s, e) => await AvantiAsync(), Ui.C(ColoreTipo), 44);
            avanti.Padding = new Thickness(14, 0);
            var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10 };
            g.Add(v, 0, 0); g.Add(avanti, 1, 0);
            _attuale.Content = new Border
            {
                BackgroundColor = t.Tasto, Stroke = new SolidColorBrush(Ui.C(ColoreTipo)), StrokeThickness = 2,
                StrokeShape = new RoundRectangle { CornerRadius = 12 }, Padding = new Thickness(12, 6), Content = g
            };
        }

        // ── ricerca: righe già pronte, si cambiano solo i testi (niente ricostruzioni a ogni lettera) ──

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
            if (_errore1 != null) _errore1.IsVisible = false;
        }

        private async void Cerca()
        {
            int n = ++_ricerca;
            string testo = _campo?.Text ?? "";
            List<Cliente> l;
            try { l = await Task.Run(() => ContestoCassa.Tavoli.CercaClienti(testo, MaxRighe)); }
            catch (Exception ex) { l = new List<Cliente>(); PosTouch.Core.Diagnostica.LogManager.Error($"Ricerca clienti: {ex.Message}"); }
            if (n != _ricerca) return;   // nel frattempo si è scritto altro
            _trovati = l;
            _etichettaTrovati.Text = l.Count == 0 ? (string.IsNullOrWhiteSpace(testo) ? "" : "NESSUN CLIENTE IN ARCHIVIO CON QUESTO NOME")
                                   : string.IsNullOrWhiteSpace(testo) ? "CLIENTI RECENTI" : "CLIENTI TROVATI";
            _etichettaTrovati.IsVisible = _etichettaTrovati.Text.Length > 0;
            for (int i = 0; i < _righe.Count; i++)
            {
                var r = _righe[i];
                if (i >= l.Count) { r.riquadro.IsVisible = false; continue; }
                var c = l[i];
                r.nome.Text = c.Nome.ToUpperInvariant();
                r.telefono.Text = c.Telefono;
                string sotto = string.Join(" · ", new[] { c.IndirizzoCompleto, c.Ordini > 0 ? $"{c.Ordini} ordini" : "" }.Where(x => !string.IsNullOrWhiteSpace(x)));
                r.sotto.Text = sotto;
                r.sotto.IsVisible = sotto.Length > 0;
                r.riquadro.IsVisible = true;
            }
        }

        private async Task ScegliTrovatoAsync(int i)
        {
            if (i >= _trovati.Count) return;
            var c = _trovati[i];
            // consegna: la scheda deve avere i campi obbligatori (indirizzo…), altrimenti si completa adesso
            if (Mancanti(c).Count > 0)
            {
                await Ui.ChiudiTastieraAsync(this);
                c = await ClienteBox.Mostra(c, _d.Consegna, salva: true);
                if (c == null) return;
            }
            _cliente = c;
            await AvantiAsync();
        }

        private List<string> Mancanti(Cliente c) => ConfigAsporto.ElencoCampi
            .Where(x => Cfg.Obbligatorio(x.chiave, _d.Consegna) && string.IsNullOrWhiteSpace(c.Valore(x.chiave))).Select(x => x.nome.ToLowerInvariant()).ToList();

        /// <summary>Testo scritto: telefono (solo cifre) o nome.</summary>
        private (string nome, string telefono) Scritto()
        {
            string s = (_campo?.Text ?? "").Trim();
            bool numero = s.Length > 0 && s.All(ch => char.IsDigit(ch) || ch == ' ' || ch == '+' || ch == '/' || ch == '-' || ch == '.');   // anche 333-1234567
            return numero ? ("", s) : (s, "");
        }

        /// <summary>👤 / Invio: ritiro = solo nome, senza scheda; consegna = scheda (serve l'indirizzo) col nome già scritto.</summary>
        private async Task OminoAsync()
        {
            var (nome, telefono) = Scritto();
            // Invio con un cliente in archivio che corrisponde esattamente (stesso nome o stesso telefono): si sceglie quello,
            // invece di creare un doppione o un "solo nome"
            string testo = (_campo?.Text ?? "").Trim();
            // campo vuoto con un cliente già scelto (ordine in modifica): Invio = CONTINUA con quello (prima apriva una scheda nuova)
            if (testo.Length == 0 && _cliente != null) { await AvantiAsync(); return; }
            if (testo.Length > 0)
            {
                try
                {
                    var l = await Task.Run(() => ContestoCassa.Tavoli.CercaClienti(testo, MaxRighe));
                    static string Cifre(string x) => new string((x ?? "").Where(char.IsDigit).ToArray());
                    var esatti = l.Where(c => nome.Length > 0 ? string.Equals((c.Nome ?? "").Trim(), nome, StringComparison.OrdinalIgnoreCase)
                                                              : Cifre(c.Telefono).Length > 0 && Cifre(c.Telefono) == Cifre(telefono)).ToList();
                    if (esatti.Count == 1)
                    {
                        _trovati = l;
                        await ScegliTrovatoAsync(l.IndexOf(esatti[0]));
                        return;
                    }
                    if (esatti.Count > 1)
                    {
                        // omonimi (o stesso telefono): si sceglie quale, invece di crearne un altro uguale
                        var voci = esatti.Select(c => $"{c.Nome}\n{string.Join(" · ", new[] { c.Telefono, c.IndirizzoCompleto }.Where(x => !string.IsNullOrWhiteSpace(x)))}").ToList();
                        int k = await SceltaBox.Testi("QUALE CLIENTE?", voci, 1);
                        if (k < 0) return;
                        _trovati = l;
                        await ScegliTrovatoAsync(l.IndexOf(esatti[k]));
                        return;
                    }
                }
                catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Ricerca cliente con Invio: {ex.Message}"); }
            }
            if (_d.Consegna)
            {
                await NuovaSchedaAsync();
                return;
            }
            if (nome.Length == 0)
            {
                _errore1.Text = telefono.Length > 0 ? "Per il solo nome scrivi il nome (non il telefono)." : "Scrivi il nome del cliente.";
                _errore1.IsVisible = true;
                return;
            }
            _cliente = new Cliente { Nome = nome };
            await AvantiAsync();
        }

        /// <summary>✏️ Nuova scheda con quello che si è scritto (nome o telefono).</summary>
        private async Task NuovaSchedaAsync()
        {
            await Ui.ChiudiTastieraAsync(this);
            var (nome, telefono) = Scritto();
            var c = await ClienteBox.Mostra(new Cliente { Nome = nome, Telefono = telefono }, _d.Consegna, salva: true);
            if (c == null) return;
            _cliente = c;
            await AvantiAsync();
        }

        /// <summary>Cliente scelto: al passo dell'orario se serve, altrimenti dritti ai prodotti.</summary>
        private async Task AvantiAsync()
        {
            if (_cliente == null) return;
            // anche un "solo nome" passato a CONSEGNA: senza indirizzo il foglio uscirebbe vuoto
            if ((_cliente.Id > 0 || _d.Consegna) && Mancanti(_cliente).Count > 0)
            {
                var c = await ClienteBox.Mostra(_cliente, _d.Consegna, salva: true);
                if (c == null) return;
                _cliente = c;
            }
            await Ui.ChiudiTastieraAsync(this);
            if (!OrarioRichiesto) { Concludi(null, null); return; }
            MostraPasso2();
        }

        /// <summary>Dati finali dell'ordine.</summary>
        private void Concludi(DateTime? orario, string nota)
        {
            var r = _d.Copia();
            string dettagli = r.Dettagli;
            r.DaCliente(_cliente);
            if (ReferenceEquals(_cliente, _clienteIniziale) && string.IsNullOrEmpty(r.Dettagli)) r.Dettagli = dettagli;
            r.Orario = orario;
            if (nota != null) r.NotaOrdine = nota.Trim();
            r.Completo = true;
            Chiudi(r);
        }

        /// <summary>Tasto indietro di Android: dall'orario si torna al cliente, dal cliente si annulla.</summary>
        public override async void Indietro()
        {
            await Ui.ChiudiTastieraAsync(this);
            if (_inPasso2) { MostraPasso1(); return; }
            Chiudi(null);
        }

        /// <summary>Maschera dell'ordine: null = annullata.</summary>
        public static Task<DatiAsporto> Chiedi(DatiAsporto dati, long tavoloId) => Dialogo.Mostra(new AsportoBox(dati, tavoloId));
    }
}
