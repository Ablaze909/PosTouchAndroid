using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Vendita;

namespace PosTouch.App.Pagine
{
    /// <summary>VenditaPage — Barra inferiore, popup CASSA, calcolo resto ed emissione dello scontrino.</summary>
    public partial class VenditaPage
    {
        // ══════════════ BARRA INFERIORE ══════════════

        private async void OnCassa(object sender, EventArgs e) => await UnoAllaVoltaAsync(CassaAsync);

        private async Task CassaAsync()
        {
            PosTouch.Core.Stampa.RisveglioRete.Sveglia(Cfg);   // mentre si sceglie il pagamento la rete è già pronta
            if (CombinazioneAperta()) return;
            if (Carrello.Vuoto)
            {
                await MessaggioBox.Avviso("ATTENZIONE", "Lo scontrino è vuoto!");
                return;
            }
            if (!await TurnoValidoAsync()) return;   // turno chiuso: lo si dice prima di scegliere il pagamento
            if (!await AsportoProntoAsync()) return;
            if (!await PortatePronteAsync()) return;
            if (!await DocumentoNonGiaEmessoAsync()) return;
            _cassaApertaIl = Environment.TickCount64;
            OverlayPagamento.IsVisible = true;
        }

        private long _cassaApertaIl;

        private void OnChiudiPagamento(object sender, EventArgs e)
        {
            // doppio tocco su CASSA: il secondo tocco cade sullo sfondo e lo richiudeva subito
            if (sender is BoxView && Environment.TickCount64 - _cassaApertaIl < 500) return;
            OverlayPagamento.IsVisible = false;
            BloccaTocchi(300);   // il secondo tocco su ANNULLA o sullo sfondo non batte un articolo sotto
        }

        /// <summary>📄 CONTO (btnConto_Click del PC): conto non fiscale sulla stampante termica.</summary>
        // un solo pagamento in preparazione: durante le domande (portate, fattorino…) un secondo tocco non ne avvia un altro
        private bool _preparaPagamento;

        private async Task UnoAllaVoltaAsync(Func<Task> azione)
        {
            if (_preparaPagamento) return;
            _preparaPagamento = true;
            try { await azione(); }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Pagamento: {ex}");
                await MessaggioBox.Errore("ERRORE", ex.Message);
            }
            finally { _preparaPagamento = false; }
        }

        private async void OnConto(object sender, EventArgs e) => await UnoAllaVoltaAsync(ContoAsync);

