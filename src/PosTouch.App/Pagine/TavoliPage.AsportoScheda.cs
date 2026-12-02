using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    public partial class TavoliPage
    {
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
                    var v = _v;
                    try
                    {
                        if (v.DaEvadere) await _p.MenuPagatoAsync(v);   // pagato, da ritirare / far partire: RITIRATO, AFFIDA…
                        else if (v.Pagato || _soloEvasi) await _p.MenuEvasoAsync(v);  // evaso / affidata: vedi, incassa, ↩ torna da fare
                        else await _p.ApriAsportoAsync(v.Numero);
                    }
                    catch (Exception ex)
                    {
                        // prima: un errore dell'archivio qui chiudeva l'app
                        PosTouch.Core.Diagnostica.LogManager.Error($"Tocco ordine asporto N° {v.Numero}: {ex}");
                        await MessaggioBox.Errore("ASPORTO", $"Operazione non riuscita:\n{ex.Message}");
                    }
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
