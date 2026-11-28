using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Sale;

namespace PosTouch.App.Dialoghi
{
    /// <summary>
    /// AsportoBox — passo 2, ORARIO: proposta in grande (si conferma con un tocco), sotto le fasce dalla corrente in avanti
    /// (ora, barra di riempimento, ordini/massimo) per cambiarla, nota dell'ordine. Le righe si costruiscono una volta
    /// per giorno: la scelta cambia solo i colori (niente scatti). Piena o già iniziata si sceglie con conferma.
    /// </summary>
    public partial class AsportoBox
    {
        private sealed class RigaFascia
        {
            public FasciaOraria F;
            public Border Riquadro, Pieno, Fondo;
            public Label Ora, Conta;
            public Border ContaPill;
        }

        private View _passo2;
        private readonly VerticalStackLayout _fasce = new VerticalStackLayout { Spacing = 5 };
        private ScrollView _scorriFasce;
        private readonly Label _grandeOra = new Label { FontSize = 46, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        private readonly Label _grandeInfo = new Label { FontSize = 14, VerticalOptions = LayoutOptions.Center };
        /// <summary>Avviso sulla fascia scelta (quasi piena / piena): si vede subito, senza spostare l'orario.</summary>
        private readonly Label _grandeAvviso = new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Colors.White };
        private readonly Border _grandeAvvisoPill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, Padding = new Thickness(10, 3), HorizontalOptions = LayoutOptions.Start, Margin = new Thickness(0, 4, 0, 0), IsVisible = false };
        private readonly Label _giornoTesto = new Label { FontSize = 14, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center, WidthRequest = 110 };
        private Border _grande;
        private Button _conferma;
        private Entry _nota;
        private Label _errore2;
        private DateTime? _orario;
        private bool _orarioPronto;
        private int _giorno;                    // 0 = oggi (giornata lavorativa), fino a 6 giorni avanti
        private readonly Dictionary<DateTime, RigaFascia> _righeFasce = new Dictionary<DateTime, RigaFascia>();

        private DateTime Oggi => FasceAsporto.Giornata(CfgSale, DateTime.Now);
        private int Passo => ConfigAsporto.Intervalli.Contains(Cfg.IntervalloMinuti) ? Cfg.IntervalloMinuti : ConfigAsporto.IntervalloPredefinito;

        private void MostraPasso2()
        {
            _inPasso2 = true;
            _passo2 ??= CostruisciPasso2();
            _icona.Text = "\U000F0150";   // orologio
            AggiornaTitolo();
            if (!_orarioPronto)
            {
                _orarioPronto = true;
                if (_d.Orario.HasValue)
                {
                    _orario = _d.Orario;
                    _giorno = Math.Clamp((int)(FasceAsporto.Giornata(CfgSale, _d.Orario.Value) - Oggi).TotalDays, 0, 6);
                }
                else
                {
                    // primo giorno con una fascia libera (dopo la chiusura delle fasce di stasera si propone domani)
                    for (int g = 0; g <= 1 && _orario == null; g++)
                    {
                        var p = FasceAsporto.Proposta(Fasce(Oggi.AddDays(g)), DateTime.Now);
                        if (p != null) { _orario = p.Inizio; _giorno = g; }
                    }
                }
                DisegnaFasce();
            }
            _errore2.IsVisible = false;
            _passo.Content = _passo2;
            Dimensiona(_riquadro, 680, 640);
            ScorriAllaScelta();
        }

