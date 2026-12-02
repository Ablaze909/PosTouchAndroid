using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    public partial class VenditaPage
    {
        /// <summary>
        /// 🔀 SPOSTA CONTO: il cliente con il conto aperto si siede a un tavolo. Tavolo libero = il conto diventa quel tavolo;
        /// occupato = (dopo conferma) il conto si unisce al tavolo. Poi si apre il tavolo e si chiedono i coperti della sala.
        /// </summary>
        private async Task SpostaContoAsync()
        {
            if (!UscitaPossibile()) return;   // doppio tocco, uscita, combinazione aperta o pagamento in corso
            _uscitaInCorso = true;
            try { await SpostaContoInternoAsync(); }
            finally { _uscitaInCorso = false; }
        }

        private async Task SpostaContoInternoAsync()
        {
            string conto = _sessione.NomeTavolo;
            (int sala, int numero, string nome)? scelta;
            try { scelta = await SceltaTavoloBox.SpostaConto(_sessione.Tavolo.Numero, conto); }
            catch (Exception ex) { await MessaggioBox.Errore("SPOSTA CONTO", ex.Message); return; }
            if (scelta == null) return;
            var (sala, numero, nome) = scelta.Value;
            if (!Carrello.HaArticoli) { await MessaggioBox.Avviso("SPOSTA CONTO", "Il conto è vuoto: non c'è niente da spostare."); return; }

            TavoloAperto occupato;
            try { occupato = ContestoCassa.Tavoli.Aperti().FirstOrDefault(t => t.Occupato && t.SalaId == sala && t.Numero == numero); }
            catch (Exception ex) { await MessaggioBox.Errore("SPOSTA CONTO", $"Archivio tavoli non leggibile:\n{ex.Message}"); return; }
            if (occupato != null && !await MessaggioBox.Domanda("🔀 TAVOLO GIÀ OCCUPATO",
                    $"{nome} è già occupato (€ {occupato.TotaleCent / 100m:N2}).\n\nIl conto {conto} (€ {Carrello.TotaleCent / 100m:N2}) viene UNITO a {nome}.\n\nProcedo ugualmente?")) return;

            _timerBozza?.Stop();
            long contoId = _sessione.Tavolo.Id;
            SessioneTavolo dest = null;
            if (occupato == null)
            {
                // soloSeLibero: se nel frattempo il tavolo è stato occupato, errore (mai uno scambio col conto)
                try { _sessione.Sposta(sala, numero, nome, soloSeLibero: true); }
                catch (Exception ex) { ProgrammaBozza(); await MessaggioBox.Errore("SPOSTA CONTO", ex.Message); return; }   // il conto resta aperto
            }
            else
            {
                try { _sessione.EsciSenzaInvio(); }   // conto salvato: le sue righe passano al tavolo
                catch (Exception ex) { ProgrammaBozza(); await MessaggioBox.Errore("SPOSTA CONTO", ex.Message); return; }
                try
                {
                    dest = ContestoCassa.ApriTavolo(sala, numero);
                    dest.Unisci(new[] { contoId });
                }
                catch (Exception ex)
                {
                    // conto salvato: se l'unione non è avvenuta resta nei CONTI, se è avvenuta le righe sono già nel tavolo
                    try { dest?.EsciSenzaInvio(); } catch { }
                    bool contoAncoraLi = true;
                    try { contoAncoraLi = ContestoCassa.Tavoli.Aperti().Any(t => t.Id == contoId && t.Occupato); } catch { }
                    await MessaggioBox.Errore("SPOSTA CONTO", contoAncoraLi
                        ? $"{ex.Message}\n\nIl conto {conto} è rimasto nei CONTI."
                        : $"{ex.Message}\n\nGli articoli del conto {conto} sono già in {nome}: aprilo dalla sala e controlla.");
                    await TornaAllaSalaAsync();
                    return;
                }
            }
            PosTouch.Core.Diagnostica.LogManager.Info($"SPOSTA CONTO {conto} → {nome}{(occupato != null ? " (unito)" : "")}");
            try
            {
                dest ??= ContestoCassa.ApriTavolo(sala, numero);
                CollegaCarrello(dest);
            }
            catch (Exception ex)
            {
                // spostamento già fatto e salvato: si torna in sala, il tavolo si riapre da lì (mai restare sul conto chiuso)
                PosTouch.Core.Diagnostica.LogManager.Error($"SPOSTA CONTO: {nome} non aperto dopo lo spostamento: {ex.Message}");
                await MessaggioBox.Errore("SPOSTA CONTO", $"Il conto {conto} è stato spostato in {nome}, ma il tavolo non si è aperto:\n{ex.Message}\n\nAprilo dalla sala.");
                await TornaAllaSalaAsync();
                return;
            }
            // sempre la domanda dei coperti, col coperto della sala di arrivo (se la sala ne ha uno);
            // con coperti già presenti si chiede quanti AGGIUNGERNE e si dice quanti ce ne sono
            int idCoperto = dest.Sala?.CopertoProdottoId ?? 0;
            decimal gia = idCoperto > 0 ? dest.Carrello.Righe.Where(r => r.Tipo == PosTouch.Core.Modelli.TipoRiga.Prodotto && r.ProdottoId == idCoperto).Sum(r => r.Quantita) : 0;
            await ChiediCopertiAsync(dest, gia > 0
                ? $"🍽️ COPERTI DA AGGIUNGERE?\n{dest.NomeTavolo}: già {gia:0.###} coperti (era il conto {conto})"
                : $"🍽️ QUANTI COPERTI?\n{dest.NomeTavolo} (era il conto {conto})");
        }
    }
}
