using PosTouch.App.Controlli;
using PosTouch.Core.Configurazione;

namespace PosTouch.App.Pagine
{
    public partial class SaleConfigPage
    {
        private static readonly string[] NomiIntervalli = ConfigAsporto.Intervalli.Select(m => $"{m} minuti").ToArray();
        private static readonly string[] ModiCampo = { "Nascosto", "Facoltativo", "Obbligatorio" };

        // ══════════════ 🛵 ASPORTO ══════════════

        private View SchedaAsporto()
        {
            var a = _c.Asporto;
            var v = new VerticalStackLayout { Spacing = 10 };

            v.Add(Card(new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    Spunta("Abilita asporto (scheda 🛵 ASPORTO nella sala)", a.Abilita, x => a.Abilita = x),
                    Spunta("Abilita consegna a domicilio (spento = solo ritiro)", a.AbilitaConsegna, x => a.AbilitaConsegna = x),
                    Spunta("Cliente e orario a fine ordine (la maschera si apre alla porta, prima della comanda)", a.ClienteAFineOrdine, x => a.ClienteAFineOrdine = x),
                    Spunta("Chiedi l'orario anche con \"solo nome\"", a.ChiediOrarioSoloNome, x => a.ChiediOrarioSoloNome = x),
                    new HorizontalStackLayout
                    {
                        Spacing = 10, Margin = new Thickness(0, 6, 0, 0),
                        Children =
                        {
                            new Label { Text = "Listino asporto:", FontSize = 15, VerticalOptions = LayoutOptions.Center },
                            InBox(Scelta("Listino asporto", Listini, a.Listino - 1, i => a.Listino = i + 1, 4))
                        }
                    }
                }
            }));

            // fasce orarie
            var fasce = new Grid { ColumnSpacing = 10, RowSpacing = 8, ColumnDefinitions = { new(new GridLength(260)), new(GridLength.Star) } };
            for (int i = 0; i < 5; i++) fasce.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            fasce.Add(Intestazione("FASCE ORARIE"), 0, 0);
            fasce.Add(new Label { Text = "Orario base (prima fascia):", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 1);
            fasce.Add(Campo(a.OrarioBase, t => a.OrarioBase = t, Keyboard.Text, 110, "18:30"), 1, 1);
            fasce.Add(new Label { Text = "Intervallo tra le fasce:", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 2);
            fasce.Add(InBox(Scelta("Intervallo", NomiIntervalli, Math.Max(0, Array.IndexOf(ConfigAsporto.Intervalli, a.IntervalloMinuti)),
                                   i => a.IntervalloMinuti = ConfigAsporto.Intervalli[i], 5)), 1, 2);
            fasce.Add(new Label { Text = "Ordini massimi per fascia:", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 3);
            fasce.Add(new HorizontalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    Campo(a.MaxOrdiniFascia.ToString(), t => a.MaxOrdiniFascia = int.TryParse(t, out var n) ? n : -1, Keyboard.Numeric, 90),
                    new Label { Text = "0 = nessun limite. Una fascia piena si può sempre forzare.", FontSize = 13, TextColor = Ui.C("#999999"), VerticalOptions = LayoutOptions.Center }
                }
            }, 1, 3);
            fasce.Add(new Label { Text = "Fine giornata lavorativa:", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 4);
            fasce.Add(new HorizontalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    Campo(_c.FineGiornata, t => _c.FineGiornata = t, Keyboard.Text, 110, "05:00"),
                    new Label { Text = "Vale per TUTTA la cassa: le fasce arrivano fino a quest'ora; numeri di comanda, eliminacode e asporto ripartono da 1; INCASSI DI OGGI partono da qui.", FontSize = 13, TextColor = Ui.C("#999999"), VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.WordWrap }
                }
            }, 1, 4);
            v.Add(Card(fasce));