        private async Task ContoAsync()
        {
            if (CombinazioneAperta()) return;
            if (_venditaAvviata || ContestoCassa.ServizioVendita.InCorso || ContestoCassa.ServizioConto.InCorso) return;
            if (!await TurnoValidoAsync()) return;
            if (Carrello.Vuoto)
            {
                await MessaggioBox.Avviso("ATTENZIONE", "Lo scontrino è vuoto!\n\nAggiungi almeno un prodotto prima di stampare il conto.");
                return;
            }
            if (!await Accesso.VerificaAsync(Permesso.ChiudiConto, "CONTO")) return;   // chiudere con il conto non fiscale
            if (!await AsportoProntoAsync()) return;
            if (!await PortatePronteAsync()) return;
            if (!await DocumentoNonGiaEmessoAsync()) return;
            if (!await FattorinoProntoAsync()) return;
            _venditaAvviata = true;
            try
            {
                var righe = Carrello.Fotografia();
                int salaId = _sessione?.Tavolo.SalaId ?? ConfigStampe.SalaBanco;
                var cliente = _sessione?.RigheClienteConto;   // asporto: tipo, orario e cliente sul conto
                int eliminacode = _sessione == null ? NumeroEliminacode(righe) : 0;   // comanda da banco
                PosTouch.Core.Conti.EsitoConto esito;
                // con il ticket eliminacode attivo il numero esce SOLO sul ticket (come con lo scontrino), non anche sul conto
                int appendiceConto = ContestoCassa.ComandaBanco.InAppendice ? eliminacode : 0;
                while (true)
                {
                    MostraAttesa(true, "⏳ Stampa conto in corso...");
                    try { esito = await Task.Run(() => ContestoCassa.ServizioConto.StampaAsync(righe, salaId, appendiceConto, cliente)); }
                    finally { MostraAttesa(false); }
                    if (esito.Stato != PosTouch.Core.Conti.StatoConto.NonStampato) break;
                    if (!esito.SenzaStampaPossibile)
                    {
                        await MessaggioBox.Errore(esito.Titolo, esito.Messaggio);
                        return; // scontrino intatto
                    }
                    // conto certamente non stampato: riprova, salva senza stampa (come il PC) o lascia a video
                    var scelta = await NonEmessoBox.Chiedi(esito.Titolo, esito.Messaggio + "\n\nAccendi o sistema la stampante e premi RIPROVA.", "💾 SALVA SENZA STAMPA");
                    if (scelta == SceltaNonEmesso.Riprova) continue;
                    if (scelta != SceltaNonEmesso.SalvaSenza) return; // scontrino intatto
                    esito = await Task.Run(() => ContestoCassa.ServizioConto.SalvaNonStampato(righe));
                    if (esito.Stato == PosTouch.Core.Conti.StatoConto.NonStampato)
                    {
                        await MessaggioBox.Errore(esito.Titolo, esito.Messaggio);
                        return; // non salvato: resta a video
                    }
                    break;
                }
                if (esito.Stato == PosTouch.Core.Conti.StatoConto.Incerto)
                {
                    bool uscito = await MessaggioBox.DomandaFiscale(esito.Titolo, esito.Messaggio + "\n\nIl conto è stato STAMPATO?");
                    if (!uscito)
                    {
                        await MessaggioBox.Avviso("CONTO NON SALVATO", "Il conto NON è stato salvato.\n\nLo scontrino è ancora visibile:\npuoi riprovare quando la stampante torna disponibile.");
                        return;
                    }
                    esito = ContestoCassa.ServizioConto.ConfermaContoStampato(esito);
                }

                // Conto stampato: al tavolo si chiude SUBITO (comande e liberazione) prima di qualsiasi messaggio
                ImpostaSospeso(null, righe);   // consegna col fattorino: il conto va nei suoi sospesi (contanti)
                var esitoTavolo = await ChiudiTavoloPagatoAsync(righe);
                // salvato senza stampa: la PRECONTI è ferma, il foglio darebbe un secondo errore dopo 10 s
                if (!_chiusuraFallita && esito.Titolo != "CONTO SALVATO") await FoglioAutomaticoAsync(righe);
                else if (esito.Titolo == "CONTO SALVATO" && _sessione?.IsAsporto == true && _sessione.Tavolo.FattorinoId > 0)
                    await MessaggioBox.Avviso("🧾 FOGLIO CONSEGNA", $"Foglio consegna NON stampato (stampante ferma).\nAl rientro salda in SOSPESI con il numero N° {_sessione.Tavolo.Numero}.");
                await InviaComandaBancoAsync(righe, eliminacode, esito.Titolo == "CONTO SALVATO");   // prima di svuotare, come per lo scontrino
                SvuotaScontrino();
                if (esito.Stato == PosTouch.Core.Conti.StatoConto.StampatoSenzaArchivio)
                    await MessaggioBox.Errore(esito.Titolo, esito.Messaggio);
                else if (esito.Titolo == "CONTO SALVATO")
                    await MessaggioBox.Avviso(esito.Titolo, esito.Messaggio);
                await DopoPagamentoAsync(esitoTavolo);
            }
            finally { _venditaAvviata = false; }
        }

        private bool _cassettoInCorso;

        private async void OnCassetto(object sender, EventArgs e)
        {
            if (_cassettoInCorso || ContestoCassa.ServizioVendita.InCorso) return;
            _cassettoInCorso = true;
            try
            {
                var esito = await Task.Run(() => ContestoCassa.FunzioniCassa.ApriCassettoAsync());
                if (!esito.Ok) await MessaggioBox.Errore("CASSETTO", esito.Messaggio);
                else
                {
                    // riscontro: prima non si capiva se il comando era partito
                    try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
                    if (sender is VisualElement v) { await v.FadeTo(0.35, 120); await v.FadeTo(1, 160); }
                }
            }
            finally { _cassettoInCorso = false; }
        }

        private async void OnBarcode(object sender, EventArgs e)
        {
            if (CombinazioneAperta()) return;   // avvisa subito, non dopo aver digitato il codice
            string codice = await TastierinoPrezzo.ChiediCodice("🔍 BARCODE");
            if (!string.IsNullOrWhiteSpace(codice)) AggiungiDaBarcode(codice.Trim());
        }

        // ══════════════ PAGAMENTO ══════════════

        /// <summary>CONTANTI dal popup CASSA: chiusura immediata, importo esatto (come il PC).</summary>
        private async void OnContanti(object sender, EventArgs e) => await UnoAllaVoltaAsync(ContantiAsync);

