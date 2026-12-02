using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Vendita;

namespace PosTouch.App.Pagine
{
    /// <summary>VenditaPage — aiuti del pagamento: eliminacode, cassetto, comanda da banco, resto, attesa.</summary>
    public partial class VenditaPage
    {
        /// <summary>
        /// Numero eliminacode della vendita a video: se il documento non esce e si riprova si riusa lo stesso
        /// (prima ogni tentativo consumava un numero e il cliente si ritrovava saltato in coda).
        /// </summary>
        private int _eliminacodeInSospeso;

        private int NumeroEliminacode(List<RigaScontrino> righe)
        {
            // nel frattempo tolti gli articoli da comandare: niente numero (né ticket senza comanda); quello preso resta perso
            if (ContestoCassa.ComandaBanco.RigheDaComandare(righe).Count == 0) return 0;
            if (_eliminacodeInSospeso > 0) return _eliminacodeInSospeso;
            try { return _eliminacodeInSospeso = ContestoCassa.ComandaBanco.Prepara(righe); }
            catch (Exception ex)
            {
                // numero non preso (archivio occupato…): il documento esce lo stesso, senza numero in coda
                PosTouch.Core.Diagnostica.LogManager.Error($"Eliminacode: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// Cassetto aperto a mano dal programma (senza scontrino, o scontrino confermato dopo "verificare"): se l'RT
        /// non risponde lo si dice, invece di lasciare l'operatore davanti al cassetto chiuso.
        /// </summary>
        private async Task ApriCassettoConAvvisoAsync(Pagamento pagamento)
        {
            if (!Cfg.ApriCassetto || pagamento.Metodo == PosTouch.Core.Modelli.MetodiPagamento.Carta) return;
            bool aperto = false;
            try { aperto = (await Task.Run(() => ContestoCassa.FunzioniCassa.ApriCassettoAsync())).Ok; }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Cassetto: {ex.Message}"); }
            if (!aperto) await MessaggioBox.Avviso("CASSETTO", "Il cassetto non si è aperto (registratore non raggiungibile): aprilo con la chiave.");
        }

        /// <summary>Documento al banco uscito: accoda la comanda con l'eliminacode (avvisa se un'uscita non ha stampante).</summary>
        private static async Task InviaComandaBancoAsync(List<RigaScontrino> righe, int eliminacode, bool senzaDocumento = false, bool alBanco = false)
        {
            if (eliminacode <= 0)
            {
                if (!alBanco) return;   // al tavolo la comanda parte dal tavolo (con i suoi avvisi)
                // nessuna comanda partita: se è per un'uscita cancellata, lo si dice (prima nessuno lo sapeva)
                List<string> cancellate;
                try { cancellate = ContestoCassa.ComandaBanco.AvvisiSenzaNumero(righe); }
                catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Uscite cancellate al banco: {ex.Message}"); return; }
                if (cancellate.Count > 0) await MessaggioBox.Avviso("⚠️ COMANDA BANCO", string.Join("\n\n", cancellate));
                return;
            }
            List<string> avvisi;
            bool forza = senzaDocumento && ContestoCassa.ComandaBanco.InAppendice;   // il numero non è uscito in appendice
            try { avvisi = await Task.Run(() => ContestoCassa.ComandaBanco.Invia(righe, eliminacode, forza)); }
            catch (Exception ex)
            {
                // lo scontrino è già uscito: un errore qui non deve fermare la chiusura della vendita
                PosTouch.Core.Diagnostica.LogManager.Error($"Comanda banco N. {eliminacode} non accodata: {ex}");
                await MessaggioBox.Errore("⚠️ COMANDA BANCO", $"La comanda N. {eliminacode} non è stata mandata in produzione:\n{ex.Message}\n\nAvvisa la cucina/il bar.");
                return;
            }
            if (avvisi.Count > 0)
                await MessaggioBox.Avviso("⚠️ COMANDA BANCO", string.Join("\n\n", avvisi) + "\n\nImposta le stampanti in IMPOSTAZIONI → 🍽️ SALE E STAMPE → 🖨️ OPZIONI DI STAMPA.");
            if (forza) await MessaggioBox.Info("NUMERO CLIENTE", $"Documento non stampato: comunica al cliente il suo numero\n\nN° {eliminacode:D3}");
        }

        /// <summary>RESTO arancione nel riquadro del totale: resta finché non si batte l'articolo dopo (o si cambia posto).</summary>
        private void MostraRestoConTimer(int restoCent)
        {
            EtichettaResto.Text = $"€ {restoCent / 100m:F2}".Replace('.', ',');
            BarraResto.IsVisible = true;
            AggiornaRigaPosto();
        }

        private void NascondiResto()
        {
            if (!BarraResto.IsVisible) return;
            BarraResto.IsVisible = false;
            AggiornaRigaPosto();
        }

        private void MostraAttesa(bool visibile, string testo = null)
        {
            if (testo != null) TestoAttesa.Text = testo;
            Attesa.IsVisible = visibile;
        }
    }
}
