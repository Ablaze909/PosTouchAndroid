using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using PosTouch.Core.Vendita;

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
            if (a.AggiuntaDi > 0) parti.Add("➕ AGGIUNTA a ordine già pagato: si incassano solo questi articoli");
            if (!a.Completo && string.IsNullOrWhiteSpace(a.Nome)) parti.Add("cliente e orario a fine ordine");
            else
            {
                if (!string.IsNullOrWhiteSpace(a.Nome)) parti.Add(a.Nome.Trim().ToUpperInvariant());
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Indirizzo)) parti.Add(a.Indirizzo.Trim());
                if (!string.IsNullOrWhiteSpace(a.Telefono)) parti.Add(a.Telefono.Trim());
            }
            return titolo;
        }

        private long _giaPagatoDi = -1;

        /// <summary>
        /// Aggiunta a un ordine pagato: in cima allo scontrino, in grigio e non modificabili, le righe già pagate;
        /// sotto quelle nuove (le sole che si incassano). Ordine normale: niente.
        /// </summary>
        private void AggiornaGiaPagato()
        {
            long id = _sessione?.Tavolo?.Asporto?.AggiuntaDi ?? 0;
            if (id == _giaPagatoDi) return;
            _giaPagatoDi = id;
            if (id <= 0) { ListaRighe.Header = null; return; }
            OrdineAsporto o = null;
            try { o = ContestoCassa.Tavoli.OrdineRegistro(id); }
            catch (Exception ex) { LogManager.Warning($"Ordine pagato {id}: {ex.Message}"); }
            if (o == null) { ListaRighe.Header = null; return; }
            var v = new VerticalStackLayout { Spacing = 1, Padding = new Thickness(10, 6), BackgroundColor = Color.FromArgb("#ECEFF1") };
            v.Add(new Label { Text = $"✓ GIÀ PAGATO   € {o.TotaleCent / 100m:N2}", FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#2E7D32") });
            foreach (var r in (o.Riepilogo ?? "").Split('\n').Where(x => x.Trim().Length > 0))
                v.Add(new Label { Text = "   " + r.Trim(), FontSize = 13, TextColor = Color.FromArgb("#78909C") });
            v.Add(new Label { Text = "➕ AGGIUNTA (da pagare):", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#E65100"), Margin = new Thickness(0, 4, 0, 0) });
            ListaRighe.Header = v;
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

        // ══════════════ FASE 2: chi ha i soldi, fattorini e foglio consegna ══════════════

        /// <summary>
        /// Prima di chiudere un ordine da asporto (scontrino o conto). Regole decise il 29/11:
        /// • pagato mentre lo si CREA (＋ NUOVO, stessa apertura) = pagamento in anticipo: nessuna domanda, resta in elenco
        ///   come PAGATO (consegna: poi 🛵 AFFIDA con foglio "GIA' PAGATO"; ritiro: poi ✅ RITIRATO);
        /// • RITIRO riaperto dall'elenco: il cliente è qui, si chiude;
        /// • CONSEGNA riaperta dall'elenco: sta partendo, si sceglie il fattorino (sospeso in contanti / carta / conto);
        ///   già 🛵 AFFIDATA (scontrino al rientro): nessuna domanda, nessun secondo sospeso.
        /// Annullato = niente documento.
        /// </summary>
        private async Task<bool> FattorinoProntoAsync()
        {
            var t = _sessione?.Tavolo;
            if (t == null) return true;
            // si sceglie ogni volta: un fattorino rimasto da un tentativo annullato non deve finire su un ritiro
            t.FattorinoId = 0; t.FattorinoNome = ""; t.EvasoOra = true;
            if (!_sessione.IsAsporto || t.Asporto == null) return true;
            var a = t.Asporto;
            if (_sessione.CreatoOra && a.AggiuntaDi == 0) { t.EvasoOra = false; return true; }   // pagamento in anticipo
            // aggiunta pagata subito su un ordine pagato e non ancora uscito: anticipo anche lei, l'ordine resta PAGATO
            if (_sessione.CreatoOra && a.AggiuntaDi > 0 && ContestoCassa.Tavoli.OrdineRegistro(a.AggiuntaDi)?.DaEvadere == true) { t.EvasoOra = false; return true; }
            if (!a.Consegna || Cfg.Sale.Asporto?.UsaFattorini != true) return true;
            if (a.AffidatoId > 0) return true;   // rientrata: i soldi sono qui, chiusa e tolta dai suoi "da incassare"
            var f = await ScegliFattorinoAsync($"🛵 CHI PORTA LA CONSEGNA N° {t.Numero}?\n{a.Nome}", chiusura: true);
            if (f == null) return false;
            if (f.Id > 0) (t.FattorinoId, t.FattorinoNome) = (f.Id, f.Nome);   // Id 0 = nessun fattorino in elenco: si chiude normalmente
            return true;
        }

        /// <summary>Scelta del fattorino (null = annullato o nessun fattorino, con avviso).</summary>
        /// <param name="chiusura">alla chiusura: senza fattorini in elenco restituisce un operatore con Id 0 (si chiude normalmente)</param>
        internal static async Task<PosTouch.Core.Modelli.Operatore> ScegliFattorinoAsync(string titolo, bool chiusura = false)
        {
            List<PosTouch.Core.Modelli.Operatore> fattorini;
            try { fattorini = ContestoCassa.Operatori.Archivio.Operatori().Where(o => o.IsFattorino).ToList(); }
            catch (Exception ex) { LogManager.Error($"Elenco fattorini: {ex.Message}"); fattorini = new(); }
            if (fattorini.Count == 0)
            {
                await MessaggioBox.Avviso("🛵 FATTORINI", "Non c'è nessun fattorino: in Back office → OPERATORI metti la spunta \"Fattorino\".");
                // nessun fattorino in elenco: alla chiusura si chiude normalmente (uscita, senza sospeso)
                return chiusura ? new PosTouch.Core.Modelli.Operatore { Id = 0, Nome = "" } : null;
            }
            int i = await SceltaBox.Testi(titolo, fattorini.Select(o => "🛵 " + o.Nome).ToList(), fattorini.Count > 4 ? 3 : 2);
            return i < 0 ? null : fattorini[i];
        }

        /// <summary>Importo che il fattorino deve saldare: contanti (anche conto) e carta. pagamento null = conto.</summary>
        private void ImpostaSospeso(PosTouch.Core.Vendita.Pagamento pagamento, List<RigaScontrino> righe)
        {
            var t = _sessione?.Tavolo;
            if (t == null) return;
            t.ChiusoConConto = pagamento == null;   // nei sospesi: conto o scontrino
            if (t.FattorinoId <= 0) return;
            int totale = righe.Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi);
            int contanti = pagamento == null || pagamento.Metodo == PosTouch.Core.Modelli.MetodiPagamento.Contanti ? totale
                         : pagamento.Metodo == PosTouch.Core.Modelli.MetodiPagamento.Misto ? Math.Clamp(pagamento.MistoContantiCent, 0, totale) : 0;
            t.SospesoContantiCent = contanti;
            t.SospesoCartaCent = totale - contanti;
        }

        /// <summary>
        /// Foglio consegna alla chiusura (se l'opzione è accesa): solo quando parte ADESSO col fattorino che porta i soldi
        /// ("INCASSARE"). Pagata qui: il foglio esce con 🛵 AFFIDA (o non serve, se è già consegnata). Un errore avvisa ma non ferma nulla.
        /// </summary>
        private async Task FoglioAutomaticoAsync(List<RigaScontrino> righe)
        {
            var a = Cfg.Sale.Asporto;
            var t = _sessione?.Tavolo;
            if (_sessione?.IsAsporto != true || t.Asporto?.Consegna != true || a?.FoglioAutomatico != true) return;
            if (a.UsaFattorini && t.FattorinoId <= 0) return;
            string errore;
            MostraAttesa(true, "⏳ Stampa foglio consegna...");
            try
            {
                // fattorini spenti: il programma non sa chi ha i soldi → nessuna riga (prima "GIA' PAGATO", che poteva essere falso)
                string pag = a.UsaFattorini ? SessioneTavolo.TestoPagamento(t.FattorinoId <= 0, t.SospesoContantiCent, t.SospesoCartaCent) : "";
                errore = await _sessione.FoglioConsegnaAsync(righe, a.CopieFoglio, pag, automatico: true);
            }
            catch (Exception ex) { errore = ex.Message; LogManager.Error($"Foglio consegna: {ex}"); }
            finally { MostraAttesa(false); }
            if (errore != null) await MessaggioBox.Avviso("🧾 FOGLIO CONSEGNA", errore);
        }

        /// <summary>🧾 FOGLIO: foglio consegna a richiesta (ordine non ancora incassato: "INCASSARE").</summary>
        private async void OnFoglioConsegna(object sender, EventArgs e)
        {
            if (CombinazioneAperta() || _sessione?.IsAsporto != true || _venditaAvviata || _uscitaInCorso) return;
            if (!await AsportoProntoAsync()) return;
            // il fattorino si sceglie solo alla chiusura: uno rimasto da un pagamento annullato non va sul foglio
            _sessione.Tavolo.FattorinoId = 0; _sessione.Tavolo.FattorinoNome = "";
            string errore;
            MostraAttesa(true, "⏳ Stampa foglio consegna...");
            try { errore = await _sessione.FoglioConsegnaAsync(null, Cfg.Sale.Asporto?.CopieFoglio ?? 1, fattorino: _sessione.Tavolo.Asporto?.AffidatoNome ?? ""); }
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
