using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Sale;

namespace PosTouch.App.Dialoghi
{
    /// <summary>
    /// Scheda cliente dell'asporto: nome e i campi scelti in Impostazioni (nascosti, facoltativi, obbligatori).
    /// Con <c>salva</c> la scheda va nell'archivio clienti; senza, vale solo per questo ordine. null = annullato.
    /// </summary>
    public class ClienteBox : DialogoBase<Cliente>
    {
        private readonly Cliente _c;
        private readonly bool _consegna, _salva;
        private readonly Entry _nome;
        private readonly Dictionary<string, Entry> _campi = new Dictionary<string, Entry>();
        private readonly Label _errore;

        private static ConfigAsporto Cfg => ContestoCassa.Impostazioni.Sale.Asporto ?? new ConfigAsporto();

        public ClienteBox(Cliente cliente, bool consegna, bool salva)
        {
            _c = cliente?.Copia() ?? new Cliente();
            _consegna = consegna;
            _salva = salva;
            var t = StileFinestre.T;

            string titolo = !salva ? "CLIENTE SOLO PER QUESTO ORDINE" : _c.Id > 0 ? "SCHEDA CLIENTE" : "NUOVO CLIENTE";
            string dettaglio = !salva ? "I dati non vengono salvati nell'archivio" : _c.Ordini > 0 ? $"{_c.Ordini} ordini" + (_c.UltimoOrdine.HasValue ? $", ultimo il {_c.UltimoOrdine:dd/MM/yy}" : "") : "Campi con * obbligatori" + (consegna ? " per la consegna" : "");
            // altezza fissa (ridotta con la tastiera aperta): i campi scorrono, intestazione e tasti restano sempre visibili
            var corpo = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, RowSpacing = 12 };
            corpo.Add(StileFinestre.Intestazione(StileFinestre.IcoPersona, titolo, dettaglio, () => Indietro()), 0, 0);

