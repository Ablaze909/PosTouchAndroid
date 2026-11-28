using PosTouch.App.Dialoghi;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    /// <summary>
    /// VenditaPage — ordine da asporto: stessa schermata del banco, la banda in alto dice tipo, numero, orario e cliente.
    /// ✏️ CLIENTE riapre la maschera; con "cliente a fine ordine" la maschera arriva prima di comanda o pagamento.
    /// </summary>
    public partial class VenditaPage
    {
        /// <summary>Titolo della banda ("🛵 CONSEGNA N° 13 · ORE 20:15") e dettaglio col cliente.</summary>
        private string TitoloAsporto(List<string> parti, bool nuovo)
        {
            var t = _sessione.Tavolo;
            var a = t.Asporto ?? new DatiAsporto();
            string tipo = a.Consegna ? "CONSEGNA" : "RITIRO";
            string ora = a.Orario.HasValue ? $" · ORE {a.Orario.Value:HH:mm}" : "";
            if (a.Orario.HasValue && ArchivioTavoli.GiornataLavorativa(a.Orario.Value) != ArchivioTavoli.GiornataLavorativa())
                ora = $" · {a.Orario.Value:dd/MM} ORE {a.Orario.Value:HH:mm}";
            string titolo = nuovo ? $"{(a.Consegna ? "Consegna" : "Ritiro")} n° {t.Numero}{ora.ToLowerInvariant()}" : $"{(a.Consegna ? "🛵" : "🚶")} {tipo} N° {t.Numero}{ora}";
            if (!a.Completo && string.IsNullOrWhiteSpace(a.Nome)) parti.Add("cliente e orario a fine ordine");
            else
            {
                if (!string.IsNullOrWhiteSpace(a.Nome)) parti.Add(a.Nome.Trim().ToUpperInvariant());
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Indirizzo)) parti.Add(a.Indirizzo.Trim());
                if (!string.IsNullOrWhiteSpace(a.Telefono)) parti.Add(a.Telefono.Trim());
            }
            return titolo;
        }

        private async void OnModificaAsporto(object sender, EventArgs e)
        {
            if (CombinazioneAperta() || _sessione?.IsAsporto != true || _venditaAvviata || _uscitaInCorso) return;
            await ChiediDatiAsportoAsync();
        }

        /// <summary>Maschera cliente e orario sull'ordine aperto: false = annullata o non salvata.</summary>
        private async Task<bool> ChiediDatiAsportoAsync()
        {
            var s = _sessione;
            var dati = await AsportoBox.Chiedi(s.Tavolo.Asporto, s.Tavolo.Id);
            if (dati == null || !ReferenceEquals(s, _sessione)) return false;
            EsitoTavolo esito;
            try { esito = s.ImpostaAsporto(dati); }
            catch (Exception ex)
            {
                LogManager.Error($"Dati asporto non salvati: {ex}");
                await MessaggioBox.Errore("ASPORTO", $"Cliente e orario NON salvati:\n{ex.Message}\n\nRiprova.");
                return false;
            }
            AggiornaPosto();
            await MostraAvvisiAsync(esito);   // variazione senza stampante
            return true;
        }

        /// <summary>
        /// Prima di comanda, NO STAMPA o pagamento: se l'ordine da asporto non ha ancora cliente e orario (cliente a fine ordine)
        /// si chiede adesso. Senza articoli non serve (l'ordine vuoto si chiude da solo). false = fermarsi.
        /// </summary>
        private async Task<bool> AsportoProntoAsync()
        {
            if (_sessione == null || !_sessione.AsportoDaCompletare) return true;
            if (!Carrello.Righe.Any(r => r.Tipo == TipoRiga.Prodotto)) return true;
            return await ChiediDatiAsportoAsync();
        }
    }
}
