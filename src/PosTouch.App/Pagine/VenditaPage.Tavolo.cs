using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using PosTouch.Core.Vendita;

namespace PosTouch.App.Pagine
{
    /// <summary>
    /// VenditaPage — modalità TAVOLO (VenditaContoClienteDialog del PC): stessa schermata della vendita al banco
    /// con lo scontrino del tavolo, barra CASSA / CONTO / PRECONTO / NO STAMPA / AVANZA
    /// e 🚪 che diventa ⬅ SALA (salva e manda la comanda).
    /// </summary>
    public partial class VenditaPage
    {
        private SessioneTavolo _sessione;
        private Carrello _carrelloCollegato;
        private IDispatcherTimer _timerBozza;

        /// <summary>Tavolo già pagato (anche se la chiusura in archivio non è riuscita): niente più bozze, altrimenti
        /// lo svuotamento della lista verrebbe salvato e il tavolo pagato risulterebbe vuoto/aperto.</summary>
        private bool _tavoloPagato;

        private void CollegaCarrello(SessioneTavolo sessione)
        {
            _tavoloPagato = false;
            bool eraCombinazione = _combinazione != null;
            _combinazione = null;
            OverlayPagamento.IsVisible = false;   // il popup CASSA non deve restare aperto sull'altro conto
            NascondiResto();
            if (_carrelloCollegato != null) _carrelloCollegato.Cambiato -= AggiornaTotale;
            if (_carrelloCollegato != null) _carrelloCollegato.Cambiato -= ProgrammaBozza;
            _sessione = sessione;
            AvvisoSalvataggio.IsVisible = false;   // tavolo nuovo (o banco): l'avviso del tavolo di prima non vale qui
            _carrelloCollegato = Carrello;
            _carrelloCollegato.Cambiato += AggiornaTotale;
            if (sessione != null) _carrelloCollegato.Cambiato += ProgrammaBozza;
            ListaRighe.ItemsSource = _carrelloCollegato.Righe;
            _tastierino.Azzera();
            if (_scontrinoEspanso) ApplicaModalitaEspansa(false);
            AggiornaTotale();
            AggiornaModoTavolo();
            if (BannerCombinazione != null) BannerCombinazione.IsVisible = false;
            // cambio modalità (banco ↔ tavolo/conto ↔ asporto): reparti di quella modalità, dai preferiti e in cima.
            // La griglia si prepara UNA volta: prima si ridisegnava sempre qui e poi di nuovo in TornaAllaHome
            bool ridisegnata = GrigliaArticoli != null && _modoCategorie != null && TornaAllaHome();
            // via i gusti della combinazione lasciata a metà; listino diverso (banco ↔ tavolo): prezzi dei tasti da rifare
            if (!ridisegnata && GrigliaArticoli != null && _modoCategorie != null && (eraCombinazione || Carrello.Listino != _listinoMostrato)) MostraArticoli();
        }

        private void AggiornaModoTavolo()
        {
            bool tavolo = _sessione != null;
            var sale = Cfg.Sale;
            BarraInferiore.IsVisible = !tavolo;
            BarraTavolo.IsVisible = tavolo;
            BtnSale.IsVisible = false;   // come il PC: alle sale si va con 🚪 (il tasto resta solo per compatibilità)
            BtnSale.Text = sale.AbilitaSale ? "🍽️ SALE" : "👤 CONTI";
            AggiornaPosto();
            TitoloScontrino.Text = "📋 SCONTRINO";   // il posto lo dicono già la banda in alto e il totale
            BtnContoTavolo.IsVisible = BtnPreconto.IsVisible = Cfg.AbilitaStampanteTermica;
            BtnAvanza.IsVisible = tavolo && !_sessione.IsAsporto && sale.AbilitaPortate && sale.AbilitaComande;   // asporto: tutto subito, niente portate
            AggiornaBarraPortate();
            bool inSala = tavolo && !_sessione.IsContoCliente && !_sessione.IsAsporto;   // come il PC: sposta/unisci solo per i tavoli delle sale
            BtnClienteAsporto.IsVisible = tavolo && _sessione.IsAsporto;
            BtnSposta.IsVisible = (inSala && sale.AbilitaSpostaTavolo) || (tavolo && _sessione.IsContoCliente && sale.AbilitaSpostaConto && sale.AbilitaSale);
            BtnUnisci.IsVisible = inSala && sale.AbilitaUnisciConti;
            SistemaRigaTasti();
            SistemaBarraTavolo();
        }