            // stampa
            v.Add(Card(new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    Intestazione("STAMPA"),
                    Spunta("Dati del cliente in comanda (l'orario si stampa sempre)", a.ClienteInComanda, x => a.ClienteInComanda = x),
                    Spunta("Nome del cliente in doppia larghezza sulla comanda", a.ClienteDoppiaLarghezza, x => a.ClienteDoppiaLarghezza = x),
                    Spunta("Dati del cliente su conto e preconto", a.ClienteSuConto, x => a.ClienteSuConto = x),
                    Spunta("Avvisa la cucina se cambiano orario o cliente dopo la comanda (stampa VARIAZIONE)", a.AvvisaVariazioni, x => a.AvvisaVariazioni = x),
                    new HorizontalStackLayout
                    {
                        Spacing = 10, Margin = new Thickness(0, 6, 0, 0),
                        Children =
                        {
                            new Label { Text = "Aggiunte e variazioni:", FontSize = 15, VerticalOptions = LayoutOptions.Center },
                            InBox(Scelta("Aggiunte e variazioni", new[] { "Stampa solo le novità", "Ristampa l'ordine completo" }, a.OrdineCompleto ? 1 : 0, i => a.OrdineCompleto = i == 1, 1))
                        }
                    },
                    Ui.Testo("Le stampanti dell'asporto si scelgono in IMPOSTAZIONI → 🍽️ SALE E STAMPE → 🖨️ OPZIONI DI STAMPA, pagina \"Asporto\" (con le impostazioni per sala), come per le sale.", 13, "#999999")
                }
            }));

            // consegne: fattorini e foglio consegna
            v.Add(Card(new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    Intestazione("CONSEGNE A DOMICILIO"),
                    Spunta("Usa i fattorini (alla chiusura si sceglie chi porta la consegna o NON PARTE ANCORA; 🛵 AFFIDA per incassare al rientro)", a.UsaFattorini, x => a.UsaFattorini = x),
                    Spunta("Stampa il foglio consegna da solo quando la consegna parte (chiusura col fattorino o 🛵 AFFIDA)", a.FoglioAutomatico, x => a.FoglioAutomatico = x),
                    new HorizontalStackLayout
                    {
                        Spacing = 10, Margin = new Thickness(0, 6, 0, 0),
                        Children =
                        {
                            new Label { Text = "Copie del foglio consegna:", FontSize = 15, VerticalOptions = LayoutOptions.Center },
                            InBox(Scelta("Copie del foglio consegna", new[] { "1 copia", "2 copie" }, a.CopieFoglio - 1, i => a.CopieFoglio = i + 1, 2))
                        }
                    },
                    Ui.Testo("I fattorini sono gli operatori con la spunta \"Fattorino\" (Back office → OPERATORI). Il foglio esce sulla stampante PRECONTI della pagina Asporto (Stampe). Il tasto 🧾 FOGLIO in vendita lo stampa a richiesta.", 13, "#999999")
                }
            }));

            // campi della scheda cliente
            var campi = new Grid { ColumnSpacing = 10, RowSpacing = 6, ColumnDefinitions = { new(new GridLength(260)), new(GridLength.Star) } };
            campi.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            campi.Add(Intestazione("CAMPI DELLA SCHEDA CLIENTE (il nome è sempre obbligatorio)"), 0, 0);
            Grid.SetColumnSpan(campi.Children[0] as View, 2);
            int riga = 1;
            foreach (var (chiave, nome, _) in ConfigAsporto.ElencoCampi)
            {
                campi.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                string k = chiave;
                campi.Add(new Label { Text = nome + ":", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, riga);
                campi.Add(InBox(Scelta(nome, ModiCampo, (int)a.Modo(k), i => a.Campi[k] = i, 3)), 1, riga);
                riga++;
            }
            campi.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var nota = Ui.Testo("Indirizzo, citofono, scala, piano e interno valgono solo per la consegna; il telefono è obbligatorio solo per la consegna.", 13, "#999999");
            campi.Add(nota, 0, riga);
            Grid.SetColumnSpan(nota, 2);
            v.Add(Card(campi));
            return v;
        }

        /// <summary>Controlli dei valori dell'asporto prima di salvare (null = tutto a posto).</summary>
        private string ErroreAsporto()
        {
            var a = _c.Asporto;
            if (!TimeSpan.TryParse((a.OrarioBase ?? "").Trim(), out var b) || b < TimeSpan.Zero || b >= TimeSpan.FromDays(1))
                return "Asporto: orario base non valido (es. 18:30).";
            if (!TimeSpan.TryParse((_c.FineGiornata ?? "").Trim(), out var f) || f < TimeSpan.Zero || f >= TimeSpan.FromDays(1))
                return "Fine giornata non valida (es. 05:00).";
            if (a.MaxOrdiniFascia < 0 || a.MaxOrdiniFascia > 999) return "Asporto: ordini massimi per fascia da 0 a 999.";
            return null;
        }
    }
}