            var griglia = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 12, RowSpacing = 8 };
            _nome = Campo(_c.Nome, Keyboard.Text);
            int riga = 0, col = 0;
            void Metti(string etichetta, bool obbligatorio, Entry e, bool largo = false)
            {
                if (largo && col == 1) { riga++; col = 0; }
                if (griglia.RowDefinitions.Count <= riga) griglia.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var v = new VerticalStackLayout { Spacing = 2 };
                v.Add(new Label { Text = etichetta.ToUpperInvariant() + (obbligatorio ? " *" : ""), FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = t.Muto });
                v.Add(Riquadro(e));
                griglia.Add(v, col, riga);
                if (largo) { Grid.SetColumnSpan(v, 2); riga++; col = 0; }
                else if (++col == 2) { col = 0; riga++; }
            }
            Metti("Nome e cognome", true, _nome, largo: true);
            foreach (var (chiave, nome, _) in ConfigAsporto.ElencoCampi)
            {
                var modo = Cfg.Modo(chiave);
                if (modo == ModoCampo.Nascosto && string.IsNullOrWhiteSpace(_c.Valore(chiave))) continue;
                bool tel = chiave is ConfigAsporto.CampoTelefono or ConfigAsporto.CampoTelefono2;
                var e = Campo(_c.Valore(chiave), tel ? Keyboard.Telephone : chiave == ConfigAsporto.CampoEmail ? Keyboard.Email : Keyboard.Text);
                _campi[chiave] = e;
                Metti(nome, Cfg.Obbligatorio(chiave, consegna), e, largo: chiave is ConfigAsporto.CampoVia or ConfigAsporto.CampoNote);
            }
            var scorri = new ScrollView { Content = griglia };
            corpo.Add(scorri, 0, 1);
            // Invio passa al campo dopo (nell'ordine a video); sull'ultimo conferma
            var ordine = new List<Entry> { _nome };
            foreach (var (chiave, _, _) in ConfigAsporto.ElencoCampi) if (_campi.TryGetValue(chiave, out var ce)) ordine.Add(ce);
            for (int i = 0; i < ordine.Count; i++)
            {
                var corrente = ordine[i];
                var dopo = i + 1 < ordine.Count ? ordine[i + 1] : null;
                corrente.ReturnType = dopo != null ? ReturnType.Next : ReturnType.Done;
                corrente.Completed += async (s, a) => { if (dopo != null) dopo.Focus(); else await ConfermaAsync(); };
            }
            // il campo toccato resta in vista sopra la tastiera
            foreach (var e in _campi.Values.Prepend(_nome))
                e.Focused += (s, a) => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), async () =>
                {
                    try { await scorri.ScrollToAsync((Element)s, ScrollToPosition.MakeVisible, true); } catch { }
                });

            _errore = new Label { FontSize = 13, TextColor = Ui.C("#D32F2F"), IsVisible = false };
            corpo.Add(_errore, 0, 2);
            corpo.Add(StileFinestre.Azioni(StileFinestre.TastoSecondario("ANNULLA", (s, e) => Indietro()),
                                           StileFinestre.TastoPrincipale(salva ? "SALVA" : "OK", async (s, e) => await ConfermaAsync())), 0, 3);
            var riquadro = StileFinestre.Scheda(corpo, 18);
            riquadro.VerticalOptions = LayoutOptions.Start;
            riquadro.Margin = new Thickness(0, 16, 0, 0);
            Content = riquadro;
            Dimensiona(riquadro, 760, 600);
            if (string.IsNullOrWhiteSpace(_c.Nome)) Loaded += (s, e) => _nome.Focus();
        }

        private static Entry Campo(string valore, Keyboard tastiera)
        {
            var t = StileFinestre.T;
            return new Entry { Text = valore ?? "", FontSize = 17, Keyboard = tastiera, TextColor = t.Testo, BackgroundColor = Colors.Transparent, MaxLength = 120 };
        }

        private static Border Riquadro(View v)
        {
            var t = StileFinestre.T;
            return new Border
            {
                BackgroundColor = t.Campo, Stroke = new SolidColorBrush(t.Bordo), StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 10 }, Padding = new Thickness(10, 0), Content = v
            };
        }

        private bool _conferma;

        private async Task ConfermaAsync()
        {
            if (_conferma) return;
            _conferma = true;
            try
            {
                await Ui.ChiudiTastieraAsync(this);
                _c.Nome = (_nome.Text ?? "").Trim();
                foreach (var kv in _campi) _c.Imposta(kv.Key, kv.Value.Text);
                var mancanti = new List<string>();
                if (_c.Nome.Length == 0) mancanti.Add("nome");
                foreach (var (chiave, nome, _) in ConfigAsporto.ElencoCampi)
                    if (Cfg.Obbligatorio(chiave, _consegna) && string.IsNullOrWhiteSpace(_c.Valore(chiave))) mancanti.Add(nome.ToLowerInvariant());
                if (mancanti.Count > 0)
                {
                    _errore.Text = "Manca: " + string.Join(", ", mancanti);
                    _errore.IsVisible = true;
                    return;
                }
                if (_salva && _c.Id == 0)
                {
                    // scheda nuova con un telefono già in archivio: quasi sempre è lo stesso cliente scritto in un altro modo
                    try
                    {
                        static string Cifre(string x) => new string((x ?? "").Where(char.IsDigit).ToArray());
                        string tel = Cifre(_c.Telefono);
                        if (tel.Length >= 6)
                        {
                            var gia = ContestoCassa.Tavoli.CercaClienti(tel, 20).FirstOrDefault(x => Cifre(x.Telefono) == tel || Cifre(x.Telefono2) == tel);
                            if (gia != null)
                            {
                                if (await MessaggioBox.Domanda("CLIENTE GIÀ IN ARCHIVIO", $"Con il telefono {_c.Telefono} c'è già:\n{gia.Nome}\n{gia.IndirizzoCompleto}\n\nUsare quella scheda?"))
                                { Chiudi(gia); return; }
                            }
                        }
                    }
                    catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Controllo telefono doppio: {ex.Message}"); }
                }
                if (_salva)
                {
                    try { ContestoCassa.Tavoli.SalvaCliente(_c); }
                    catch (Exception ex) { await MessaggioBox.Errore("CLIENTE", $"Scheda non salvata:\n{ex.Message}"); return; }
                }
                Chiudi(_c);
            }
            finally { _conferma = false; }
        }

        public override async void Indietro() { await Ui.ChiudiTastieraAsync(this); Chiudi(null); }

        public static Task<Cliente> Mostra(Cliente cliente, bool consegna, bool salva = true) => Dialogo.Mostra(new ClienteBox(cliente, consegna, salva));
    }
}