        // ══════════════ APERTURA ══════════════

        private async void OnSale(object sender, EventArgs e)
        {
            if (CombinazioneAperta()) return;
            if (_sessione != null || _modalitaModifica) return;
            await Navigazione.Apri(this, () => TavoliPage.Unica(this));
        }

        /// <summary>Chiamato dalla mappa tavoli dopo essere tornati alla vendita.</summary>
        public async Task ApriTavoloAsync(SessioneTavolo sessione)
        {
            CollegaCarrello(sessione);
            // app chiusa a metà di uno scontrino: prima di tutto la domanda "è stato stampato?"
            if (!sessione.Nuovo && !await ControllaDocumentoInCorsoAsync()) return;
            if (sessione.Nuovo) await ChiediCopertiAsync(sessione);
        }

        /// <summary>ChiediCoperti del PC: tavolo nuovo con l'articolo coperto impostato per la sala.</summary>
        private Task ChiediCopertiAsync(SessioneTavolo s) => ChiediCopertiAsync(s, null);

        /// <param name="titolo">testo della domanda (null = "QUANTI COPERTI?")</param>
        private async Task ChiediCopertiAsync(SessioneTavolo s, string titolo)
        {
            int id = s.Sala?.CopertoProdottoId ?? 0;
            if (id <= 0) return;
            var coperto = ContestoCassa.Catalogo.TuttiProdotti.FirstOrDefault(p => p.Id == id);
            if (coperto == null)
            {
                PosTouch.Core.Diagnostica.LogManager.Warning($"Coperto della sala {s.Sala?.Nome}: articolo {id} mancante");
                await MessaggioBox.Avviso("COPERTO NON TROVATO", $"L'articolo coperto della sala {s.Sala?.Nome} non c'è più nel catalogo.\n\nScegli di nuovo il coperto in 🍽️ SALE E STAMPE.");
                return;
            }
            var n = await TastierinoPrezzo.ChiediQuantita(titolo ?? $"🍽️ QUANTI COPERTI?\n{_sessione?.NomeTavolo}", interi: true);
            if (n == null || n <= 0) return;
            if (Carrello.Aggiungi(coperto, Math.Max(1, (int)n.Value), null, false) == null)
                await MessaggioBox.Avviso("COPERTI", Carrello.UltimoErrore);
        }

        // ══════════════ USCITE ══════════════

        /// <summary>⬅ SALA: salva, manda la comanda delle righe nuove e gli storni.</summary>
        private async void OnTornaSala()
        {
            if (!UscitaPossibile()) return;
            if (!await AsportoProntoAsync()) return;   // asporto con cliente a fine ordine: la maschera prima della comanda
            await EsciDalTavoloAsync(s => s.EsciConComanda());
        }
        private async void OnNoStampa(object sender, EventArgs e)
        {
            // NO STAMPA segna tutto come inviato senza stampare: con articoli nuovi si chiede (la cucina non riceverebbe nulla)
            if (!UscitaPossibile()) return;   // prima i controlli, poi la domanda (niente conferma inutile)
            if (!await AsportoProntoAsync()) return;
            int nuovi = Carrello.Righe.Count(r => r.Tipo == TipoRiga.Prodotto && !r.Comandata);
            if (nuovi > 0 && !await MessaggioBox.Conferma("🚫 NO STAMPA",
                    $"{nuovi} articoli non ancora inviati verranno segnati come comandati SENZA stampare la comanda.\n\nLa cucina non li riceverà. Continuare?")) return;
            await EsciDalTavoloAsync(s => s.EsciNoStampa());
        }
        private bool _uscitaInCorso;

        private bool UscitaPossibile() => !CombinazioneAperta() && _sessione != null && !_uscitaInCorso && !Attesa.IsVisible && !_venditaAvviata;

