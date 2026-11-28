using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Servizi;
using PosTouch.Core.Sale;

namespace PosTouch.App.Dialoghi
{
    /// <summary>
    /// AsportoBox — fasce orarie: una riga per fascia (ora, barra di riempimento, ordini/massimo).
    /// Proposta la prima fascia non passata e non piena; piena o passata si può scegliere lo stesso, con conferma.
    /// </summary>
    public partial class AsportoBox
    {
        private readonly VerticalStackLayout _fasce = new VerticalStackLayout { Spacing = 5 };
        private ScrollView _scorriFasce;
        private readonly Label _giornoTesto = new Label { FontSize = 14, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center, WidthRequest = 120 };
        private DateTime? _orario;
        private int _giorno;                    // 0 = oggi (giornata lavorativa), fino a 6 giorni avanti
        private readonly Dictionary<DateTime, View> _righeFasce = new Dictionary<DateTime, View>();

        private View TestataFasce()
        {
            var t = T;
            _giornoTesto.TextColor = t.Testo;
            var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 4 };
            var v = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 0 };
            v.Add(new Label { Text = "ORARIO", FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = t.Muto });
            v.Add(new Label { Text = Cfg.MaxOrdiniFascia > 0 ? $"max {Cfg.MaxOrdiniFascia} ordini per fascia" : $"fasce da {Cfg.IntervalloMinuti} minuti", FontSize = 12, TextColor = t.Muto });
            g.Add(v, 0, 0);
            g.Add(Freccia("‹", -1), 1, 0);
            g.Add(_giornoTesto, 2, 0);
            g.Add(Freccia("›", +1), 3, 0);
            return g;
        }

        private Button Freccia(string testo, int passo)
        {
            var b = StileFinestre.TastoSecondario(testo, (s, e) =>
            {
                int n = Math.Clamp(_giorno + passo, 0, 6);
                if (n == _giorno) return;
                _giorno = n;
                DisegnaFasce(scorri: true);
            }, 40);
            b.WidthRequest = 46; b.FontSize = 22;
            return b;
        }

        private DateTime Oggi => FasceAsporto.Giornata(CfgSale, DateTime.Now);

        private void PreparaFasce()
        {
            if (_d.Orario.HasValue)
            {
                _orario = _d.Orario;
                _giorno = Math.Clamp((int)(FasceAsporto.Giornata(CfgSale, _d.Orario.Value) - Oggi).TotalDays, 0, 6);
            }
            else
            {
                var proposta = FasceAsporto.Proposta(Fasce(Oggi), DateTime.Now);
                _orario = proposta?.Inizio;
            }
            DisegnaFasce(scorri: true);
        }

        private List<FasciaOraria> Fasce(DateTime giorno)
        {
            var da = giorno.AddMinutes(CfgSale.MinutiFineGiornata);
            Dictionary<DateTime, int> conteggi;
            try { conteggi = ContestoCassa.Tavoli.ConteggiFasce(CfgSale, da.AddHours(-1), da.AddDays(1).AddHours(1), _tavoloId); }
            catch (Exception ex) { conteggi = new Dictionary<DateTime, int>(); PosTouch.Core.Diagnostica.LogManager.Error($"Fasce asporto: {ex.Message}"); }
            return FasceAsporto.Genera(CfgSale, giorno, conteggi, DateTime.Now);
        }

        private void DisegnaFasce(bool scorri)
        {
            var giorno = Oggi.AddDays(_giorno);
            _giornoTesto.Text = (_giorno == 0 ? "oggi " : _giorno == 1 ? "domani " : giorno.ToString("ddd ", new System.Globalization.CultureInfo("it-IT"))) + giorno.ToString("dd/MM");
            var fasce = Fasce(giorno);
            int scala = Math.Max(Cfg.MaxOrdiniFascia, Math.Max(5, fasce.Count == 0 ? 0 : fasce.Max(f => f.Ordini)));
            _fasce.Children.Clear();
            _righeFasce.Clear();
            if (fasce.Count == 0)
                _fasce.Add(new Label { Text = "Nessuna fascia: controlla Orario base e fine giornata in Impostazioni → Asporto.", FontSize = 13, TextColor = T.Muto, Margin = new Thickness(4, 8) });
            foreach (var f in fasce)
            {
                var riga = RigaFascia(f, scala);
                _righeFasce[f.Inizio] = riga;
                _fasce.Add(riga);
            }
            if (scorri) ScorriAllaScelta(fasce);
        }

        /// <summary>Porta in vista la fascia scelta (o la prima non passata).</summary>
        private void ScorriAllaScelta(List<FasciaOraria> fasce)
        {
            var bersaglio = _orario.HasValue && _righeFasce.TryGetValue(_orario.Value, out var r) ? r
                : fasce.FirstOrDefault(f => !f.Passata) is FasciaOraria p && _righeFasce.TryGetValue(p.Inizio, out var r2) ? r2 : null;
            if (bersaglio == null || _scorriFasce == null) return;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), async () =>
            {
                try { await _scorriFasce.ScrollToAsync(bersaglio, ScrollToPosition.Start, false); } catch { }
            });
        }

        private View RigaFascia(FasciaOraria f, int scala)
        {
            bool scelta = _orario == f.Inizio;
            bool scuro = StilePagine.Scuro;
            string colBarra = f.Piena ? "#E53935" : f.QuasiPiena ? "#FB8C00" : f.Ordini > 0 ? "#43A047" : "#B0BEC5";
            Color sfondo = scelta ? Ui.C("#1E88E5") : f.Piena ? Ui.C(scuro ? "#5A2F33" : "#FFEBEE") : T.Tasto;
            Color testo = scelta ? Colors.White : T.Testo;

            var g = new Grid { ColumnDefinitions = { new(new GridLength(64)), new(GridLength.Star), new(new GridLength(56)) }, ColumnSpacing = 10, Padding = new Thickness(12, 0), HeightRequest = 44 };
            g.Add(new Label { Text = f.Inizio.ToString("HH:mm"), FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = testo, VerticalOptions = LayoutOptions.Center }, 0, 0);

            // barra: parte piena proporzionale agli ordini (rispetto al massimo, o alla fascia più carica senza limite)
            double quota = Math.Clamp(f.Ordini / (double)Math.Max(1, scala), 0, 1);
            var barra = new Grid { HeightRequest = 8, VerticalOptions = LayoutOptions.Center, ColumnSpacing = 0 };
            barra.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(quota, 0.0001), GridUnitType.Star)));
            barra.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(1 - quota, 0.0001), GridUnitType.Star)));
            var fondo = new Border { BackgroundColor = Ui.C(scelta ? "#64B5F6" : scuro ? "#263238" : "#E3E8EB"), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 4 } };
            barra.Add(fondo, 0, 0); Grid.SetColumnSpan(fondo, 2);
            if (f.Ordini > 0) barra.Add(new Border { BackgroundColor = Ui.C(scelta ? "#FDFEFF" : colBarra), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 4 } }, 0, 0);
            g.Add(barra, 1, 0);

            string conteggio = f.Massimo > 0 ? $"{f.Ordini}/{f.Massimo}" : f.Ordini > 0 ? $"{f.Ordini}" : "—";
            Color colConteggio = scelta ? Colors.White : f.Piena ? Ui.C(scuro ? "#FF8A80" : "#C62828") : f.QuasiPiena ? Ui.C("#FB8C00") : f.Ordini > 0 ? T.Testo : Ui.C("#90A4AE");
            g.Add(new Label { Text = conteggio, FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = colConteggio, HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center }, 2, 0);

            var b = new Border
            {
                BackgroundColor = sfondo, Opacity = f.Passata && !scelta ? 0.45 : 1,
                Stroke = new SolidColorBrush(scelta ? Ui.C("#1E88E5") : f.Piena ? Ui.C("#E57373") : T.Bordo), StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = g
            };
            Ui.Tocco(b, async () => await ScegliAsync(f));
            return b;
        }

        private async Task ScegliAsync(FasciaOraria f)
        {
            if (_orario == f.Inizio) return;
            if (f.Piena && !await MessaggioBox.Domanda("FASCIA PIENA", $"Alle {f.Inizio:HH:mm} ci sono già {f.Ordini} ordini (massimo {f.Massimo}).\n\nInserire comunque?")) return;
            if (f.Passata && !await MessaggioBox.Domanda("ORARIO GIÀ PASSATO", $"La fascia delle {f.Inizio:HH:mm} è già iniziata.\n\nSceglierla comunque?")) return;
            _orario = f.Inizio;
            _errore.IsVisible = false;
            DisegnaFasce(scorri: false);
        }
    }
}
