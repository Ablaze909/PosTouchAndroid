using System.Net;
using Microsoft.Maui.Controls.Shapes;
using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;

namespace PosTouch.App.Pagine
{
    public partial class SaleConfigPage
    {
        // ══════════════ STAMPANTI ══════════════

        private View SchedaOpzioni()
        {
            var v = new VerticalStackLayout { Spacing = 10 };
            v.Add(Card(new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    Spunta("Abilita stampa comande", _c.AbilitaComande, x => _c.AbilitaComande = x),
                    Spunta("Stampa riepilogo altri centri in fondo alla comanda", _c.StampaRiepilogoAltriCentri, x => _c.StampaRiepilogoAltriCentri = x),
                    Spunta("Accorpa righe uguali in comanda", _c.AccorpaStampaComanda, x => _c.AccorpaStampaComanda = x),
                    Spunta("Stampa gli storni anche con 🚫 NO STAMPA", _c.StampaStorniConNoStampa, x => _c.StampaStorniConNoStampa = x),
                }
            }));
            var stili = new Grid { ColumnSpacing = 10, RowSpacing = 8, ColumnDefinitions = { new(new GridLength(240)), new(GridLength.Star) } };
            for (int i = 0; i < 7; i++) stili.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            stili.Add(new Label { Text = "Stile articoli:", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 0);
            stili.Add(InBox(Scelta("Stile articoli in comanda", Stili, Math.Clamp(_c.StileComandaProdotto - 1, 0, 11), i => _c.StileComandaProdotto = i + 1)), 1, 0);
            stili.Add(new Label { Text = "Stile separatori portata:", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 1);
            stili.Add(InBox(Scelta("Stile separatori", Stili, Math.Clamp(_c.StileComandaSeparatore - 1, 0, 11), i => _c.StileComandaSeparatore = i + 1)), 1, 1);
            stili.Add(new Label { Text = "Stile varianti e lavorazioni:", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 2);
            stili.Add(InBox(Scelta("Stile varianti", Stili, Math.Clamp(_c.StileComandaVariante - 1, 0, 11), i => _c.StileComandaVariante = i + 1)), 1, 2);
            stili.Add(new Label { Text = "Stile gusti (combinazioni):", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 3);
            stili.Add(InBox(Scelta("Stile gusti", Stili, Math.Clamp(_c.StileComandaGusto - 1, 0, 11), i => _c.StileComandaGusto = i + 1)), 1, 3);
            stili.Add(new Label { Text = "Stile descrizione lunga:", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 4);
            stili.Add(InBox(Scelta("Stile descrizione lunga", Stili, Math.Clamp(_c.StileComandaLunga - 1, 0, 11), i => _c.StileComandaLunga = i + 1)), 1, 4);
            stili.Add(new Label { Text = "Cicalino comande:", FontSize = 16, VerticalOptions = LayoutOptions.Center }, 0, 5);
            stili.Add(InBox(Scelta("Cicalino", Cicalini, Math.Clamp(_c.CicalinoComande, 0, 4), i => _c.CicalinoComande = i)), 1, 5);
            stili.Add(Ui.Tasto("🎨 TEST STILI STAMPA", "#6A1B9A", fontSize: 16, altezza: 50, clic: async (s, e) => await TestStiliAsync()), 1, 6);
            v.Add(Card(stili));
            v.Add(Card(new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    Spunta("Abilita portate (caselle INIZIO / SEGUE sotto lo scontrino e ⏩ AVANZA al tavolo)", _c.AbilitaPortate, x => _c.AbilitaPortate = x),
                    Spunta("Al pagamento chiedi se avanzare le portate in attesa (spenta = si paga senza avanzarle)", _c.ChiediPortateAlPagamento, x => _c.ChiediPortateAlPagamento = x),
                    Spunta("Abilita 🔀 SPOSTA tavolo", _c.AbilitaSpostaTavolo, x => _c.AbilitaSpostaTavolo = x),
                    Spunta("Abilita 🔀 SPOSTA CONTO (un conto cliente passa su un tavolo; chiede i coperti della sala)", _c.AbilitaSpostaConto, x => _c.AbilitaSpostaConto = x),
                    Spunta("Abilita 🔗 UNISCI conti", _c.AbilitaUnisciConti, x => _c.AbilitaUnisciConti = x),
                    new Label { Text = "Separatori portate, in ordine (separati da virgola):", FontSize = 15 },
                    Campo(string.Join(", ", _c.SeparatoriPortate), t => _c.SeparatoriPortate = t.Split(',').Select(x => x.Trim().ToUpperInvariant())
                                                                  .Select(x => x.Replace("SUBITO", "").Trim())   // parola riservata alla prima uscita: "SECONDI SUBITO" partiva subito
                                                                  .Where(x => x.Length > 0).Distinct().ToList(),
                          segnaposto: "SEGUE, SEGUE 2, SEGUE 3")
                }
            }));
            return v;
        }

        /// <summary>🎨 Stampa i 12 stili numerati e un esempio di comanda con gli stili scelti (anche non ancora salvati).</summary>
        private async Task TestStiliAsync()
        {
            var stampanti = ContestoCassa.Impostazioni.Stampe?.StampantiConNome() ?? new List<PosTouch.Core.Configurazione.StampanteRete>();
            if (stampanti.Count == 0) { await MessaggioBox.Avviso("TEST STILI", "Nessuna stampante in Gestione porte TCP/IP."); return; }
            int k = await SceltaBox.Testi("🎨 TEST STILI: su quale stampante?", stampanti.Select(s => s.Nome).ToList(), 1);
            if (k < 0 || k >= stampanti.Count) return;
            var st = stampanti[k];
            var dati = PosTouch.Core.Stampa.Finitura.Applica(
                PosTouch.Core.Stampa.LayoutComanda.ProvaStili(_c.StileComandaProdotto, _c.StileComandaVariante, _c.StileComandaSeparatore, _c.StileComandaGusto, _c.StileComandaLunga),
                new ParametriStampa { IP = st.IP, Porta = st.Porta }, 0);
            string errore = await PosTouch.Core.Stampa.AccessoStampanti.InviaAsync(st.IP, st.Porta, dati, TimeSpan.FromSeconds(10));
            if (errore != null) await MessaggioBox.Errore("TEST STILI", $"{st.Nome}:\n{PosTouch.Core.Stampa.ErroriStampa.Breve(errore)}");
        }
    }
}
