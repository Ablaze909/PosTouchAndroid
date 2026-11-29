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
    /// Per fattorino: contanti da versare, carta da confermare, SALDA la singola consegna o SALDA TUTTO.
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
                FontSize = 17, BackgroundColor = Colors.Transparent, IsTextPredictionEnabled = false, IsSpellCheckEnabled = false, ReturnType = ReturnType.Search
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

        private void Carica()
        {
            List<SospesoFattorino> l;
            try { l = ContestoCassa.Tavoli.SospesiAperti(); }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Error($"Sospesi fattorini: {ex}"); l = new List<SospesoFattorino>(); }
            _totale.Text = l.Count == 0 ? "tutto saldato" : $"da saldare {E(l.Sum(s => s.TotaleCent))}";
            _lista.BatchBegin();
            _lista.Children.Clear();
            if (l.Count == 0)
                _lista.Add(new Label { Text = "Nessun sospeso: tutti i fattorini hanno saldato.", FontSize = 16, TextColor = Ui.C("#90A4AE"), HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 40) });
            foreach (var g in l.GroupBy(s => s.FattorinoId))   // per Id: due fattorini con lo stesso nome restano separati
                _lista.Add(Gruppo(g.First().Fattorino, g.ToList()));
            _lista.BatchCommit();
        }

        /// <summary>Riquadro di un fattorino: totali, SALDA TUTTO e le sue consegne.</summary>
        private View Gruppo(string fattorino, List<SospesoFattorino> consegne)
        {
            int contanti = consegne.Sum(s => s.ContantiCent), carta = consegne.Sum(s => s.CartaCent);
            var testa = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10, Padding = new Thickness(14, 10), BackgroundColor = Ui.C("#E3F2FD") };
            var testi = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
            testi.Add(new Label { Text = $"🛵 {fattorino.ToUpperInvariant()}   ·   {consegne.Count} consegne", FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#0D47A1") });
            var parti = new List<string>();
            if (contanti > 0) parti.Add($"contanti da versare {E(contanti)}");
            if (carta > 0) parti.Add($"carta da confermare {E(carta)}");
            testi.Add(new Label { Text = string.Join("   ·   ", parti), FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238") });
            testa.Add(testi, 0, 0);
            var tutto = Ui.Tasto("✔ SALDA TUTTO", "#2E7D32", fontSize: 15, raggio: 8, altezza: 46);
            tutto.Padding = new Thickness(16, 0);
            tutto.Clicked += async (s, e) =>
            {
                if (!await MessaggioBox.Domanda("SALDA TUTTO", $"{fattorino.ToUpperInvariant()} consegna {E(contanti)} in contanti" + (carta > 0 ? $" (e {E(carta)} pagati con carta)" : "") + $".\n\nSaldare tutte le {consegne.Count} consegne?")) return;
                Salda(consegne.Select(c => c.Id));
            };
            testa.Add(tutto, 1, 0);

            var v = new VerticalStackLayout { Spacing = 0 };
            v.Add(testa);
            foreach (var c in consegne) v.Add(Riga(c));
            return new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, Stroke = new SolidColorBrush(Ui.C("#BBDEFB")), StrokeThickness = 1, BackgroundColor = Colors.White, Content = v };
        }

        private View Riga(SospesoFattorino c)
        {
            var g = new Grid
            {
                ColumnDefinitions = { new(new GridLength(52)), new(new GridLength(56)), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
                ColumnSpacing = 10, Padding = new Thickness(12, 8)
            };
            g.Add(new Border
            {
                BackgroundColor = Ui.C(TavoliPage.ColoreConsegna), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, HeightRequest = 38,
                Content = new Label { Text = c.Numero.ToString(), FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
            }, 0, 0);
            bool oggi = ArchivioTavoli.GiornataLavorativa(c.Data) == ArchivioTavoli.GiornataLavorativa();   // alle 00:30 le consegne delle 23 sono "di oggi"
            g.Add(new Label { Text = oggi ? c.Data.ToString("HH:mm") : c.Data.ToString("dd/MM\nHH:mm"), FontSize = oggi ? 15 : 12, TextColor = Ui.C("#607D8B"), VerticalOptions = LayoutOptions.Center }, 1, 0);
            var testi = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
            testi.Add(new Label { Text = (c.Cliente ?? "").ToUpperInvariant(), FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238"), LineBreakMode = LineBreakMode.TailTruncation });
            if (!string.IsNullOrWhiteSpace(c.Indirizzo)) testi.Add(new Label { Text = c.Indirizzo, FontSize = 12, TextColor = Ui.C("#607D8B"), LineBreakMode = LineBreakMode.TailTruncation });
            g.Add(testi, 2, 0);
            string pagamento = c.CartaCent == 0 ? "contanti" : c.ContantiCent == 0 ? "carta" : $"contanti {E(c.ContantiCent)} + carta";
            g.Add(new VerticalStackLayout
            {
                VerticalOptions = LayoutOptions.Center, Spacing = 0,
                Children =
                {
                    new Label { Text = E(c.TotaleCent), FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238"), HorizontalTextAlignment = TextAlignment.End },
                    new Label { Text = pagamento, FontSize = 12, TextColor = Ui.C(c.CartaCent > 0 && c.ContantiCent == 0 ? "#6A1B9A" : "#2E7D32"), HorizontalTextAlignment = TextAlignment.End }
                }
            }, 3, 0);
            var salda = Ui.Tasto("SALDA", "#43A047", fontSize: 14, raggio: 8, altezza: 40);
            salda.WidthRequest = 90;
            salda.Clicked += async (s, e) =>
            {
                if (!await MessaggioBox.Domanda($"SALDA CONSEGNA N° {c.Numero}", $"{(c.Cliente ?? "").ToUpperInvariant()}\nFattorino: {(c.Fattorino ?? "").ToUpperInvariant()}\n\n" +
                        $"Totale {E(c.TotaleCent)} ({pagamento})\n\nSaldare?")) return;
                Salda(new[] { c.Id });
            };
            g.Add(salda, 4, 0);
            var riga = new Grid();
            riga.Add(g);
            riga.Add(new BoxView { Color = Ui.C("#ECEFF1"), HeightRequest = 1, VerticalOptions = LayoutOptions.Start });
            return riga;
        }

        private async void Salda(IEnumerable<long> ids)
        {
            try { ContestoCassa.Tavoli.SaldaSospesi(ids.ToList()); }
            catch (Exception ex) { await MessaggioBox.Errore("SOSPESI", $"Non saldato:\n{ex.Message}"); return; }
            Carica();
        }

        /// <summary>Barcode letto (o numero scritto): salda la consegna trovata, oppure apre l'ordine se non è ancora incassato.</summary>
        private async Task CodiceLettoAsync()
        {
            string testo = (_codice.Text ?? "").Trim();
            _codice.Text = "";
            if (testo.Length == 0) return;
            long id = SospesoFattorino.IdDaCodice(testo);
            var aperti = ContestoCassa.Tavoli.SospesiAperti();
            SospesoFattorino trovato = id > 0 ? aperti.FirstOrDefault(s => s.TavoloId == id) : null;
            if (id <= 0 && int.TryParse(testo, out var numero))
            {
                // stesso numero in giorni diversi (dopo la Z si riparte da 1): si sceglie quale
                var stessi = aperti.Where(s => s.Numero == numero).OrderByDescending(s => s.Data).ToList();
                // anche un ordine di oggi ancora aperto con lo stesso numero (prima vinceva il sospeso di ieri senza chiedere)
                var apertoStesso = ContestoCassa.Tavoli.Aperti().FirstOrDefault(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato && t.Numero == numero);
                if (stessi.Count == 1 && apertoStesso == null) trovato = stessi[0];
                else if (stessi.Count > 0)
                {
                    var voci = stessi.Select(x => $"{x.Data:dd/MM HH:mm}  {(x.Cliente ?? "").ToUpperInvariant()}  {E(x.TotaleCent)}").ToList();
                    if (apertoStesso != null) voci.Add($"ORDINE APERTO (da incassare)  {(apertoStesso.NomeCliente ?? "").ToUpperInvariant()}");
                    int k = await SceltaBox.Testi($"🛵 N° {numero}: quale?", voci, 1);
                    if (k < 0) { RimettiFuoco(); return; }
                    if (k < stessi.Count) trovato = stessi[k];
                }
            }
            if (trovato != null)
            {
                if (await MessaggioBox.Domanda($"🛵 CONSEGNA N° {trovato.Numero}", $"{trovato.Cliente.ToUpperInvariant()}\nFattorino: {trovato.Fattorino.ToUpperInvariant()}\n\n" +
                        $"Totale {E(trovato.TotaleCent)}" + (trovato.CartaCent > 0 ? $" (carta {E(trovato.CartaCent)})" : "") + "\n\nSaldare?"))
                    Salda(new[] { trovato.Id });
                RimettiFuoco();
                return;
            }
            // non è tra i sospesi: ordine ancora da incassare (scontrino al rientro) o già saldato
            var ordine = ContestoCassa.Tavoli.Aperti().FirstOrDefault(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato
                         && (id > 0 ? t.Id == id : int.TryParse(testo, out var n2) && t.Numero == n2));
            if (ordine != null)
            {
                if (await MessaggioBox.Domanda($"🛵 ORDINE N° {ordine.Numero}", $"{(ordine.NomeCliente ?? "").ToUpperInvariant()}\n\nNon risulta ancora incassato.\nAprirlo per fare lo scontrino?\n\nAlla domanda del fattorino scegli \"GIÀ RIENTRATO\".\n(Se lo scontrino è già uscito, NON rifarlo: controlla prima.)"))
                {
                    if (await Navigazione.Chiudi(this) && _apriOrdine != null) await _apriOrdine(ordine.Numero);
                    return;
                }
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
            if (l.Count == 0) { await MessaggioBox.Info("↩ SALDATI", "Nessuna consegna saldata da ieri a oggi."); return; }
            var voci = l.Take(30).Select(x => $"N° {x.Numero}  ·  {(x.Cliente ?? "").ToUpperInvariant()}  ·  {E(x.TotaleCent)}  ·  {(x.Fattorino ?? "").ToUpperInvariant()}  ·  saldato {x.DataSaldo:dd/MM HH:mm}").ToList();
            int k = await SceltaBox.Testi("↩ RIAPRI UNA CONSEGNA SALDATA PER SBAGLIO", voci, 1);
            if (k < 0) return;
            var c = l[k];
            if (!await MessaggioBox.Domanda("↩ RIAPRI", $"La consegna N° {c.Numero} ({(c.Cliente ?? "").ToUpperInvariant()}) torna tra i sospesi di {(c.Fattorino ?? "").ToUpperInvariant()}.\n\nContinuare?")) return;
            try { ContestoCassa.Tavoli.RiapriSospeso(c.Id); }
            catch (Exception ex) { await MessaggioBox.Errore("SOSPESI", $"Non riaperta:\n{ex.Message}"); return; }
            Carica();
        }

        private void RimettiFuoco() => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () => _codice.Focus());
    }
}
