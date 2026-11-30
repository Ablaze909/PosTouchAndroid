using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    /// <summary>
    /// 📇 CLIENTI (Back office): archivio clienti dell'asporto. Ricerca per nome o telefono, tocco = scheda da correggere,
    /// 🗑️ = elimina (gli ordini già fatti hanno la loro copia dei dati e non cambiano).
    /// </summary>
    public class ClientiPage : PaginaPos
    {
        protected override bool AccorciaConTastiera => true;

        private readonly VerticalStackLayout _lista = new VerticalStackLayout { Spacing = 6 };
        private readonly Entry _cerca;
        private readonly Label _conta = new Label { FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center };
        private IDispatcherTimer _timer;
        private int _ricerca;

        public ClientiPage()
        {
            BackgroundColor = Ui.C("#F5F5F5");
            var testa = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 10, BackgroundColor = Ui.C("#1E88E5"), Padding = new Thickness(16, 8) };
            testa.Add(new HorizontalStackLayout
            {
                Spacing = 14, VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new Label { Text = "📇 CLIENTI", FontSize = 24, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
                    new Border { BackgroundColor = Ui.C("#1565C0"), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = new Thickness(12, 4), Content = _conta }
                }
            }, 0, 0);
            var nuovo = Ui.Tasto("➕ NUOVO", "#43A047", fontSize: 15, altezza: 46, clic: async (s, e) => await ApriAsync(new Cliente()));
            var chiudi = Ui.Tasto("CHIUDI", "#1565C0", fontSize: 15, altezza: 46, clic: async (s, e) => await Navigazione.Chiudi(this));
            nuovo.WidthRequest = 130; chiudi.WidthRequest = 120;
            testa.Add(nuovo, 1, 0); testa.Add(chiudi, 2, 0);

            _cerca = new Entry { Placeholder = "🔍 Cerca per nome o telefono...", FontSize = 17, BackgroundColor = Colors.Transparent, TextColor = Ui.C("#111111"), PlaceholderColor = Ui.C("#90A4AE"), IsTextPredictionEnabled = false };
            _cerca.TextChanged += (s, e) => Programma();
            var barra = Ui.Riquadro(_cerca, "#FFFFFF", 10, new Thickness(12, 0), "#CFD8DC", 1);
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
        }

        protected override bool Indietro() { _ = Navigazione.Chiudi(this); return true; }

        private void Programma()
        {
            if (_timer == null)
            {
                _timer = Dispatcher.CreateTimer();
                _timer.Interval = TimeSpan.FromMilliseconds(300);
                _timer.IsRepeating = false;
                _timer.Tick += (s, e) => Carica();
            }
            _timer.Stop();
            _timer.Start();
        }

        private async void Carica()
        {
            int n = ++_ricerca;
            string testo = _cerca.Text ?? "";
            List<Cliente> l;
            int totale;
            try
            {
                (l, totale) = await Task.Run(() => (ContestoCassa.Tavoli.CercaClienti(testo, 300), ContestoCassa.Tavoli.ContaClienti()));
            }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Elenco clienti: {ex}");
                await MessaggioBox.Errore("CLIENTI", ex.Message);
                return;
            }
            if (n != _ricerca) return;
            _conta.Text = totale == 1 ? "1 cliente" : $"{totale} clienti";
            _lista.BatchBegin();
            _lista.Children.Clear();
            if (l.Count == 0)
                _lista.Add(new Label
                {
                    Text = string.IsNullOrWhiteSpace(testo) ? "Nessun cliente in archivio.\nSi aggiungono da qui (➕ NUOVO) o dalla maschera dell'asporto." : "Nessun cliente trovato.",
                    FontSize = 15, TextColor = Ui.C("#90A4AE"), HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 30)
                });
            foreach (var c in l) _lista.Add(Riga(c));
            _lista.BatchCommit();
        }

        private View Riga(Cliente c)
        {
            var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 12, Padding = new Thickness(14, 8) };
            var testi = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
            testi.Add(new Label
            {
                FormattedText = new FormattedString
                {
                    Spans =
                    {
                        new Span { Text = c.Nome.ToUpperInvariant(), FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Ui.C("#263238") },
                        new Span { Text = string.IsNullOrWhiteSpace(c.Telefono) ? "" : $"    📞 {c.Telefono}", FontSize = 14, TextColor = Ui.C("#455A64") }
                    }
                },
                LineBreakMode = LineBreakMode.TailTruncation
            });
            string sotto = string.Join(" · ", new[] { c.IndirizzoCompleto, c.DettagliIndirizzo }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (sotto.Length > 0) testi.Add(new Label { Text = $"📍 {sotto}", FontSize = 13, TextColor = Ui.C("#607D8B"), LineBreakMode = LineBreakMode.TailTruncation });
            if (!string.IsNullOrWhiteSpace(c.Note)) testi.Add(new Label { Text = $"📝 {c.Note}", FontSize = 13, TextColor = Ui.C("#EF6C00"), LineBreakMode = LineBreakMode.TailTruncation });
            g.Add(testi, 0, 0);
            g.Add(new Label
            {
                Text = c.Ordini == 0 ? "nessun ordine" : c.Ordini == 1 ? "1 ordine" : $"{c.Ordini} ordini",
                FontSize = 13, TextColor = Ui.C("#78909C"), VerticalOptions = LayoutOptions.Center
            }, 1, 0);
            var elimina = Ui.Tasto("🗑️", "#E53935", fontSize: 18, raggio: 8, altezza: 44);
            elimina.WidthRequest = 54;
            elimina.Clicked += async (s, e) => await EliminaAsync(c);
            g.Add(elimina, 2, 0);
            var card = Ui.Riquadro(g, "#FFFFFF", 10, null, "#E0E0E0", 1);
            Ui.Tocco(card, async () => await ApriAsync(c));
            return card;
        }

        private async Task ApriAsync(Cliente c)
        {
            var salvato = await ClienteBox.Mostra(c, consegna: false, salva: true);
            if (salvato != null) Carica();
        }

        private async Task EliminaAsync(Cliente c)
        {
            if (!await MessaggioBox.Conferma("ELIMINA CLIENTE", $"Eliminare la scheda di {c.Nome.ToUpperInvariant()}?\n\nGli ordini già fatti non cambiano."))
                return;
            try { ContestoCassa.Tavoli.EliminaCliente(c.Id); }
            catch (Exception ex) { await MessaggioBox.Errore("CLIENTI", ex.Message); return; }
            Carica();
        }
    }
}
