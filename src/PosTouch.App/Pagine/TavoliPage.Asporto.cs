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
    /// Tocco = apre l'ordine (si aggiunge come a un tavolo), dito tenuto = cosa ha ordinato.
    /// </summary>
    public partial class TavoliPage
    {
        public const string ColoreRitiro = "#8D6E63";
        public const string ColoreConsegna = "#1E88E5";

        private readonly Grid _vistaAsporto = new Grid { ColumnSpacing = 12, Margin = new Thickness(12, 8, 12, 10), IsVisible = false };
        private readonly HorizontalStackLayout _filtriAsporto = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, IsVisible = false };
        private readonly VerticalStackLayout _listaRitiri = new VerticalStackLayout { Spacing = 6 };
        private readonly VerticalStackLayout _listaConsegne = new VerticalStackLayout { Spacing = 6 };
        private readonly Label _titoloRitiri = new Label(), _titoloConsegne = new Label();
        private View _colonnaConsegne;
        private Button _tastoSospesi;
        private string _firmaAsporto;

        // filtri ricordati finché l'app è aperta
        private static int _ordine;          // 0 orario, 1 nome, 2 numero
        private static int _giorno;          // 0 oggi, 1 domani, 2 tutti
        private static bool _mostraPagati = true;

        private ConfigAsporto CfgAsporto => Cfg.Asporto ?? new ConfigAsporto();

        private void PreparaAsporto()
        {
            _vistaAsporto.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _vistaAsporto.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _vistaAsporto.Add(Colonna(false, _titoloRitiri, _listaRitiri), 0, 0);
            _colonnaConsegne = Colonna(true, _titoloConsegne, _listaConsegne);
            _vistaAsporto.Add(_colonnaConsegne, 1, 0);
            DisegnaFiltri();
        }

        /// <summary>Colonna: testata colorata con il conteggio, elenco che scorre, tasto NUOVO in fondo.</summary>
        private View Colonna(bool consegna, Label titolo, VerticalStackLayout lista)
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
            var g = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, RowSpacing = 8 };
            g.Add(testa, 0, 0);
            g.Add(new ScrollView { Content = lista }, 0, 1);
            g.Add(nuovo, 0, 2);
            return g;
        }

        // ══════════════ filtri ══════════════

        private void DisegnaFiltri()
        {
            _filtriAsporto.Children.Clear();
            _filtriAsporto.Add(Segmento(new[] { "ORARIO", "NOME", "N°" }, _ordine, i => _ordine = i));
            _filtriAsporto.Add(Segmento(new[] { "OGGI", "DOMANI", "TUTTI" }, _giorno, i => _giorno = i));
            var pagati = Ui.Tasto("✓ PAGATI", _mostraPagati ? "#546E7A" : "#FFFFFF", _mostraPagati ? "#FFFFFF" : "#546E7A", 13, 8, altezza: 34);
            pagati.BorderColor = Ui.C("#B0BEC5"); pagati.BorderWidth = 1; pagati.Padding = new Thickness(12, 0);
            pagati.Clicked += (s, e) => { _mostraPagati = !_mostraPagati; RinfrescaAsporto(); };
            _filtriAsporto.Add(pagati);
            // fattorini: consegne chiuse con i soldi ancora da saldare
            _tastoSospesi = Ui.Tasto("🛵 SOSPESI", TavoliPage.ColoreConsegna, "#FFFFFF", 13, 8, altezza: 34);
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
                var b = Ui.Tasto(voci[i], on ? "#37474F" : "#FFFFFF", on ? "#FFFFFF" : "#546E7A", 13, 0, altezza: 34);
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
            public TavoloAperto Tavolo;
            public OrdineAsporto Registro;
        }

        private List<VoceAsporto> VociAsporto()
        {
            var oggi = FasceAsporto.Giornata(Cfg, DateTime.Now);
            DateTime? giorno = _giorno == 0 ? oggi : _giorno == 1 ? oggi.AddDays(1) : null;
            bool NelGiorno(DateTime? orario, DateTime riserva) => giorno == null || FasceAsporto.Giornata(Cfg, orario ?? riserva) == giorno.Value;

            var errori = ContestoCassa.Tavoli.TavoliConErroreStampa();
            var l = new List<VoceAsporto>();
            foreach (var t in ContestoCassa.Tavoli.Aperti().Where(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato))
            {
                var a = t.Asporto ?? new DatiAsporto();
                if (!NelGiorno(a.Orario, t.Apertura)) continue;
                l.Add(new VoceAsporto
                {
                    TavoloId = t.Id, Numero = t.Numero, Consegna = a.Consegna, Orario = a.Orario,
                    Nome = string.IsNullOrWhiteSpace(a.Nome) ? "(cliente da inserire)" : a.Nome,
                    Sotto = a.Consegna ? (string.IsNullOrWhiteSpace(a.Indirizzo) ? "indirizzo da inserire" : a.Indirizzo) : a.Telefono,
                    TotaleCent = t.TotaleCent, DaComandare = t.DaComandare || t.StorniDaInviare, Preconto = t.Preconto,
                    ErroreStampa = errori.Contains($"{ConfigSale.SalaAsporto}:{t.Numero}"), Tavolo = t
                });
            }
            if (_mostraPagati)
            {
                var da = giorno ?? oggi.AddDays(-1);
                var a = giorno?.AddDays(1) ?? oggi.AddDays(7);
                foreach (var o in ContestoCassa.Tavoli.OrdiniAsporto(da.AddMinutes(Cfg.MinutiFineGiornata), a.AddMinutes(Cfg.MinutiFineGiornata)).Where(o => o.Pagato))
                    l.Add(new VoceAsporto
                    {
                        TavoloId = o.TavoloId, Numero = o.Numero, Consegna = o.Consegna, Orario = o.Orario, Nome = o.Nome,
                        Sotto = o.Consegna ? o.Indirizzo : o.Telefono, TotaleCent = o.TotaleCent, Pagato = true, Registro = o
                    });
            }
            // senza orario (cliente a fine ordine) in fondo; i pagati dopo gli aperti a parità di ordine
            var aperti = l.OrderBy(v => v.Pagato);
            return (_ordine == 1 ? aperti.ThenBy(v => v.Nome, StringComparer.CurrentCultureIgnoreCase).ThenBy(v => v.Orario ?? DateTime.MaxValue)
                    : _ordine == 2 ? aperti.ThenBy(v => v.Numero)
                    : aperti.ThenBy(v => v.Orario ?? DateTime.MaxValue).ThenBy(v => v.Numero)).ToList();
        }

        private void CostruisciAsporto()
        {
            var voci = VociAsporto();
            bool consegne = CfgAsporto.AbilitaConsegna || voci.Any(v => v.Consegna);
            // ogni 10 s: si ridisegna solo se cambia qualcosa
            string firma = $"{consegne}|{_ordine}|{_giorno}|{_mostraPagati}|" + string.Join(";", voci.Select(v =>
                $"{v.TavoloId}:{v.Consegna}:{v.Orario:HHmm}:{v.Nome}:{v.Sotto}:{v.TotaleCent}:{v.Pagato}:{v.DaComandare}:{v.Preconto}:{v.ErroreStampa}"));
            int ritiri = voci.Count(v => !v.Consegna && !v.Pagato), cons = voci.Count(v => v.Consegna && !v.Pagato);
            string giorno = _giorno == 0 ? "oggi" : _giorno == 1 ? "domani" : "tutti";
            _info.Text = consegne ? $"Asporto ({giorno}) — {ritiri} ritiri · {cons} consegne da evadere" : $"Asporto ({giorno}) — {ritiri} ritiri da evadere";
            AggiornaTastoSospesi();
            if (firma == _firmaAsporto) return;
            _firmaAsporto = firma;

            _colonnaConsegne.IsVisible = consegne;
            Grid.SetColumnSpan(_vistaAsporto.Children[0] as View, consegne ? 1 : 2);
            _titoloRitiri.Text = $"🚶  RITIRI   {ritiri}";
            _titoloConsegne.Text = $"🛵  CONSEGNE   {cons}";
            Riempi(_listaRitiri, voci.Where(v => !v.Consegna).ToList(), "Nessun ritiro");
            Riempi(_listaConsegne, voci.Where(v => v.Consegna).ToList(), "Nessuna consegna");
        }

        private void AggiornaTastoSospesi()
        {
            if (_tastoSospesi == null) return;
            _tastoSospesi.IsVisible = CfgAsporto.UsaFattorini;
            if (!_tastoSospesi.IsVisible) return;
            int totale = 0;
            try { totale = ContestoCassa.Tavoli.SospesiAperti().Sum(s => s.TotaleCent); } catch { }
            string testo = totale > 0 ? $"🛵 SOSPESI {Importi.Euro(totale)}" : "🛵 SOSPESI";
            if (_tastoSospesi.Text != testo) _tastoSospesi.Text = testo;
            _tastoSospesi.BackgroundColor = Ui.C(totale > 0 ? "#E65100" : TavoliPage.ColoreConsegna);
        }

        private void Riempi(VerticalStackLayout lista, List<VoceAsporto> voci, string vuoto)
        {
            lista.Children.Clear();
            if (voci.Count == 0)
            {
                lista.Add(new Label { Text = vuoto, FontSize = 14, TextColor = Ui.C("#90A4AE"), HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 24) });
                return;
            }
            foreach (var v in voci) lista.Add(SchedaAsporto(v));
        }

        /// <summary>Scheda compatta: striscia colorata, ORA, cliente e n°, indirizzo o telefono, stato, totale.</summary>
        private View SchedaAsporto(VoceAsporto v)
        {
            string colore = v.Consegna ? ColoreConsegna : ColoreRitiro;
            var g = new Grid
            {
                ColumnDefinitions = { new(new GridLength(6)), new(new GridLength(50)), new(new GridLength(66)), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
                ColumnSpacing = 10, HeightRequest = 56
            };
            g.Add(new BoxView { Color = Ui.C(colore) }, 0, 0);
            // numero dell'ordine ben visibile: è quello che si dice al cliente e che si cerca per riaprirlo
            g.Add(new Border
            {
                BackgroundColor = Ui.C(colore), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 },
                WidthRequest = 46, HeightRequest = 40, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(6, 0, 0, 0),
                Content = new Label { Text = v.Numero.ToString(), FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Colors.White,
                                      HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
            }, 1, 0);
            g.Add(new Label
            {
                Text = v.Orario?.ToString("HH:mm") ?? "--:--", FontSize = 19, FontAttributes = FontAttributes.Bold,
                TextColor = Ui.C(v.Orario.HasValue ? "#263238" : "#EF6C00"), VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center
            }, 2, 0);
            var testi = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 0 };
            testi.Add(new Label
            {
                FormattedText = new FormattedString
                {
                    Spans =
                    {
                        new Span { Text = v.Nome.ToUpperInvariant(), FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238") }
                    }
                },
                LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1
            });
            if (!string.IsNullOrWhiteSpace(v.Sotto))
                testi.Add(new Label { Text = v.Sotto, FontSize = 12, TextColor = Ui.C("#607D8B"), LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 });
            g.Add(testi, 3, 0);
            var stato = Stato(v);
            if (stato != null) g.Add(stato, 4, 0);
            g.Add(new Label
            {
                Text = $"€ {v.TotaleCent / 100m:N2}", FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238"),
                VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 12, 0)
            }, 5, 0);

            var b = new Border
            {
                BackgroundColor = Ui.C(v.Pagato ? "#F5F7F8" : "#FFFFFF"), Opacity = v.Pagato ? 0.65 : 1,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                Stroke = new SolidColorBrush(Ui.C(v.DaComandare ? "#FF6F00" : "#E0E6EA")), StrokeThickness = v.DaComandare ? 2 : 1,
                Content = g
            };
            Ui.Tocco(b, async () =>
            {
                if (Ui.ToccoDaIgnorare()) return;
                if (v.Pagato) await AnteprimaAsportoAsync(v);
                else await ApriAsportoAsync(v.Numero);
            });
            Ui.TenutoPremuto(b, () => _ = MenuAsportoAsync(v));
            return b;
        }

        private static View Stato(VoceAsporto v)
        {
            (string testo, string sfondo, string colore) s =
                v.ErroreStampa ? ("⚠ STAMPA", "#212121", "#FF8A80")
                : v.Pagato ? ("✓ PAGATO", "#E8F5E9", "#2E7D32")
                : v.DaComandare ? ("DA INVIARE", "#FFF3E0", "#E65100")
                : v.Preconto ? ("PRECONTO", "#FFF9C4", "#795548")
                : (null, null, null);
            if (s.testo == null) return null;
            return new Border
            {
                BackgroundColor = Ui.C(s.sfondo), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 6 },
                Padding = new Thickness(8, 3), VerticalOptions = LayoutOptions.Center,
                Content = new Label { Text = s.testo, FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = Ui.C(s.colore) }
            };
        }

        // ══════════════ azioni ══════════════

        /// <summary>Dito tenuto (o ordine già pagato): cliente e cosa ha ordinato.</summary>
        private static async Task AnteprimaAsportoAsync(VoceAsporto v)
        {
            var righe = new List<string>();
            var a = v.Tavolo?.Asporto;
            if (a != null)
            {
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Indirizzo)) righe.Add($"📍 {a.Indirizzo}");
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Dettagli)) righe.Add($"     {a.Dettagli}");
                if (!string.IsNullOrWhiteSpace(a.Telefono)) righe.Add($"📞 {a.Telefono}");
                if (!string.IsNullOrWhiteSpace(a.NotaCliente)) righe.Add($"📝 {a.NotaCliente}");
                if (!string.IsNullOrWhiteSpace(a.NotaOrdine)) righe.Add($"❗ {a.NotaOrdine}");
            }
            else if (v.Registro != null)
            {
                if (v.Consegna && !string.IsNullOrWhiteSpace(v.Registro.Indirizzo)) righe.Add($"📍 {v.Registro.Indirizzo}");
                if (!string.IsNullOrWhiteSpace(v.Registro.Telefono)) righe.Add($"📞 {v.Registro.Telefono}");
            }
            if (righe.Count > 0) righe.Add("");

            if (v.Tavolo != null)
            {
                List<RigaScontrino> art;
                try { art = ContestoCassa.Tavoli.Righe(v.TavoloId).Where(r => r.Tipo == TipoRiga.Prodotto).ToList(); }
                catch { art = new List<RigaScontrino>(); }
                foreach (var r in art) righe.Add($"{r.Quantita:0.###} x {r.Descrizione}   € {r.ImportoCentesimi / 100m:N2}");
            }
            else if (!string.IsNullOrWhiteSpace(v.Registro?.Riepilogo)) righe.AddRange(v.Registro.Riepilogo.Split('\n'));
            righe.Add("");
            righe.Add($"TOTALE € {v.TotaleCent / 100m:N2}" + (v.Pagato ? "  ✓ PAGATO" : ""));

            string tipo = v.Consegna ? "🛵 CONSEGNA" : "🚶 RITIRO";
            string ora = v.Orario.HasValue ? $" · ORE {v.Orario:HH:mm}" : "";
            await MessaggioBox.Info($"{tipo} N° {v.Numero}{ora}\n{v.Nome.ToUpperInvariant()}", string.Join("\n", righe));
        }

        /// <summary>Dito tenuto su un ordine aperto: vedi ordine, scheda cliente (o salva come cliente), cambia cliente e orario.</summary>
        private async Task MenuAsportoAsync(VoceAsporto v)
        {
            if (v.Pagato || v.Tavolo == null) { await AnteprimaAsportoAsync(v); return; }
            var a = v.Tavolo.Asporto ?? new DatiAsporto();
            Cliente c = null;
            if (a.ClienteId > 0) { try { c = ContestoCassa.Tavoli.LeggiCliente(a.ClienteId); } catch { c = null; } }
            var voci = new List<string> { "📋 VEDI ORDINE", c != null ? "✏️ SCHEDA CLIENTE" : "💾 SALVA COME CLIENTE", "🕒 CAMBIA CLIENTE O ORARIO" };
            int scelta = await SceltaBox.Testi($"ORDINE N° {v.Numero}\n{v.Nome.ToUpperInvariant()}", voci, 1);
            if (scelta == 0) { await AnteprimaAsportoAsync(v); return; }
            DatiAsporto dati;
            if (scelta == 1)
            {
                // la scheda corretta (o creata dal "solo nome") aggiorna anche questo ordine
                var base_ = c ?? new Cliente { Nome = a.Nome, Telefono = a.Telefono, Via = a.Indirizzo, Note = a.NotaCliente };
                var salvato = await ClienteBox.Mostra(base_, a.Consegna, salva: true);
                if (salvato == null) return;
                dati = a.Copia();
                string dettagli = dati.Dettagli;
                dati.DaCliente(salvato);
                if (c == null && string.IsNullOrEmpty(dati.Dettagli)) dati.Dettagli = dettagli;
            }
            else if (scelta == 2)
            {
                dati = await AsportoBox.Chiedi(a, v.TavoloId);
                if (dati == null) return;
            }
            else return;
            try
            {
                var s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, v.Numero);
                var esito = s.ImpostaAsporto(dati);
                if (esito.Avvisi.Count > 0) await MessaggioBox.Avviso("⚠️ COMANDE", string.Join("\n\n", esito.Avvisi));
            }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Modifica ordine asporto: {ex}");
                await MessaggioBox.Errore("ASPORTO", $"Ordine NON aggiornato:\n{ex.Message}");
            }
            RinfrescaAsporto();
        }

        private Task ApriAsportoAsync(int numero)
        {
            var sala = Sale().FirstOrDefault(x => x.Id == ConfigSale.SalaAsporto);
            return sala == null ? Task.CompletedTask : ApriAsync(sala, numero);
        }

        /// <summary>
        /// ＋ NUOVO: con il cliente all'inizio si apre subito la maschera (annullata = nessun ordine, nessun numero usato);
        /// con il cliente a fine ordine si va diretti alla vendita e la maschera arriva alla porta.
        /// </summary>
        private async Task NuovoAsportoAsync(bool consegna)
        {
            if (_apertura) return;
            _apertura = true;
            try
            {
                var dati = new DatiAsporto { Consegna = consegna };
                if (!CfgAsporto.ClienteAFineOrdine)
                {
                    dati = await AsportoBox.Chiedi(dati, 0);
                    if (dati == null) return;
                }
                int numero;
                try { numero = ContestoCassa.Tavoli.ProssimoNumeroAsporto(); }
                catch (Exception ex) { await MessaggioBox.Errore("ASPORTO", $"Impossibile creare l'ordine:\n{ex.Message}"); return; }
                if (!await Navigazione.Chiudi(this)) return;
                SessioneTavolo s;
                try
                {
                    s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, numero, dati.Nome);
                    s.ImpostaAsporto(dati);
                }
                catch (Exception ex) { await MessaggioBox.Errore("ASPORTO", $"Impossibile aprire l'ordine:\n{ex.Message}"); return; }
                await ContestoCassa.PaginaVendita.ApriTavoloAsync(s);
            }
            finally { _apertura = false; }
        }
    }
}
