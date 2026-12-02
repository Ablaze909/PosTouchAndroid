using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Modelli;
using PosTouch.Core.Vendita;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    /// <summary>
    /// VenditaPage — VAR＋ / VAR﹣ (varianti della categoria sull'articolo selezionato o sull'ultimo)
    /// e, al tavolo, 🔀 SPOSTA / 🔗 UNISCI (come VenditaContoClienteDialog del PC).
    /// </summary>
    public partial class VenditaPage
    {
        private void OnVariantePiu(object sender, EventArgs e) => _ = ApplicaVarianteAsync(true);
        private void OnVarianteMeno(object sender, EventArgs e) => _ = ApplicaVarianteAsync(false);

        private async Task ApplicaVarianteAsync(bool aggiunta)
        {
            if (ContestoCassa.ServizioVendita.InCorso || _venditaAvviata) return;
            bool inCombinazione = _combinazione != null && _combinazione.Presente;
            var target = Varianti.TrovaTarget(Carrello, PrimaSelezionata(), inCombinazione, out string errore);
            if (target == null) { await MessaggioBox.Avviso("VARIANTI", errore); return; }

            int categoria = target.CategoriaId;
            var disponibili = categoria > 0 ? ContestoCassa.Catalogo.VariantiDi(categoria) : new List<Variante>();
            if (disponibili.Count == 0)
            {
                await MessaggioBox.Avviso("VARIANTI", "Nessuna variante configurata per questa categoria.\n\nCreale in BACK OFFICE → 🧩 VARIANTI.");
                return;
            }
            var scelte = await VariantiBox.Scegli(disponibili, aggiunta, target.Descrizione.Trim());
            if (scelte == null || scelte.Count == 0) return;
            if (ContestoCassa.ServizioVendita.InCorso || _venditaAvviata) return;
            if (!Carrello.Righe.Contains(target)) return;   // il carrello è cambiato nel frattempo

            // più pezzi sulla stessa riga: la variante vale per tutti o per uno solo?
            if (PuoSeparare(target))
            {
                int pezzi = (int)target.Quantita;
                int k = await SceltaBox.Testi($"{target.Descrizione.Trim()} × {pezzi}", new List<string> { "SOLO 1 PEZZO", $"TUTTI I {pezzi} PEZZI" }, 2);
                if (k < 0) return;
                if (k == 0) target = Carrello.SeparaUnPezzo(target) ?? target;
            }
            // "combinazione aperta" vale solo per i gusti di QUELLA combinazione: un gusto di una pizza già chiusa va ricalcolato
            bool dellaAperta = inCombinazione && (target.Tipo != TipoRiga.Gusto || Carrello.PadreDi(target) == _combinazione.Padre);
            string err = Varianti.ApplicaTutte(Carrello, target, scelte, aggiunta, dellaAperta);
            if (err != null) await MessaggioBox.Avviso("VARIANTI", err);
            foreach (var r in Carrello.Righe) r.Selezionata = false;
            if (inCombinazione) AggiornaCombinazione();
        }

        /// <summary>Articolo normale con più pezzi interi (non a peso, non combinazione, non comandato).</summary>
        private bool PuoSeparare(RigaScontrino r) =>
            r.Tipo == TipoRiga.Prodotto && !r.Comandata && !r.IsAPeso && r.Quantita >= 2 && r.Quantita == decimal.Truncate(r.Quantita)
            && !Carrello.FigliDi(r).Any(f => f.Tipo == TipoRiga.Gusto);

        // ══════════════ 🔀 SPOSTA / 🔗 UNISCI ══════════════

        private async void OnSposta(object sender, EventArgs e)
        {
            if (!UscitaPossibile()) return;   // doppio tocco, uscita o pagamento in corso
            if (_sessione.IsContoCliente) { await SpostaContoAsync(); return; }
            _uscitaInCorso = true;
            try { await SpostaTavoloAsync(); }
            finally { _uscitaInCorso = false; }
        }

        private async Task SpostaTavoloAsync()
        {
            (int sala, int numero, string nome)? scelta;
            try { scelta = await SceltaTavoloBox.Sposta(_sessione.Tavolo.SalaId, _sessione.Tavolo.Numero); }
            catch (Exception ex) { await MessaggioBox.Errore("SPOSTA", ex.Message); return; }
            if (scelta == null) return;
            var (sala, numero, nome) = scelta.Value;
            // destinazione occupata: i due tavoli si scambiano, lo si dice prima (con i totali)
            TavoloAperto occupato;
            try { occupato = ContestoCassa.Tavoli.Aperti().FirstOrDefault(t => t.Occupato && t.SalaId == sala && t.Numero == numero && t.Id != _sessione.Tavolo.Id); }
            catch (Exception ex) { await MessaggioBox.Errore("SPOSTA", $"Archivio tavoli non leggibile:\n{ex.Message}"); return; }
            if (occupato != null && !await MessaggioBox.Domanda("🔀 TAVOLO OCCUPATO",
                    $"{nome} è occupato (€ {occupato.TotaleCent / 100m:N2}).\n\nI due tavoli si SCAMBIANO:\n" +
                    $"• {_sessione.Titolo} (€ {Carrello.TotaleCent / 100m:N2}) → {nome}\n• {nome} → {_sessione.Titolo}\n\nContinuare?")) return;
            _timerBozza?.Stop();
            string esito;
            try { esito = _sessione.Sposta(sala, numero, nome); }
            catch (Exception ex) { ProgrammaBozza(); await MessaggioBox.Errore("SPOSTA TAVOLO", ex.Message); return; }   // il tavolo resta aperto: torna a salvarsi
            await MessaggioBox.Info("🔀 TAVOLO SPOSTATO", esito);
            await TornaAllaSalaAsync();
        }

        private async void OnUnisci(object sender, EventArgs e)
        {
            if (!UscitaPossibile()) return;   // doppio tocco, uscita o pagamento in corso
            _uscitaInCorso = true;
            try { await UnisciAsync(); }
            finally { _uscitaInCorso = false; }
        }

        private async Task UnisciAsync()
        {
            List<long> ids;
            try { ids = await SceltaTavoloBox.Unisci(_sessione.Tavolo.SalaId, _sessione.Tavolo.Numero); }
            catch (Exception ex) { await MessaggioBox.Errore("UNISCI CONTI", ex.Message); return; }
            if (ids == null || ids.Count == 0) return;
            _timerBozza?.Stop();
            try { _sessione.Unisci(ids); }
            catch (Exception ex) { ProgrammaBozza(); await MessaggioBox.Errore("UNISCI CONTI", ex.Message); return; }   // il salvataggio automatico riparte
            await MessaggioBox.Info("🔗 CONTI UNITI", $"{ids.Count} tavolo/i uniti in {_sessione.Titolo}.");
        }
    }
}