        private async Task ContantiAsync()
        {
            OverlayPagamento.IsVisible = false;
            if (Carrello.Vuoto) { await MessaggioBox.Avviso("ATTENZIONE", "Lo scontrino è vuoto!"); return; }
            if (Carrello.TotaleCent <= 0) { await MessaggioBox.Avviso("TOTALE NON VALIDO", $"Il totale è € {Carrello.TotaleCent / 100m:N2}: controlla prezzi e sconti."); return; }
            await EseguiVenditaAsync(Pagamento.Contanti(), 0);
        }

        /// <summary>PAG. ELETTRONICO dal popup CASSA: chiusura immediata su carta.</summary>
        private async void OnCarta(object sender, EventArgs e) => await UnoAllaVoltaAsync(CartaAsync);

        private async Task CartaAsync()
        {
            OverlayPagamento.IsVisible = false;
            if (Carrello.Vuoto) { await MessaggioBox.Avviso("ATTENZIONE", "Lo scontrino è vuoto!"); return; }
            if (Carrello.TotaleCent <= 0) { await MessaggioBox.Avviso("TOTALE NON VALIDO", $"Il totale è € {Carrello.TotaleCent / 100m:N2}: controlla prezzi e sconti."); return; }
            await EseguiVenditaAsync(Pagamento.Carta(), 0);
        }

        /// <summary>Tocco sulla barra TOTALE: calcolo resto con banconote/monete, carta o misto.</summary>
        private async void OnTotaleToccato(object sender, TappedEventArgs e) => await UnoAllaVoltaAsync(TotaleToccatoAsync);

        private async Task TotaleToccatoAsync()
        {
            if (CombinazioneAperta()) return;
            if (ContestoCassa.ServizioVendita.InCorso || Carrello.Vuoto) return;
            if (Carrello.TotaleCent <= 0) { await MessaggioBox.Avviso("TOTALE NON VALIDO", $"Il totale è € {Carrello.TotaleCent / 100m:N2}: controlla prezzi e sconti."); return; }
            if (_venditaAvviata || !await TurnoValidoAsync()) return;   // turno chiuso: lo si dice subito, non dopo aver battuto i contanti
            if (!await AsportoProntoAsync()) return;
            if (!await PortatePronteAsync()) return;
            if (!await DocumentoNonGiaEmessoAsync()) return;
            if (!await FattorinoProntoAsync()) return;   // fattorino chiesto prima di battere i contanti
            var esito = await CalcoloResto.Mostra(Carrello.TotaleEuro);
            if (esito == null) return;

            var pagamento = esito.Metodo switch
            {
                MetodiPagamento.Misto => Pagamento.Misto(esito.ContantiCent),
                MetodiPagamento.Carta => Pagamento.Carta(),
                _ => Pagamento.Contanti(esito.RicevutoCent > Carrello.TotaleCent ? esito.RicevutoCent : 0)
            };
            await EseguiVenditaAsync(pagamento, esito.RestoCent, fattorinoScelto: true);
        }

        private bool _venditaAvviata;

        /// <summary>Con la gestione operatori niente documento senza un turno aperto (la vendita non avrebbe operatore).</summary>
        private async Task<bool> TurnoValidoAsync()
        {
            if (ContestoCassa.Operatori.PuoLavorare) return true;
            await MessaggioBox.Avviso("TURNO NON APERTO", "Per emettere serve un turno aperto.\n\nTorna alla schermata iniziale e apri il turno con il tuo PIN.");
            return false;
        }

        private async Task EseguiVenditaAsync(Pagamento pagamento, int restoCent, bool fattorinoScelto = false)
        {
            if (Carrello.Vuoto || ContestoCassa.ServizioVendita.InCorso || ContestoCassa.ServizioConto.InCorso || _venditaAvviata) return;
            if (!await TurnoValidoAsync()) return;
            if (!await AsportoProntoAsync()) return;
            if (!fattorinoScelto && !await FattorinoProntoAsync()) return;
            _venditaAvviata = true;
            try { await EseguiVenditaInternaAsync(pagamento, restoCent); }
            finally { _venditaAvviata = false; }
        }

