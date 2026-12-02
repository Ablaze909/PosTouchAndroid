using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    /// <summary>
    /// 🛵 SOSPESI FATTORINI (dalla scheda Asporto): consegne già chiuse con i soldi ancora in mano al fattorino.
    /// Per fattorino: contanti da versare, carta da confermare, scontrini e conti, consegne fuori DA INCASSARE o GIÀ PAGATE;
    /// SALDA la singola consegna o SALDA TUTTO.
    /// Il barcode del foglio consegna trova la consegna (o apre l'ordine se non è ancora incassato).
    /// </summary>
    public class SospesiPage : PaginaPos
    {
        protected override bool AccorciaConTastiera => true;

        private readonly VerticalStackLayout _lista = new VerticalStackLayout { Spacing = 12 };
        private readonly Entry _codice;
        private readonly Label _totale = new Label { FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center };
        private readonly Func<int, Task> _apriOrdine;

        /// <param name="apriOrdine">Apre un ordine da asporto ancora da incassare (numero), dalla sala.</param>
        public SospesiPage(Func<int, Task> apriOrdine)
        {
            _apriOrdine = apriOrdine;
            BackgroundColor = Ui.C("#F5F5F5");
            var testa = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10, BackgroundColor = Ui.C(TavoliPage.ColoreConsegna), Padding = new Thickness(16, 8) };
            testa.Add(new HorizontalStackLayout
            {
                Spacing = 14, VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new Label { Text = "🛵 SOSPESI FATTORINI", FontSize = 24, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
                    new Border { BackgroundColor = Ui.C("#1565C0"), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = new Thickness(12, 4), Content = _totale }
                }
            }, 0, 0);
            var chiudi = Ui.Tasto("CHIUDI", "#1565C0", fontSize: 15, altezza: 46, clic: async (s, e) => await Navigazione.Chiudi(this));
            chiudi.WidthRequest = 120;
            var saldati = Ui.Tasto("↩ SALDATI", "#FFFFFF", "#1565C0", 14, 8, altezza: 46, clic: async (s, e) => await RiapriAsync());
            saldati.Padding = new Thickness(14, 0);
            testa.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            testa.Add(saldati, 1, 0);
            testa.Add(chiudi, 2, 0);

            _codice = new Entry
            {
                Placeholder = "▮▮ Leggi il barcode del foglio consegna (o scrivi il numero della consegna) e premi Invio",
                FontSize = 17, BackgroundColor = Colors.Transparent, TextColor = Ui.C("#111111"), PlaceholderColor = Ui.C("#90A4AE"), IsTextPredictionEnabled = false, IsSpellCheckEnabled = false, ReturnType = ReturnType.Search
            };
            _codice.Completed += async (s, e) =>
            {
                try { await CodiceLettoAsync(); }
                catch (Exception ex)
                {
                    PosTouch.Core.Diagnostica.LogManager.Error($"Sospesi, codice letto: {ex}");
                    await MessaggioBox.Errore("SOSPESI", $"Archivio non leggibile in questo momento:\n{ex.Message}\n\nRileggi il codice tra poco.");
                    RimettiFuoco();
                }
            };
            var barra = Ui.Riquadro(_codice, "#FFFFFF", 10, new Thickness(12, 0), "#1E88E5", 2);
            barra.Margin = new Thickness(14, 12, 14, 4);

            var radice = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) } };
            radice.Add(testa, 0, 0);
            radice.Add(barra, 0, 1);
            radice.Add(new ScrollView { Content = _lista, Padding = new Thickness(14, 8, 14, 14) }, 0, 2);
            Content = radice;
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            Carica();
            // pronto per il lettore: il barcode arriva come testo + Invio
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), () => _codice.Focus());
        }

        protected override bool Indietro() { _ = Navigazione.Chiudi(this); return true; }

        private static string E(int cent) => Importi.Euro(cent);

        /// <summary>Consegna fuori con un fattorino ma NON incassata (scontrino al rientro), o già pagata in cassa.</summary>
        private sealed class InGiro
        {
            public long TavoloId; public int Numero; public DateTime Data; public string Cliente = "", Indirizzo = "";
            public int TotaleCent; public bool GiaPagata;
        }

        private void Carica()
        {
            List<SospesoFattorino> l;
            var giro = new List<(int id, string nome, InGiro c)>();
            try
            {
                l = ContestoCassa.Tavoli.SospesiAperti();
                var aperti = ContestoCassa.Tavoli.Aperti().Where(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato).ToList();
                // ordini pagati con un'aggiunta aperta: conta l'aggiunta (da incassare), non l'ordine "già pagato"
                var conAggiunta = new HashSet<long>(aperti.Where(t => t.Asporto?.AggiuntaDi > 0).Select(t => t.Asporto.AggiuntaDi));
                // affidate senza incassare: i soldi li porta il fattorino, lo scontrino si fa al rientro
                foreach (var t in aperti.Where(t => t.Asporto?.AffidatoId > 0 && t.Asporto.Consegna))   // un ritiro non è del fattorino
                    giro.Add((t.Asporto.AffidatoId, t.Asporto.AffidatoNome, new InGiro
                    {
                        TavoloId = t.Id, Numero = t.Numero, Data = t.Asporto.Orario ?? t.Apertura, Cliente = t.Asporto.Nome ?? "", Indirizzo = t.Asporto.Indirizzo ?? "",
                        TotaleCent = t.TotaleCent
                    }));
                // già pagate in cassa e affidate: il fattorino NON porta soldi, solo da segnare consegnate
                foreach (var o in ContestoCassa.Tavoli.OrdiniDaEvadere().Where(o => o.Consegna && o.FattorinoId > 0 && !conAggiunta.Contains(o.TavoloId)))
                    giro.Add((o.FattorinoId, o.Fattorino, new InGiro
                    {
                        TavoloId = o.TavoloId, Numero = o.Numero, Data = o.Orario, Cliente = o.Nome ?? "", Indirizzo = o.Indirizzo ?? "",
                        TotaleCent = o.TotaleCent, GiaPagata = true
                    }));
            }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Error($"Sospesi fattorini: {ex}"); l = new List<SospesoFattorino>(); }
            int daIncassare = giro.Where(g => !g.c.GiaPagata).Sum(g => g.c.TotaleCent);
            _totale.Text = l.Count == 0 && daIncassare == 0 ? "tutto saldato"
                : $"da saldare {E(l.Sum(s => s.TotaleCent))}" + (daIncassare > 0 ? $"  ·  da incassare {E(daIncassare)}" : "");
            _lista.BatchBegin();
            _lista.Children.Clear();
            if (l.Count == 0 && giro.Count == 0)
                _lista.Add(new Label { Text = "Nessun sospeso: tutti i fattorini hanno saldato.", FontSize = 16, TextColor = Ui.C("#90A4AE"), HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 40) });
            // per Id: due fattorini con lo stesso nome restano separati
            var ids = l.Select(s => s.FattorinoId).Concat(giro.Select(g => g.id)).Distinct().ToList();
            foreach (var id in ids)
            {
                var suoi = l.Where(s => s.FattorinoId == id).ToList();
                var fuori = giro.Where(g => g.id == id).Select(g => g.c).OrderBy(c => c.Data).ToList();
                string nome = suoi.FirstOrDefault()?.Fattorino ?? giro.First(g => g.id == id).nome;
                _lista.Add(Gruppo(nome ?? "", suoi, fuori));
            }
            _lista.BatchCommit();
        }

        /// <summary>Riquadro di un fattorino: totali (scontrini, conti, carta, da incassare), SALDA TUTTO e le sue consegne.</summary>
        private View Gruppo(string fattorino, List<SospesoFattorino> consegne, List<InGiro> fuori)
        {
            int contanti = consegne.Sum(s => s.ContantiCent), carta = consegne.Sum(s => s.CartaCent);
            int scontrini = consegne.Where(s => !s.Conto).Sum(s => s.TotaleCent), conti = consegne.Where(s => s.Conto).Sum(s => s.TotaleCent);
            int daIncassare = fuori.Where(f => !f.GiaPagata).Sum(f => f.TotaleCent);
            var testa = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10, Padding = new Thickness(14, 10), BackgroundColor = Ui.C("#E3F2FD") };
            var testi = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
            testi.Add(new Label { Text = $"🛵 {fattorino.ToUpperInvariant()}   ·   {consegne.Count + fuori.Count} consegne", FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#0D47A1") });
            var parti = new List<string>();
            if (contanti > 0) parti.Add($"contanti da versare {E(contanti)}");
            if (carta > 0) parti.Add($"carta da confermare {E(carta)}");
            if (daIncassare > 0) parti.Add($"da incassare {E(daIncassare)}");
            if (parti.Count > 0) testi.Add(new Label { Text = string.Join("   ·   ", parti), FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238") });
            // la distinzione chiesta in cassa: quanto è uscito con lo scontrino e quanto con il conto
            var dettaglio = new List<string>();
            if (scontrini > 0) dettaglio.Add($"scontrini {E(scontrini)}");
            if (conti > 0) dettaglio.Add($"conti {E(conti)}");
            int giaPagate = fuori.Count(f => f.GiaPagata);
            if (giaPagate > 0) dettaglio.Add($"{giaPagate} già pagate (niente soldi)");
            if (dettaglio.Count > 0) testi.Add(new Label { Text = string.Join("   ·   ", dettaglio), FontSize = 13, TextColor = Ui.C("#546E7A") });
            testa.Add(testi, 0, 0);
            if (consegne.Count > 0)
            {
                var tutto = Ui.Tasto("✔ SALDA TUTTO", "#2E7D32", fontSize: 15, raggio: 8, altezza: 46);
                tutto.Padding = new Thickness(16, 0);
                tutto.Clicked += async (s, e) =>
                {
                    if (!await MessaggioBox.Domanda("SALDA TUTTO", $"{fattorino.ToUpperInvariant()} consegna {E(contanti)} in contanti" + (carta > 0 ? $" (e {E(carta)} pagati con carta)" : "") + $".\n\nSaldare tutte le {consegne.Count} consegne già battute?" +
                            (daIncassare > 0 ? $"\n\n(Le consegne DA INCASSARE si incassano a parte, con il loro scontrino.)" : "")))
                    { RimettiFuoco(); return; }
                    Salda(consegne.Select(c => c.Id));
                };
                testa.Add(tutto, 1, 0);
            }

            var v = new VerticalStackLayout { Spacing = 0 };
            v.Add(testa);
            foreach (var c in consegne) v.Add(Riga(c));
            foreach (var f in fuori) v.Add(RigaFuori(f));
            return new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, Stroke = new SolidColorBrush(Ui.C("#BBDEFB")), StrokeThickness = 1, BackgroundColor = Colors.White, Content = v };
        }

        /// <summary>Riga comune: numero, ora, cliente e indirizzo, poi importo con la sua nota e il tasto.</summary>
        private Grid Base(int numero, DateTime data, string cliente, string indirizzo)
        {
            var g = new Grid
            {
                ColumnDefinitions = { new(new GridLength(52)), new(new GridLength(56)), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
                ColumnSpacing = 10, Padding = new Thickness(12, 8)
            };
            g.Add(new Border
            {
                BackgroundColor = Ui.C(TavoliPage.ColoreConsegna), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, HeightRequest = 38,
                Content = new Label { Text = numero.ToString(), FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
            }, 0, 0);
            bool oggi = ArchivioTavoli.GiornataLavorativa(data) == ArchivioTavoli.GiornataLavorativa();   // alle 00:30 le consegne delle 23 sono "di oggi"
            g.Add(new Label { Text = oggi ? data.ToString("HH:mm") : data.ToString("dd/MM\nHH:mm"), FontSize = oggi ? 15 : 12, TextColor = Ui.C("#607D8B"), VerticalOptions = LayoutOptions.Center }, 1, 0);
            var testi = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
            testi.Add(new Label { Text = (cliente ?? "").ToUpperInvariant(), FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238"), LineBreakMode = LineBreakMode.TailTruncation });
            if (!string.IsNullOrWhiteSpace(indirizzo)) testi.Add(new Label { Text = indirizzo, FontSize = 12, TextColor = Ui.C("#607D8B"), LineBreakMode = LineBreakMode.TailTruncation });
            g.Add(testi, 2, 0);
            return g;
        }

        private static View Importo(int cent, string nota, string colore) => new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center, Spacing = 0,
            Children =
            {
                new Label { Text = E(cent), FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238"), HorizontalTextAlignment = TextAlignment.End },
                new Label { Text = nota, FontSize = 12, TextColor = Ui.C(colore), HorizontalTextAlignment = TextAlignment.End }
            }
        };

        private static View ConLinea(View g)
        {
            var riga = new Grid();
            riga.Add(g);
            riga.Add(new BoxView { Color = Ui.C("#ECEFF1"), HeightRequest = 1, VerticalOptions = LayoutOptions.Start });
            return riga;
        }

        private static string Pagamento(SospesoFattorino c) =>
            (c.Conto ? "conto · " : "scontrino · ") + (c.CartaCent == 0 ? "contanti" : c.ContantiCent == 0 ? "carta" : $"contanti {E(c.ContantiCent)} + carta");

        private View Riga(SospesoFattorino c)
        {
            var g = Base(c.Numero, c.Data, c.Cliente, c.Indirizzo);
            string pagamento = Pagamento(c);
            g.Add(Importo(c.TotaleCent, pagamento, c.CartaCent > 0 && c.ContantiCent == 0 ? "#6A1B9A" : c.Conto ? "#E65100" : "#2E7D32"), 3, 0);
            var salda = Ui.Tasto("SALDA", "#43A047", fontSize: 14, raggio: 8, altezza: 40);
            salda.WidthRequest = 110;
            salda.Clicked += async (s, e) =>
            {
                if (!await MessaggioBox.Domanda($"SALDA CONSEGNA N° {c.Numero}", $"{(c.Cliente ?? "").ToUpperInvariant()}\nFattorino: {(c.Fattorino ?? "").ToUpperInvariant()}\n\n" +
                        $"Totale {E(c.TotaleCent)} ({pagamento})\n\nSaldare?")) { RimettiFuoco(); return; }
                Salda(new[] { c.Id });
            };
            g.Add(salda, 4, 0);
            return ConLinea(g);
        }

        /// <summary>Consegna fuori ma senza sospeso: DA INCASSARE (apre l'ordine per lo scontrino) o GIÀ PAGATA (solo CONSEGNATA).</summary>
        private View RigaFuori(InGiro f)
        {
            var g = Base(f.Numero, f.Data, f.Cliente, f.Indirizzo);
            g.Add(Importo(f.TotaleCent, f.GiaPagata ? "già pagata" : "da incassare", f.GiaPagata ? "#607D8B" : "#0D47A1"), 3, 0);
            var b = f.GiaPagata ? Ui.Tasto("CONSEGNATA", "#607D8B", fontSize: 13, raggio: 8, altezza: 40)
                                : Ui.Tasto("INCASSA", "#1565C0", fontSize: 14, raggio: 8, altezza: 40);
            b.WidthRequest = 110;
            b.Clicked += async (s, e) =>
            {
                if (f.GiaPagata) await ConsegnataAsync(f.TavoloId, f.Numero, f.Cliente);
                else await ApriPerIncassoAsync(f.Numero, f.Cliente);
            };
            g.Add(b, 4, 0);
            return ConLinea(g);
        }

        /// <summary>Consegna già pagata in cassa, rientrata: esce dall'elenco.</summary>
        private async Task ConsegnataAsync(long tavoloId, int numero, string cliente)
        {
            if (!await MessaggioBox.Domanda($"🛵 CONSEGNA N° {numero}", $"{(cliente ?? "").ToUpperInvariant()}\n\nGià pagata in cassa: il fattorino NON porta soldi.\n\nSegnare come CONSEGNATA?"))
            { RimettiFuoco(); return; }
            try { await Task.Run(() => ContestoCassa.Tavoli.SegnaEvaso(tavoloId)); }
            catch (Exception ex) { await MessaggioBox.Errore("SOSPESI", ex.Message); }
            Carica();
            RimettiFuoco();
        }

        /// <summary>Consegna non ancora incassata: si apre l'ordine per fare lo scontrino (se affidata: nessuna domanda, nessun sospeso).</summary>
        private async Task ApriPerIncassoAsync(int numero, string cliente)
        {
            if (await MessaggioBox.Domanda($"🛵 ORDINE N° {numero}", $"{(cliente ?? "").ToUpperInvariant()}\n\nNon è ancora incassato.\nAprirlo per fare lo scontrino?\n\nSe è affidata a un fattorino, si chiude senza richiederlo e senza sospeso.\n(Se lo scontrino è già uscito, NON rifarlo: controlla prima.)"))
            {
                if (await Navigazione.Chiudi(this) && _apriOrdine != null) await _apriOrdine(numero);
                return;
            }
            RimettiFuoco();
        }

        private static long Gruppo(SospesoFattorino s) => s.OrdineId > 0 ? s.OrdineId : s.TavoloId;

        /// <summary>
        /// Saldo di un ordine: il sospeso trovato insieme a quelli delle sue aggiunte DELLO STESSO fattorino (scritto a mano
        /// o col barcode è uguale). Con fattorini diversi si chiede chi è rientrato: prima si saldavano anche i soldi di
        /// un altro fattorino ancora fuori.
        /// </summary>
        private async Task SaldaOrdineAsync(SospesoFattorino trovato, List<SospesoFattorino> aperti)
        {
            var ordine = aperti.Where(s => Gruppo(s) == Gruppo(trovato)).ToList();
            var fattorini = ordine.Select(s => (s.FattorinoId, s.Fattorino)).Distinct().ToList();
            int fid = trovato.FattorinoId;
            if (fattorini.Count > 1)
            {
                int k = await SceltaBox.Testi($"🛵 N° {trovato.Numero}: CHI È RIENTRATO?",
                    fattorini.Select(f => $"🛵 {(f.Fattorino ?? "").ToUpperInvariant()}  {E(ordine.Where(s => s.FattorinoId == f.FattorinoId).Sum(s => s.TotaleCent))}").ToList(), 1);
                if (k < 0) return;
                fid = fattorini[k].FattorinoId;
            }
            var daSaldare = ordine.Where(s => s.FattorinoId == fid).ToList();
            var primo = daSaldare[0];
            string quanti = daSaldare.Count > 1 ? $"{daSaldare.Count} sospesi (ordine e aggiunte): totale {E(daSaldare.Sum(x => x.TotaleCent))}" : $"Totale {E(primo.TotaleCent)} ({Pagamento(primo)})";
            string altri = ordine.Count > daSaldare.Count ? "\n(quelli dell'altro fattorino restano da saldare)" : "";
            if (await MessaggioBox.Domanda($"🛵 CONSEGNA N° {primo.Numero}", $"{(primo.Cliente ?? "").ToUpperInvariant()}\nFattorino: {(primo.Fattorino ?? "").ToUpperInvariant()}\n\n{quanti}{altri}\n\nSaldare?"))
                Salda(daSaldare.Select(x => x.Id).ToArray());
        }

        private async void Salda(IEnumerable<long> ids)
        {
            try { await Task.Run(() => ContestoCassa.Tavoli.SaldaSospesi(ids.ToList())); }
            catch (Exception ex) { await MessaggioBox.Errore("SOSPESI", $"Non saldato:\n{ex.Message}"); return; }
            Carica();
            RimettiFuoco();
        }

        /// <summary>Barcode letto (o numero scritto): salda la consegna trovata, oppure apre l'ordine se non è ancora incassato.</summary>
        private async Task CodiceLettoAsync()
        {
            string testo = (_codice.Text ?? "").Trim();
            _codice.Text = "";
            if (testo.Length == 0) return;
            long id = SospesoFattorino.IdDaCodice(testo);
            var aperti = ContestoCassa.Tavoli.SospesiAperti();
            // barcode dell'ordine principale: anche i sospesi delle sue aggiunte (si saldano insieme, ma solo dello stesso fattorino)
            SospesoFattorino trovato = id > 0 ? aperti.Where(s => s.TavoloId == id || s.OrdineId == id).OrderByDescending(s => s.TavoloId == id).FirstOrDefault() : null;
            if (id <= 0 && int.TryParse(testo, out var numero))
            {
                // stesso numero in giorni diversi (dopo la Z si riparte da 1): si sceglie quale
                // un ordine con le sue aggiunte è una voce sola (prima due voci, e se ne saldava una)
                var stessi = aperti.Where(s => s.Numero == numero).GroupBy(Gruppo).Select(g => g.OrderBy(x => x.Data).First()).OrderByDescending(s => s.Data).ToList();
                // anche un ordine di oggi ancora aperto con lo stesso numero (prima vinceva il sospeso di ieri senza chiedere)
                var apertoStesso = ContestoCassa.Tavoli.Aperti().FirstOrDefault(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato && t.Numero == numero);
                if (stessi.Count == 1 && apertoStesso == null) trovato = stessi[0];
                else if (stessi.Count > 0)
                {
                    var voci = stessi.Select(x => $"{x.Data:dd/MM HH:mm}  {(x.Cliente ?? "").ToUpperInvariant()}  {E(aperti.Where(y => Gruppo(y) == Gruppo(x)).Sum(y => y.TotaleCent))}").ToList();
                    if (apertoStesso != null) voci.Add($"ORDINE APERTO (da incassare)  {(apertoStesso.NomeCliente ?? "").ToUpperInvariant()}");
                    int k = await SceltaBox.Testi($"🛵 N° {numero}: quale?", voci, 1);
                    if (k < 0) { RimettiFuoco(); return; }
                    if (k < stessi.Count) trovato = stessi[k];
                }
            }
            if (trovato != null)
            {
                await SaldaOrdineAsync(trovato, aperti);
                RimettiFuoco();
                return;
            }
            // non è tra i sospesi: ordine ancora da incassare (scontrino al rientro) o già saldato
            var ordine = ContestoCassa.Tavoli.Aperti().FirstOrDefault(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato
                         && (id > 0 ? t.Id == id : int.TryParse(testo, out var n2) && t.Numero == n2));
            // foglio dell'ordine già pagato ma con un'aggiunta ancora da incassare: si apre l'aggiunta
            ordine ??= id > 0 ? ContestoCassa.Tavoli.Aperti().FirstOrDefault(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato && t.Asporto?.AggiuntaDi == id) : null;
            if (ordine != null) { await ApriPerIncassoAsync(ordine.Numero, ordine.NomeCliente); return; }
            // già pagata in cassa e partita: al rientro il barcode la segna consegnata
            var pagata = ContestoCassa.Tavoli.OrdiniDaEvadere().FirstOrDefault(o => id > 0 ? o.TavoloId == id : int.TryParse(testo, out var n3) && o.Numero == n3);
            if (pagata != null) { await ConsegnataAsync(pagata.TavoloId, pagata.Numero, pagata.Nome); return; }
            // già pagata in cassa e già affidata/uscita: il fattorino non porta soldi
            var uscita = id > 0 ? ContestoCassa.Tavoli.OrdineRegistro(id) : null;
            if (uscita != null && uscita.Pagato && uscita.Evaso && !uscita.DaFattorino)
            {
                await MessaggioBox.Info($"🛵 CONSEGNA N° {uscita.Numero}", $"{(uscita.Nome ?? "").ToUpperInvariant()}\n\nGià pagata e già uscita: niente da fare.");
                RimettiFuoco();
                return;
            }
            var saldato = id > 0 ? ContestoCassa.Tavoli.SospesoDiOrdine(id) : null;
            await MessaggioBox.Avviso("CODICE " + testo.ToUpperInvariant(), saldato?.Saldato == true
                ? $"La consegna N° {saldato.Numero} è già stata saldata alle {saldato.DataSaldo:HH:mm}."
                : "Nessuna consegna da saldare e nessun ordine aperto con questo codice.");
            RimettiFuoco();
        }

        /// <summary>↩ SALDATI: consegne saldate da ieri in poi; una saldata per sbaglio torna tra i sospesi.</summary>
        private async Task RiapriAsync()
        {
            List<SospesoFattorino> l;
            try { l = ContestoCassa.Tavoli.SospesiSaldatiDa(DateTime.Today.AddDays(-1)); }
            catch (Exception ex) { await MessaggioBox.Errore("SOSPESI", ex.Message); return; }
            if (l.Count == 0) { await MessaggioBox.Info("↩ SALDATI", "Nessuna consegna saldata da ieri a oggi."); RimettiFuoco(); return; }
            var voci = l.Take(30).Select(x => $"N° {x.Numero}  ·  {(x.Cliente ?? "").ToUpperInvariant()}  ·  {E(x.TotaleCent)}  ·  {(x.Fattorino ?? "").ToUpperInvariant()}  ·  saldato {x.DataSaldo:dd/MM HH:mm}").ToList();
            int k = await SceltaBox.Testi("↩ RIAPRI UNA CONSEGNA SALDATA PER SBAGLIO", voci, 1);
            if (k < 0) { RimettiFuoco(); return; }
            var c = l[k];
            if (!await MessaggioBox.Domanda("↩ RIAPRI", $"La consegna N° {c.Numero} ({(c.Cliente ?? "").ToUpperInvariant()}) torna tra i sospesi di {(c.Fattorino ?? "").ToUpperInvariant()}.\n\nContinuare?")) { RimettiFuoco(); return; }
            try { await Task.Run(() => ContestoCassa.Tavoli.RiapriSospeso(c.Id)); }
            catch (Exception ex) { await MessaggioBox.Errore("SOSPESI", $"Non riaperta:\n{ex.Message}"); return; }
            Carica();
            RimettiFuoco();
        }

        private void RimettiFuoco() => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () => _codice.Focus());
    }
}
