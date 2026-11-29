using PosTouch.App.Controlli;

namespace PosTouch.App.Dialoghi
{
    /// <summary>Scelta quando il documento CERTAMENTE non è uscito (registratore o stampante del conto).</summary>
    public enum SceltaNonEmesso { Annulla, Riprova, SalvaSenza }

    /// <summary>
    /// Scontrino (o conto) non emesso: 🔁 RIPROVA rifà subito il documento con lo stesso pagamento,
    /// 💾 SALVA SENZA … registra la vendita senza documento (come il PC), ANNULLA lascia tutto a video.
    /// Compare solo quando è sicuro che il documento non è uscito: quando non si sa resta la domanda "è stato stampato?".
    /// </summary>
    public class NonEmessoBox : DialogoBase<SceltaNonEmesso>
    {
        public NonEmessoBox(string titolo, string messaggio, string testoSalva)
        {
            var t = StileFinestre.T;
            var corpo = new VerticalStackLayout { Spacing = 12 };
            corpo.Add(StileFinestre.Intestazione(StileFinestre.IcoAvviso, titolo, null, () => Chiudi(SceltaNonEmesso.Annulla)));
            corpo.Add(new ScrollView
            {
                MaximumHeightRequest = 260,
                Content = new Label { Text = messaggio, FontSize = 16, TextColor = t.Testo, LineBreakMode = LineBreakMode.WordWrap }
            });
            var riprova = StileFinestre.TastoPrincipale("🔁 RIPROVA", (s, e) => Chiudi(SceltaNonEmesso.Riprova), Ui.C("#2E7D32"), 64);
            riprova.FontSize = 22;
            corpo.Add(riprova);
            var salva = StileFinestre.TastoSecondario(testoSalva, (s, e) => Chiudi(SceltaNonEmesso.SalvaSenza));
            corpo.Add(StileFinestre.Azioni(StileFinestre.TastoSecondario("ANNULLA", (s, e) => Chiudi(SceltaNonEmesso.Annulla)), salva));
            var riquadro = StileFinestre.Scheda(corpo);
            Content = riquadro;
            Dimensiona(riquadro, 560);
        }

        protected internal override SceltaNonEmesso ValoreAnnullato => SceltaNonEmesso.Annulla;
        public override void Indietro() => Chiudi(SceltaNonEmesso.Annulla);

        public static Task<SceltaNonEmesso> Chiedi(string titolo, string messaggio, string testoSalva) =>
            Dialogo.Mostra(new NonEmessoBox(titolo, messaggio, testoSalva));
    }
}
