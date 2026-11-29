using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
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

        // ══════════════ FASE 2: fattorini e foglio consegna ══════════════

        /// <summary>
        /// Consegna con i fattorini attivi: prima di chiudere (scontrino o conto) si sceglie chi la porta.
        /// Annullato = niente documento. Senza fattorini in elenco si chiude normalmente.
        /// </summary>
        private async Task<bool> FattorinoProntoAsync()
        {
            var t = _sessione?.Tavolo;
            if (t == null) return true;
            // si sceglie ogni volta: un fattorino rimasto da un tentativo annullato non deve finire su un ritiro
            t.FattorinoId = 0; t.FattorinoNome = "";
            if (!_sessione.IsAsporto || t.Asporto?.Consegna != true || Cfg.Sale.Asporto?.UsaFattorini != true) return true;
            List<PosTouch.Core.Modelli.Operatore> fattorini;
            try { fattorini = ContestoCassa.Operatori.Archivio.Operatori().Where(o => o.IsFattorino).ToList(); }
            catch (Exception ex) { LogManager.Error($"Elenco fattorini: {ex.Message}"); fattorini = new(); }
            if (fattorini.Count == 0)
            {
                await MessaggioBox.Avviso("🛵 FATTORINI", "Non c'è nessun fattorino: in Back office → OPERATORI metti la spunta \"Fattorino\".\n\nLa consegna si chiude senza fattorino.");
                t.FattorinoId = 0; t.FattorinoNome = "";
                return true;
            }
            // GIÀ RIENTRATO: consegna fatta e soldi portati, si incassa ora → nessun sospeso (prima si sceglieva il fattorino
            // e nasceva un debito per soldi già nel cassetto)
            var voci = fattorini.Select(o => o.Nome).Concat(new[] { "SENZA FATTORINO", "GIÀ RIENTRATO (soldi in cassa)" }).ToList();
            int i = await SceltaBox.Testi($"🛵 CHI PORTA LA CONSEGNA N° {t.Numero}?\n{t.Asporto.Nome}", voci, voci.Count > 4 ? 3 : 2);
            if (i < 0) return false;
            if (i < fattorini.Count) { t.FattorinoId = fattorini[i].Id; t.FattorinoNome = fattorini[i].Nome; }
            else if (i == fattorini.Count + 1) { t.FattorinoId = 0; t.FattorinoNome = ""; LogManager.Info($"Consegna N° {t.Numero}: incassata al rientro del fattorino"); }
            else { t.FattorinoId = 0; t.FattorinoNome = ""; }
            return true;
        }

        /// <summary>Importo che il fattorino deve saldare: contanti (anche conto) e carta. pagamento null = conto.</summary>
        private void ImpostaSospeso(PosTouch.Core.Vendita.Pagamento pagamento, List<RigaScontrino> righe)
        {
            var t = _sessione?.Tavolo;
            if (t == null || t.FattorinoId <= 0) return;
            int totale = righe.Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi);
            int contanti = pagamento == null || pagamento.Metodo == PosTouch.Core.Modelli.MetodiPagamento.Contanti ? totale
                         : pagamento.Metodo == PosTouch.Core.Modelli.MetodiPagamento.Misto ? Math.Clamp(pagamento.MistoContantiCent, 0, totale) : 0;
            t.SospesoContantiCent = contanti;
            t.SospesoCartaCent = totale - contanti;
        }

        /// <summary>Foglio consegna stampato da solo alla chiusura (se l'opzione è accesa). Un errore avvisa ma non ferma nulla.</summary>
        private async Task FoglioAutomaticoAsync(List<RigaScontrino> righe)
        {
            var a = Cfg.Sale.Asporto;
            if (_sessione?.IsAsporto != true || _sessione.Tavolo.Asporto?.Consegna != true || a?.FoglioAutomatico != true) return;
            string errore;
            MostraAttesa(true, "⏳ Stampa foglio consegna...");
            try { errore = await _sessione.FoglioConsegnaAsync(righe, a.CopieFoglio); }
            catch (Exception ex) { errore = ex.Message; LogManager.Error($"Foglio consegna: {ex}"); }
            finally { MostraAttesa(false); }
            if (errore != null) await MessaggioBox.Avviso("🧾 FOGLIO CONSEGNA", errore);
        }

        /// <summary>🧾 FOGLIO: foglio consegna a richiesta (anche prima di incassare).</summary>
        private async void OnFoglioConsegna(object sender, EventArgs e)
        {
            if (CombinazioneAperta() || _sessione?.IsAsporto != true || _venditaAvviata || _uscitaInCorso) return;
            if (!await AsportoProntoAsync()) return;
            // il fattorino si sceglie solo alla chiusura: uno rimasto da un pagamento annullato non va sul foglio
            _sessione.Tavolo.FattorinoId = 0; _sessione.Tavolo.FattorinoNome = "";
            string errore;
            MostraAttesa(true, "⏳ Stampa foglio consegna...");
            try { errore = await _sessione.FoglioConsegnaAsync(null, Cfg.Sale.Asporto?.CopieFoglio ?? 1); }
            catch (Exception ex) { errore = ex.Message; LogManager.Error($"Foglio consegna: {ex}"); }
            finally { MostraAttesa(false); }
            if (errore != null) await MessaggioBox.Avviso("🧾 FOGLIO CONSEGNA", errore);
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
