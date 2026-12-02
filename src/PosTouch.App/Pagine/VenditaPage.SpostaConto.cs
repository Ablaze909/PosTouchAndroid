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
            SessioneTavolo dest;
            if (occupato == null)
            {
                try { _sessione.Sposta(sala, numero, nome); }
                catch (Exception ex) { ProgrammaBozza(); await MessaggioBox.Errore("SPOSTA CONTO", ex.Message); return; }   // il conto resta aperto
                dest = ContestoCassa.ApriTavolo(sala, numero);
            }
            else
            {
                try { _sessione.EsciSenzaInvio(); }   // conto salvato: le sue righe passano al tavolo
                catch (Exception ex) { ProgrammaBozza(); await MessaggioBox.Errore("SPOSTA CONTO", ex.Message); return; }
                dest = ContestoCassa.ApriTavolo(sala, numero);
                try { dest.Unisci(new[] { contoId }); }
                catch (Exception ex)
                {
                    // il conto è salvato e resta nei CONTI: si torna alla sala senza perdere niente
                    try { dest.EsciSenzaInvio(); } catch { }
                    await MessaggioBox.Errore("SPOSTA CONTO", $"{ex.Message}\n\nIl conto {conto} è rimasto nei CONTI.");
                    await TornaAllaSalaAsync();
                    return;
                }
            }
            PosTouch.Core.Diagnostica.LogManager.Info($"SPOSTA CONTO {conto} → {nome}{(occupato != null ? " (unito)" : "")}");
            CollegaCarrello(dest);
            // sempre la domanda dei coperti, col coperto della sala di arrivo (se la sala ne ha uno)
            await ChiediCopertiAsync(dest, $"🍽️ QUANTI COPERTI?\n{dest.NomeTavolo} (era il conto {conto})");
        }
    }
}
