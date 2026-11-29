using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    /// <summary>Scheda 🛵 ASPORTO — azioni sugli ordini: anteprima, menu sul dito tenuto, apertura, nuovo ordine.</summary>
    public partial class TavoliPage
    {
        // ══════════════ azioni ══════════════

        /// <summary>Dito tenuto (o ordine già pagato): cliente e cosa ha ordinato.</summary>
        private static async Task AnteprimaAsportoAsync(VoceAsporto v)
        {
            var righe = new List<string>();
            var a = v.Tavolo?.Asporto;
            if (a != null)
            {
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Indirizzo)) righe.Add($"📍 {a.Indirizzo}");
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Dettagli)) righe.Add($"     {a.Dettagli}");
                if (!string.IsNullOrWhiteSpace(a.Telefono)) righe.Add($"📞 {a.Telefono}");
                if (!string.IsNullOrWhiteSpace(a.NotaCliente)) righe.Add($"📝 {a.NotaCliente}");
                if (!string.IsNullOrWhiteSpace(a.NotaOrdine)) righe.Add($"❗ {a.NotaOrdine}");
            }
            else if (v.Registro != null)
            {
                if (v.Consegna && !string.IsNullOrWhiteSpace(v.Registro.Indirizzo)) righe.Add($"📍 {v.Registro.Indirizzo}");
                if (!string.IsNullOrWhiteSpace(v.Registro.Telefono)) righe.Add($"📞 {v.Registro.Telefono}");
            }
            if (righe.Count > 0) righe.Add("");

            if (v.Tavolo != null)
            {
                List<RigaScontrino> art;
                try { art = ContestoCassa.Tavoli.Righe(v.TavoloId).Where(r => r.Tipo == TipoRiga.Prodotto).ToList(); }
                catch { art = new List<RigaScontrino>(); }
                foreach (var r in art) righe.Add($"{r.Quantita:0.###} x {r.Descrizione}   € {r.ImportoCentesimi / 100m:N2}");
            }
            else if (!string.IsNullOrWhiteSpace(v.Registro?.Riepilogo)) righe.AddRange(v.Registro.Riepilogo.Split('\n'));
            righe.Add("");
            righe.Add($"TOTALE € {v.TotaleCent / 100m:N2}" + (v.Pagato ? "  ✓ PAGATO" : ""));

            string tipo = v.Consegna ? "🛵 CONSEGNA" : "🚶 RITIRO";
            string ora = v.Orario.HasValue ? $" · ORE {v.Orario:HH:mm}" + (ArchivioTavoli.GiornataLavorativa(v.Orario.Value) != ArchivioTavoli.GiornataLavorativa() ? $" del {v.Orario:dd/MM}" : "") : "";
            await MessaggioBox.Info($"{tipo} N° {v.Numero}{ora}\n{v.Nome.ToUpperInvariant()}", string.Join("\n", righe));
        }

        /// <summary>Dito tenuto su un ordine aperto: vedi ordine, scheda cliente (o salva come cliente), cambia cliente e orario.</summary>
        private async Task MenuAsportoAsync(VoceAsporto v)
        {
            if (v.Pagato || v.Tavolo == null) { await AnteprimaAsportoAsync(v); return; }
            var a = v.Tavolo.Asporto ?? new DatiAsporto();
            Cliente c = null;
            if (a.ClienteId > 0) { try { c = ContestoCassa.Tavoli.LeggiCliente(a.ClienteId); } catch { c = null; } }
            var voci = new List<string> { "📋 VEDI ORDINE", c != null ? "✏️ SCHEDA CLIENTE" : "💾 SALVA COME CLIENTE", "🕒 CAMBIA CLIENTE O ORARIO" };
            int scelta = await SceltaBox.Testi($"ORDINE N° {v.Numero}\n{v.Nome.ToUpperInvariant()}", voci, 1);
            if (scelta == 0) { await AnteprimaAsportoAsync(v); return; }
            DatiAsporto dati;
            if (scelta == 1)
            {
                // la scheda corretta (o creata dal "solo nome") aggiorna anche questo ordine
                var base_ = c ?? new Cliente { Nome = a.Nome, Telefono = a.Telefono, Via = Cliente.DividiIndirizzo(a.Indirizzo).via, Comune = Cliente.DividiIndirizzo(a.Indirizzo).comune, Note = a.NotaCliente };
                var salvato = await ClienteBox.Mostra(base_, a.Consegna, salva: true);
                if (salvato == null) return;
                dati = a.Copia();
                string dettagli = dati.Dettagli;
                dati.DaCliente(salvato);
                if (c == null && string.IsNullOrEmpty(dati.Dettagli)) dati.Dettagli = dettagli;
            }
            else if (scelta == 2)
            {
                dati = await AsportoBox.Chiedi(a, v.TavoloId);
                if (dati == null) return;
            }
            else return;
            try
            {
                var s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, v.Numero);
                var esito = s.ImpostaAsporto(dati);
                if (esito.Avvisi.Count > 0) await MessaggioBox.Avviso("⚠️ COMANDE", string.Join("\n\n", esito.Avvisi));
            }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Modifica ordine asporto: {ex}");
                await MessaggioBox.Errore("ASPORTO", $"Ordine NON aggiornato:\n{ex.Message}");
            }
            RinfrescaAsporto();
        }

        private Task ApriAsportoAsync(int numero)
        {
            var sala = Sale().FirstOrDefault(x => x.Id == ConfigSale.SalaAsporto);
            return sala == null ? Task.CompletedTask : ApriAsync(sala, numero);
        }

        /// <summary>
        /// ＋ NUOVO: con il cliente all'inizio si apre subito la maschera (annullata = nessun ordine, nessun numero usato);
        /// con il cliente a fine ordine si va diretti alla vendita e la maschera arriva alla porta.
        /// </summary>
        private async Task NuovoAsportoAsync(bool consegna)
        {
            if (_apertura) return;
            _apertura = true;
            try
            {
                var dati = new DatiAsporto { Consegna = consegna };
                if (!CfgAsporto.ClienteAFineOrdine)
                {
                    dati = await AsportoBox.Chiedi(dati, 0);
                    if (dati == null) return;
                }
                // il numero si prende solo a mappa chiusa: se la navigazione non va, nessun numero sprecato
                if (!await Navigazione.Chiudi(this)) return;
                int numero;
                try { numero = ContestoCassa.Tavoli.ProssimoNumeroAsporto(); }
                catch (Exception ex) { await MessaggioBox.Errore("ASPORTO", $"Impossibile creare l'ordine:\n{ex.Message}"); return; }
                SessioneTavolo s;
                try
                {
                    s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, numero, dati.Nome);
                    s.ImpostaAsporto(dati);
                }
                catch (Exception ex) { await MessaggioBox.Errore("ASPORTO", $"Impossibile aprire l'ordine:\n{ex.Message}"); return; }
                await ContestoCassa.PaginaVendita.ApriTavoloAsync(s);
            }
            finally { _apertura = false; }
        }
    }
}