        private View CostruisciPasso2()
        {
            var t = T;
            _grandeOra.TextColor = Colors.White;
            _grandeInfo.TextColor = Colors.White;
            _giornoTesto.TextColor = t.Testo;

            // orario proposto in grande, con il giorno
            _grandeAvvisoPill.Content = _grandeAvviso;
            var info = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { _grandeOra, _grandeInfo, _grandeAvvisoPill } };
            _grande = new Border
            {
                StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 14 }, Padding = new Thickness(18, 6),
                Content = info
            };
            var giorni = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { Freccia("‹", -1), _giornoTesto, Freccia("›", +1) } };
            var testa = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10 };
            testa.Add(_grande, 0, 0);
            testa.Add(giorni, 1, 0);

            _scorriFasce = new ScrollView { Content = _fasce };
            var titoloFasce = new Label
            {
                Text = Cfg.MaxOrdiniFascia > 0 ? $"CAMBIA ORARIO · max {Cfg.MaxOrdiniFascia} ordini per fascia" : "CAMBIA ORARIO",
                FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = t.Muto
            };

            _nota = new Entry
            {
                Text = _d.NotaOrdine, Placeholder = "Nota per questo ordine (facoltativa, es. pizze tagliate)", FontSize = 15,
                TextColor = t.Testo, PlaceholderColor = t.Muto, BackgroundColor = Colors.Transparent, MaxLength = 120
            };
            var nota = new Border
            {
                BackgroundColor = t.Campo, Stroke = new SolidColorBrush(t.Bordo), StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 10 }, Padding = new Thickness(10, 0), Content = _nota
            };
            _errore2 = new Label { FontSize = 13, TextColor = Ui.C("#D32F2F"), IsVisible = false };
            _conferma = StileFinestre.TastoPrincipale("CONFERMA", async (s, e) => await ConfermaOrarioAsync(), null, 56);
            _conferma.FontSize = 18;
            var indietro = StileFinestre.TastoSecondario("‹  CLIENTE", async (s, e) => { await Ui.ChiudiTastieraAsync(this); MostraPasso1(); }, 56);

            // l'elenco delle fasce prende lo spazio che resta (schermo piccolo o tastiera aperta: scorre, niente si sovrappone)
            var g = new Grid
            {
                RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) },
                RowSpacing = 10
            };
            g.Add(testa, 0, 0);
            g.Add(titoloFasce, 0, 1);
            g.Add(_scorriFasce, 0, 2);
            g.Add(nota, 0, 3);
            g.Add(_errore2, 0, 4);
            g.Add(StileFinestre.Azioni(indietro, _conferma), 0, 5);
            return g;
        }

        private Button Freccia(string testo, int passo)
        {
            var b = StileFinestre.TastoSecondario(testo, (s, e) =>
            {
                int n = Math.Clamp(_giorno + passo, 0, 6);
                if (n == _giorno) return;
                _giorno = n;
                DisegnaFasce();
                ScorriAllaScelta();
            }, 44);
            b.WidthRequest = 46; b.FontSize = 22;
            return b;
        }

        private List<FasciaOraria> Fasce(DateTime giorno)
        {
            var da = giorno.AddMinutes(CfgSale.MinutiFineGiornata);
            Dictionary<DateTime, int> conteggi;
            try { conteggi = ContestoCassa.Tavoli.ConteggiFasce(CfgSale, da.AddHours(-1), da.AddDays(1).AddHours(1), _tavoloId); }
            catch (Exception ex) { conteggi = new Dictionary<DateTime, int>(); PosTouch.Core.Diagnostica.LogManager.Error($"Fasce asporto: {ex.Message}"); }
            return FasceAsporto.Genera(CfgSale, giorno, conteggi, DateTime.Now);
        }

        /// <summary>Righe del giorno scelto: oggi solo dalla fascia in corso in avanti (più l'orario già dato, se passato).</summary>
        private void DisegnaFasce()
        {
            var giorno = Oggi.AddDays(_giorno);
            _giornoTesto.Text = (_giorno == 0 ? "oggi " : _giorno == 1 ? "domani " : giorno.ToString("ddd ", new System.Globalization.CultureInfo("it-IT"))) + giorno.ToString("dd/MM");
            var adesso = DateTime.Now;
            var fasce = Fasce(giorno).Where(f => f.Inizio.AddMinutes(Passo) > adesso || f.Inizio == _orario).ToList();
            int scala = Math.Max(Cfg.MaxOrdiniFascia, Math.Max(5, fasce.Count == 0 ? 0 : fasce.Max(f => f.Ordini)));

            _fasce.BatchBegin();
            _fasce.Children.Clear();
            _righeFasce.Clear();
            if (fasce.Count == 0)
                _fasce.Add(new Label { Text = "Nessuna fascia libera in questo giorno: usa › per i giorni dopo.", FontSize = 13, TextColor = T.Muto, Margin = new Thickness(4, 8) });
            foreach (var f in fasce)
            {
                var r = CreaRiga(f, scala);
                _righeFasce[f.Inizio] = r;
                _fasce.Add(r.Riquadro);
            }
            _fasce.BatchCommit();
            AggiornaGrande();
        }

        private RigaFascia CreaRiga(FasciaOraria f, int scala)
        {
            var r = new RigaFascia { F = f };
            var g = new Grid { ColumnDefinitions = { new(new GridLength(64)), new(GridLength.Star), new(new GridLength(56)) }, ColumnSpacing = 10, Padding = new Thickness(12, 0), HeightRequest = 42 };
            r.Ora = new Label { Text = f.Inizio.ToString("HH:mm"), FontSize = 18, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
            g.Add(r.Ora, 0, 0);
            double quota = Math.Clamp(f.Ordini / (double)Math.Max(1, scala), 0, 1);
            var barra = new Grid { HeightRequest = 8, VerticalOptions = LayoutOptions.Center, ColumnSpacing = 0 };
            barra.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(quota, 0.0001), GridUnitType.Star)));
            barra.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(1 - quota, 0.0001), GridUnitType.Star)));
            r.Fondo = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 4 } };
            barra.Add(r.Fondo, 0, 0); Grid.SetColumnSpan(r.Fondo, 2);
            r.Pieno = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 4 }, IsVisible = f.Ordini > 0 };
            barra.Add(r.Pieno, 0, 0);
            g.Add(barra, 1, 0);
            r.Conta = new Label
            {
                Text = f.Massimo > 0 ? $"{f.Ordini}/{f.Massimo}" : f.Ordini > 0 ? $"{f.Ordini}" : "—",
                FontSize = 14, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center
            };
            r.ContaPill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, Padding = new Thickness(6, 2), HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Content = r.Conta };
            g.Add(r.ContaPill, 2, 0);
            r.Riquadro = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = g };
            Colora(r);
            Ui.Tocco(r.Riquadro, async () => await ScegliAsync(r.F));
            return r;
        }

        /// <summary>Colori di una riga (scelta, piena, quasi piena, iniziata): si cambiano solo questi al tocco.</summary>
        private void Colora(RigaFascia r)
        {
            var f = r.F;
            bool scelta = _orario == f.Inizio;
            bool scuro = StilePagine.Scuro;
            r.Riquadro.BackgroundColor = scelta ? Ui.C(ColoreTipo) : f.Piena ? Ui.C(scuro ? "#5A2F33" : "#FFEBEE") : T.Tasto;
            r.Riquadro.Stroke = new SolidColorBrush(scelta ? Ui.C(ColoreTipo) : f.Piena ? Ui.C("#E57373") : T.Bordo);
            r.Riquadro.Opacity = f.Passata && !scelta ? 0.5 : 1;
            r.Ora.TextColor = scelta ? Colors.White : T.Testo;
            r.Fondo.BackgroundColor = Ui.C(scelta ? "#40FFFFFF" : scuro ? "#263238" : "#E3E8EB");
            // pieno/quasi pieno restano rosso/arancio anche sulla fascia scelta (prima, scelta, diventava tutto bianco)
            string stato = f.Piena ? "#E53935" : f.QuasiPiena ? "#FB8C00" : null;
            r.Pieno.BackgroundColor = Ui.C(stato ?? (scelta ? "#FDFEFF" : "#43A047"));
            if (scelta)
            {
                r.ContaPill.BackgroundColor = stato != null ? Ui.C(stato) : Colors.Transparent;
                r.Conta.TextColor = Colors.White;
            }
            else
            {
                r.ContaPill.BackgroundColor = Colors.Transparent;
                r.Conta.TextColor = f.Piena ? Ui.C(scuro ? "#FF8A80" : "#C62828") : f.QuasiPiena ? Ui.C("#FB8C00") : f.Ordini > 0 ? T.Testo : Ui.C("#90A4AE");
            }
        }

        /// <summary>Riquadro grande e tasto CONFERMA con l'orario scelto.</summary>
        private void AggiornaGrande()
        {
            _grande.BackgroundColor = Ui.C(_orario.HasValue ? ColoreTipo : "#90A4AE");
            if (_orario == null)
            {
                _grandeOra.Text = "--:--";
                _grandeInfo.Text = "scegli l'orario qui sotto";
                _conferma.Text = "CONFERMA";
                _grandeAvvisoPill.IsVisible = false;
                return;
            }
            var o = _orario.Value;
            int g = (int)(FasceAsporto.Giornata(CfgSale, o) - Oggi).TotalDays;
            string giorno = g == 0 ? "oggi" : g == 1 ? "domani" : o.ToString("ddd dd/MM", new System.Globalization.CultureInfo("it-IT"));
            _grandeOra.Text = o.ToString("HH:mm");
            string conteggio = _righeFasce.TryGetValue(o, out var r) && r.F.Ordini > 0
                ? (r.F.Massimo > 0 ? $" · già {r.F.Ordini}/{r.F.Massimo} ordini" : $" · già {r.F.Ordini} ordini") : " · nessun altro ordine";
            _grandeInfo.Text = (_d.Consegna ? "consegna " : "ritiro ") + giorno + conteggio;
            var f = r?.F;
            _grandeAvvisoPill.IsVisible = f != null && (f.Piena || f.QuasiPiena);
            if (_grandeAvvisoPill.IsVisible)
            {
                _grandeAvviso.Text = f.Piena ? $"⚠  FASCIA PIENA ({f.Ordini}/{f.Massimo}): questo ordine va oltre il limite" : $"⚠  QUASI PIENA: resta 1 posto";
                _grandeAvvisoPill.BackgroundColor = Ui.C(f.Piena ? "#C62828" : "#EF6C00");
            }
            _conferma.Text = $"CONFERMA {o:HH:mm}";
        }

        private void ScorriAllaScelta()
        {
            if (_orario == null || !_righeFasce.TryGetValue(_orario.Value, out var r)) return;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), async () =>
            {
                // posizione della riga già calcolata: la fascia scelta in alto, con quella prima visibile sopra
                try { await _scorriFasce.ScrollToAsync(0, Math.Max(0, r.Riquadro.Y - 50), false); } catch { }
            });
        }

        private async Task ScegliAsync(FasciaOraria f)
        {
            if (_orario == f.Inizio) return;
            if (f.Piena && !await MessaggioBox.Domanda("FASCIA PIENA", $"Alle {f.Inizio:HH:mm} ci sono già {f.Ordini} ordini (massimo {f.Massimo}).\n\nInserire comunque?")) return;
            if (f.Passata && !await MessaggioBox.Domanda("ORARIO GIÀ INIZIATO", $"La fascia delle {f.Inizio:HH:mm} è già iniziata.\n\nSceglierla comunque?")) return;
            var prima = _orario.HasValue && _righeFasce.TryGetValue(_orario.Value, out var p) ? p : null;
            _orario = f.Inizio;
            if (prima != null) Colora(prima);
            if (_righeFasce.TryGetValue(f.Inizio, out var nuova)) Colora(nuova);
            _errore2.IsVisible = false;
            AggiornaGrande();
        }

        private async Task ConfermaOrarioAsync()
        {
            await Ui.ChiudiTastieraAsync(this);
            if (_orario == null)
            {
                _errore2.Text = "Scegli l'orario.";
                _errore2.IsVisible = true;
                return;
            }
            Concludi(_orario, _nota.Text ?? "");
        }
    }
}