        private async Task EsciDalTavoloAsync(Func<SessioneTavolo, EsitoTavolo> uscita)
        {
            if (CombinazioneAperta()) return;
            if (_sessione == null || _uscitaInCorso || Attesa.IsVisible || _venditaAvviata) return;
            _uscitaInCorso = true;
            try
            {
                _timerBozza?.Stop();
                CongelaLista();   // il riordino delle portate e lo svuotamento non si vedono più riga per riga
                EsitoTavolo esito;
                try { esito = uscita(_sessione); }
                catch (Exception ex)
                {
                    ScongelaLista();
                    ProgrammaBozza();   // si resta nel tavolo: il salvataggio automatico deve ripartire
                    await MessaggioBox.Errore("ERRORE SALVATAGGIO TAVOLO", $"Il tavolo NON è stato salvato:\n{ex.Message}\n\nRiprova.");
                    return;
                }
                await MostraAvvisiAsync(esito);
                await TornaAllaSalaAsync();
            }
            finally { _uscitaInCorso = false; }
        }

        /// <summary>
        /// Documento uscito al tavolo: comande degli articoli non inviati, storni e liberazione in un solo salvataggio,
        /// prima di svuotare lo scontrino e di mostrare messaggi (niente finestra in cui il tavolo resta vuoto ma non chiuso).
        /// </summary>
        private bool _chiusuraFallita;   // documento uscito ma tavolo non chiuso: niente foglio consegna (barcode → secondo scontrino)

        /// <summary>
        /// Prima di un nuovo documento: se per questo tavolo uno è già USCITO (tavolo rimasto aperto per un errore d'archivio)
        /// si avvisa; si rifà solo confermando.
        /// </summary>
        private async Task<bool> DocumentoNonGiaEmessoAsync()
        {
            if (_sessione?.Tavolo == null) return true;
            if (!await ControllaDocumentoInCorsoAsync(primaDelDocumento: true)) return false;
            DateTime? quando;
            try { quando = await Task.Run(() => ContestoCassa.Tavoli.DocumentoEmesso(_sessione.Tavolo.Id)); }
            catch (Exception ex) { LogManager.Warning($"Controllo documento emesso: {ex.Message}"); return true; }
            if (quando == null) return true;
            return await MessaggioBox.Conferma("⚠️ DOCUMENTO GIÀ USCITO",
                $"Per questo {(_sessione.IsAsporto ? "ordine" : "tavolo")} lo scontrino (o il conto) è già USCITO alle {quando:HH:mm}, ma non si era chiuso.\n\n" +
                "NON rifarlo: togli gli articoli con lo storno e chiudi.\n\nFare comunque un altro documento?");
        }

        private async Task<EsitoTavolo> ChiudiTavoloPagatoAsync(List<RigaScontrino> venduti)
        {
            _chiusuraFallita = false;
            if (_sessione == null) return null;
            _timerBozza?.Stop();
            _tavoloPagato = true;
            try { var se = _sessione; bool mp = _mandaPortate; return await Task.Run(() => se.ChiudiPagato(venduti, mp)); }   // fuori dal thread grafico: con l'archivio occupato l'app non si blocca
            catch (Exception ex1)
            {
                // archivio occupato per un attimo: un secondo tentativo (il salvataggio è tutto o niente)
                LogManager.Warning($"Chiusura tavolo pagato, nuovo tentativo: {ex1.Message}");
                await Task.Delay(400);
                try { var se = _sessione; bool mp = _mandaPortate; return await Task.Run(() => se.ChiudiPagato(venduti, mp)); }   // fuori dal thread grafico: con l'archivio occupato l'app non si blocca
                catch (Exception ex)
                {
                    LogManager.Error($"Tavolo pagato ma non liberato: {ex}");
                    try { await Task.Run(() => ContestoCassa.Tavoli.SegnaDocumentoEmesso(_sessione.Tavolo.Id)); }   // chi lo riapre viene avvisato
                    catch (Exception ex2) { LogManager.Error($"Segna documento emesso: {ex2.Message}"); }
                    _chiusuraFallita = true;
                    bool asporto = _sessione.IsAsporto && _sessione.Tavolo.FattorinoId > 0;
                    await MessaggioBox.Errore("TAVOLO", $"Il documento è USCITO ma il tavolo non si è chiuso:\n{ex.Message}\n\n" +
                        "• NON incassarlo di nuovo.\n• Gli articoli non ancora comandati NON sono arrivati in cucina: avvisa a voce." +
                        (asporto ? "\n• Il sospeso del fattorino NON è stato registrato: annotalo." : ""));
                    return null;
                }
            }
        }