        private async Task EseguiVenditaInternaAsync(Pagamento pagamento, int restoCent)
        {
            var righe = Carrello.Fotografia();
            // comanda da banco: numero eliminacode in appendice allo scontrino (o su ticket della termica)
            int eliminacode = _sessione == null ? NumeroEliminacode(righe) : 0;
            int appendice = ContestoCassa.ComandaBanco.InAppendice ? eliminacode : 0;
            MostraAttesa(true, "⏳ Vendita in corso...");
            EsitoVendita esito;
            try
            {
                // Fuori dal thread grafico: la comunicazione col registratore non deve bloccare lo schermo
                esito = await Task.Run(() => ContestoCassa.ServizioVendita.EmettiAsync(righe, pagamento, appendice));
            }
            finally
            {
                MostraAttesa(false);
            }

            if (esito.Stato == StatoEsito.Fallito)
            {
                if (!esito.SenzaScontrinoPossibile)
                {
                    await MessaggioBox.Errore(esito.Titolo, esito.Messaggio);
                    return; // scontrino intatto: l'operatore può riprovare
                }
                // scontrino CERTAMENTE non uscito: riprova subito, salva senza scontrino (come il PC) o lascia a video
                var scelta = await NonEmessoBox.Chiedi(string.IsNullOrWhiteSpace(esito.Titolo) ? "SCONTRINO NON EMESSO" : esito.Titolo,
                    esito.Messaggio + "\n\nSistema la stampante (carta, coperchio, rete) e premi RIPROVA.",
                    "💾 SALVA SENZA SCONTRINO");
                if (scelta == SceltaNonEmesso.Riprova) { await EseguiVenditaInternaAsync(pagamento, restoCent); return; }
                if (scelta != SceltaNonEmesso.SalvaSenza
                    || !await MessaggioBox.Conferma("SALVA SENZA SCONTRINO",
                        $"La vendita di {Importi.Euro(esito.DaRegistrare?.TotaleCentesimi ?? 0)} viene registrata SENZA scontrino fiscale.\n\n" +
                        "Resta segnata come \"senza scontrino\" (in 💰 FUNZIONI → INCASSI DI OGGI e nel riepilogo del turno): va regolarizzata (registro di emergenza o scontrino successivo)."))
                    return; // scontrino intatto
                esito = ContestoCassa.ServizioVendita.RegistraSenzaScontrino(esito);
                if (esito.Stato == StatoEsito.Fallito)
                {
                    await MessaggioBox.Errore(esito.Titolo, esito.Messaggio);
                    return; // non salvata: resta a video
                }
                // il cassetto si apre tramite il registratore, che di solito qui non risponde: se non si apre lo si dice
                await ApriCassettoConAvvisoAsync(pagamento);
            }
            if (esito.Stato == StatoEsito.Incerto)
            {
                // Comunicazione interrotta durante la chiusura: decide l'operatore guardando l'RT (evita doppi scontrini)
                bool uscito = await MessaggioBox.DomandaFiscale(esito.Titolo, esito.Messaggio + "\n\nLo scontrino è stato STAMPATO?");
                if (!uscito)
                {
                    await MessaggioBox.Avviso("SCONTRINO NON EMESSO",
                        "Lo scontrino resta a video.\nAlla prossima vendita il registratore verrà controllato e sbloccato automaticamente.");
                    return;
                }
                esito = ContestoCassa.ServizioVendita.ConfermaScontrinoUscito(esito);
                // confermato a mano: il cassetto non era stato aperto (succede solo a chiusura riuscita); senza aspettare,
                // il tavolo si chiude subito; se non si apre arriva l'avviso
                _ = ApriCassettoConAvvisoAsync(pagamento);
            }

            // al tavolo si chiude SUBITO (comande e liberazione): se l'app viene chiusa sul messaggio del resto non si perde nulla
            ImpostaSospeso(pagamento, righe);   // consegna col fattorino: l'incasso va nei suoi sospesi
            var esitoTavolo = await ChiudiTavoloPagatoAsync(righe);
            if (!_chiusuraFallita) await FoglioAutomaticoAsync(righe);
            // comanda da banco accodata subito dopo lo scontrino (prima di svuotare): se l'app si chiude non si perde
            await InviaComandaBancoAsync(righe, eliminacode, esito.SenzaScontrino);
            SvuotaScontrino();
            // al banco il riquadro col timer; al tavolo si torna in sala, quindi resta solo la finestra RESTO (prima uscivano entrambi)
            bool alTavolo = _sessione != null;
            if (restoCent > 0 && !alTavolo) MostraRestoConTimer(restoCent);
            if (esito.Stato == StatoEsito.RiuscitoSenzaArchivio)
                await MessaggioBox.Avviso("ATTENZIONE", esito.Messaggio);
            else if (esito.SenzaScontrino)
                await MessaggioBox.Avviso("VENDITA SALVATA SENZA SCONTRINO", "Vendita registrata senza scontrino fiscale: da regolarizzare.\nLa trovi in 💰 FUNZIONI → INCASSI DI OGGI IN CASSA (e nel riepilogo del turno).");
            await DopoPagamentoAsync(esitoTavolo, restoCent);
        }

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
        private static async Task InviaComandaBancoAsync(List<RigaScontrino> righe, int eliminacode, bool senzaDocumento = false)
        {
            if (eliminacode <= 0) return;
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