        /// <summary>Dopo scontrino o conto (tavolo già chiuso): resto, avvisi comande e ritorno alla sala.</summary>
        private async Task DopoPagamentoAsync(EsitoTavolo esito, int restoCent = 0)
        {
            if (_sessione == null) return;
            if (restoCent > 0) await MessaggioBox.Info("💶 RESTO", $"Resto da dare:\n\n€ {restoCent / 100m:N2}");
            var t = _sessione.Tavolo;
            if (_sessione.IsAsporto && t.Asporto != null && !t.EvasoOra && !_chiusuraFallita)
                await MessaggioBox.Info("✓ PAGATO IN ANTICIPO", $"L'ordine N° {t.Numero} resta in elenco come PAGATO.\n\n" +
                    (t.Asporto.Consegna ? "Quando parte: tocca la scheda → 🛵 AFFIDA." : "Quando il cliente lo ritira: tocca la scheda → ✅ RITIRATO."));
            if (esito != null) await MostraAvvisiAsync(esito);
            await TornaAllaSalaAsync();
        }

        /// <summary>
        /// Uscita dal tavolo senza "scatti": la lista resta ferma com'era (fotografia), si apre subito la sala
        /// e solo dopo, a schermata coperta, la vendita torna al banco. Prima si vedevano sparire le righe una per una.
        /// </summary>
        private async Task TornaAllaSalaAsync()
        {
            var tavolo = _sessione;
            CongelaLista();
            try { await Navigazione.Apri(this, () => TavoliPage.Unica(this)); }
            finally
            {
                // se nel frattempo è già stato aperto un altro tavolo non si tocca
                if (ReferenceEquals(_sessione, tavolo)) CollegaCarrello(null);
            }
        }

        /// <summary>
        /// Uscita dal tavolo: la lista si stacca dallo scontrino, così riordino delle portate e svuotamento non si vedono
        /// riga per riga. Prima la si ricollegava a una COPIA delle righe: Android le rimisurava tutte (con 70 righe
        /// ~0,8 s di ritorno in sala); staccata non costa nulla (la pagina sta per lasciare il posto alla sala).
        /// </summary>
        private void CongelaLista()
        {
            if (ListaRighe.ItemsSource != null) ListaRighe.ItemsSource = null;
        }

        private void ScongelaLista() => ListaRighe.ItemsSource = Carrello.Righe;

        private static async Task MostraAvvisiAsync(EsitoTavolo esito)
        {
            if (esito.Avvisi.Count > 0)
                await MessaggioBox.Avviso("⚠️ COMANDE", string.Join("\n\n", esito.Avvisi) + "\n\nImposta le stampanti in IMPOSTAZIONI → 🍽️ SALE E STAMPE → 🖨️ OPZIONI DI STAMPA.");
        }

        // ══════════════ salvataggio continuo ══════════════

        /// <summary>Ogni modifica al tavolo viene salvata dopo un attimo (nessuna stampa).</summary>
        private void ProgrammaBozza()
        {
            if (_sessione == null || _tavoloPagato) return;
            if (_timerBozza == null)
            {
                _timerBozza = Dispatcher.CreateTimer();
                _timerBozza.Interval = TimeSpan.FromMilliseconds(700);
                _timerBozza.IsRepeating = false;
                _timerBozza.Tick += (s, e) =>
                {
                    if (_tavoloPagato) return;
                    try { _sessione?.SalvaBozza(); AvvisoSalvataggio.IsVisible = false; }
                    catch (Exception ex)
                    {
                        PosTouch.Core.Diagnostica.LogManager.Error($"Salvataggio tavolo: {ex.Message}");
                        AvvisoSalvataggio.IsVisible = true;   // il cameriere lo vede: resta finché il salvataggio dopo non va
                    }
                };
            }
            _timerBozza.Stop();
            _timerBozza.Start();
        }

        /// <summary>App in background (o chiusa da Android): il salvataggio in attesa (700 ms) si fa subito.</summary>
        public void SalvaBozzaSubito()
        {
            if (_sessione == null || _tavoloPagato || _timerBozza == null || !_timerBozza.IsRunning) return;
            _timerBozza.Stop();
            try { _sessione.SalvaBozza(); AvvisoSalvataggio.IsVisible = false; }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Salvataggio tavolo (app in background): {ex.Message}");
                AvvisoSalvataggio.IsVisible = true;
            }
        }
    }
}
