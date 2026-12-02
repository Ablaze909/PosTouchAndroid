using System.Net;
using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Cassa;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Fiscale;
using PosTouch.Core.Modelli;

namespace PosTouch.App.Pagine
{
    public partial class ImpostazioniPage
    {
        // ══════════════ azioni ══════════════

        /// <summary>Cambiando tipo propone la porta predefinita (1723 per 3i, 9100 per Epson).</summary>
        private void OnTipoCambiato(object sender, EventArgs e)
        {
            if (!int.TryParse(CampoPorta.Text, out int porta) ||
                porta == FiscalConnectorFactory.PortaDefault(TipoCassaFiscale.RT3i) ||
                porta == FiscalConnectorFactory.PortaDefault(TipoCassaFiscale.Epson))
                CampoPorta.Text = FiscalConnectorFactory.PortaDefault(TipoScelto).ToString();
        }

        private void OnFontMeno(object sender, EventArgs e) { _fontCategorie = Math.Max(8, _fontCategorie - 1); AggiornaFont(); }
        private void OnFontPiu(object sender, EventArgs e) { _fontCategorie = Math.Min(20, _fontCategorie + 1); AggiornaFont(); }

        private void AggiornaFont()
        {
            TestoFontCategorie.Text = _fontCategorie.ToString();
            EsempioCategoria.FontSize = _fontCategorie + 6;
        }

        private async void OnCambiaPassword(object sender, TappedEventArgs e)
        {
            // con gli operatori accesi è la chiave d'emergenza: la cambia solo un amministratore (non basta il permesso Impostazioni)
            if (ContestoCassa.Operatori.Abilitata && await Accesso.VerificaAmministratoreAsync("PASSWORD AMMINISTRATORE") == null) return;
            string nuova = await TastierinoPrezzo.ChiediCodice("🔑 NUOVA PASSWORD ADMIN\n(vuota = nessuna)", nascondi: true);
            if (nuova == null) return;
            if (nuova.Length > 0)
            {
                string conferma = await TastierinoPrezzo.ChiediCodice("🔑 CONFERMA PASSWORD", nascondi: true);
                if (conferma == null) return;
                if (conferma != nuova)
                {
                    await MessaggioBox.Errore("PASSWORD", "Le due password non coincidono.");
                    return;
                }
            }
            _password = nuova;
            AggiornaPassword();
        }

        private void AggiornaPassword()
            => TestoPassword.Text = string.IsNullOrEmpty(_password) ? "Non configurata (tocca per impostare)" : "●●●● (tocca per cambiare)";

        private async void OnProva(object sender, EventArgs e)
        {
            var prova = await LeggiAsync();
            if (prova == null) return;
            BtnTest.IsEnabled = false;
            BtnTest.Text = "⏳ TEST IN CORSO...";
            try
            {
                // con i tempi di attesa appena scritti nella pagina (prima: quelli già salvati, il test poteva ingannare)
                var esito = await Task.Run(async () =>
                {
                    var salvate = PosTouch.Core.Fiscale.ImpostazioniFiscali.Correnti;
                    try
                    {
                        PosTouch.Core.Fiscale.ImpostazioniFiscali.Correnti = prova.ComeImpostazioniFiscali();
                        return await new FunzioniCassa(() => prova).TestConnessioneAsync();
                    }
                    finally { PosTouch.Core.Fiscale.ImpostazioniFiscali.Correnti = salvate; }
                });
                if (esito.Ok) await MessaggioBox.Successo("CONNESSIONE RIUSCITA", esito.Messaggio);
                else await MessaggioBox.Errore("CONNESSIONE FALLITA", esito.Messaggio);
            }
            finally
            {
                BtnTest.IsEnabled = true;
                BtnTest.Text = "🔌 TEST CONNESSIONE RT";
            }
        }

        private async void OnConfiguraSale(object sender, EventArgs e) => await Navigazione.Apri(this, () => new SaleConfigPage());


        /// <summary>🖨️ STAMPE: pagina delle opzioni di stampa come POSBY (salva da sé).</summary>
        private async void OnStampe(object sender, EventArgs e) => await Navigazione.Apri(this, () => new StampePage());

        private async void OnSalva(object sender, EventArgs e)
        {
            await Ui.ChiudiTastieraAsync(this);   // consegna l'ultima parola scritta
            var nuove = await LeggiAsync();
            if (nuove == null) return;
            try
            {
                bool temaCambiato = nuove.TemaInterfaccia != ContestoCassa.Impostazioni.TemaInterfaccia;
                ContestoCassa.SalvaImpostazioni(nuove);
                _statoIniziale = Firma();
                TestoStato.Text = $"✅ Impostazioni salvate alle {DateTime.Now:HH:mm:ss}";
                if (temaCambiato) await AvvisoTemaAsync();
                LogManager.Info($"Impostazioni salvate: {nuove.TipoCassa} {nuove.IP_RT}:{nuove.Porta_RT}");
            }
            catch (Exception ex)
            {
                await MessaggioBox.Errore("ERRORE", $"Salvataggio non riuscito:\n{ex.Message}");
            }
        }

        private static Task AvvisoTemaAsync() => MessaggioBox.Info("ASPETTO CAMBIATO",
            "Il nuovo aspetto vale subito per la vendita, le finestre e le pagine che apri da adesso.\n\n" +
            "La schermata iniziale e Strumenti, già aperte, si aggiornano al prossimo avvio: chiudi e riapri l'app quando puoi.");

        /// <summary>Tasto indietro di Android = ✖ CHIUDI (chiede se salvare).</summary>
        protected override bool Indietro() { OnChiudi(this, EventArgs.Empty); return true; }

        private bool _chiusura;

        private async void OnChiudi(object sender, EventArgs e)
        {
            if (_chiusura) return;
            _chiusura = true;
            try
            {
                await Ui.ChiudiTastieraAsync(this);   // la parola in scrittura conta per "modifiche non salvate"
                bool? salva = Firma() == _statoIniziale ? false : await MessaggioBox.SalvaPrimaDiChiudere("salvare le impostazioni?");
                if (salva == null) return;   // indietro / annulla: si resta nella pagina con le modifiche
                if (salva == true)
                {
                    var nuove = await LeggiAsync();
                    if (nuove == null) return;
                    bool temaCambiato = nuove.TemaInterfaccia != ContestoCassa.Impostazioni.TemaInterfaccia;
                    ContestoCassa.SalvaImpostazioni(nuove);
                    if (temaCambiato) await AvvisoTemaAsync();   // anche salvando all'uscita
                }
                await Navigazione.Chiudi(this);
            }
            catch (Exception ex) { await MessaggioBox.Errore("IMPOSTAZIONI", ex.Message); }
            finally { _chiusura = false; }
        }

        // doppio tocco: due import insieme sullo stesso file temporaneo (come per AZZERA)
        private async void OnImportaCatalogo(object sender, EventArgs e)
        {
            if (_azzeraInCorso) return;
            _azzeraInCorso = true;
            try { await ImportaCatalogoAsync(); }
            finally { _azzeraInCorso = false; }
        }

        private async Task ImportaCatalogoAsync()
        {
            // con tavoli o scontrino aperti gli articoli cambierebbero sotto le righe già battute
            // cambia tutto il catalogo: serve anche il permesso del Back office (operatori accesi)
            if (!await Accesso.VerificaAsync(Permesso.BackOffice, "IMPORTA CATALOGO")) return;
            var blocco = ManutenzioneDati.BloccoDatiProva();
            if (blocco != null) { await MessaggioBox.Avviso("IMPORTA CATALOGO", blocco.Replace("caricare i dati di prova", "importare il catalogo")); return; }
            if (ContestoCassa.Catalogo.TuttiProdotti.Count > 0 &&
                !await MessaggioBox.Conferma("IMPORTA CATALOGO",
                    "Il catalogo attuale del tablet (categorie e articoli) verrà SOSTITUITO da quello del file scelto.\n\n" +
                    "Copia pos.db dal PC con POS Touch CHIUSO, altrimenti le ultime modifiche potrebbero mancare.\n\nContinuare?"))
                return;
            try
            {
                var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Scegli il file pos.db" });
                if (file == null) return;
                using var stream = await file.OpenReadAsync();
                int n = await ManutenzioneDati.ImportaCatalogoAsync(stream);
                MostraInfoCatalogo();
                await MessaggioBox.Successo("CATALOGO IMPORTATO", $"Importati {n} prodotti in {ContestoCassa.Catalogo.TutteCategorie.Count} categorie." +
                    (ContestoCassa.Catalogo.ModalitaRiportate > 0 ? $"\n\nRiportate le spunte \"usa in\" di {ContestoCassa.Catalogo.ModalitaRiportate} reparti." : "") +
                    (ContestoCassa.Catalogo.ModalitaNonRiportate ? "\n\n⚠️ Le spunte \"usa in\" dei reparti NON sono state riportate: ora tutti i reparti si vedono ovunque. Ricontrollale in BACK OFFICE." : ""));
                await AvvisaUsciteMancantiAsync();
            }
            catch (Exception ex)
            {
                LogManager.Error($"Import catalogo: {ex}");
                await MessaggioBox.Errore("IMPORT NON RIUSCITO", ex.Message);
            }
        }

        /// <summary>🧪 Dati di prova (vedi <see cref="ManutenzioneDati.CaricaDatiProvaAsync"/>).</summary>
        private bool _azzeraInCorso;

        /// <summary>🧪 Svuota tutti i movimenti per ricominciare le prove; poi l'app si chiude (nessun dato vecchio resta in memoria).</summary>
        private async void OnAzzeraDatiProva(object sender, EventArgs e)
        {
            if (_azzeraInCorso) return;
            _azzeraInCorso = true;
            try
            {
                if (!await Accesso.VerificaAsync(Permesso.BackOffice, "AZZERA DATI DI PROVA")) return;
                if (!ContestoCassa.Carrello.Vuoto) { await MessaggioBox.Avviso("AZZERA DATI DI PROVA", "Al banco c'è uno scontrino aperto: chiudilo o annullalo prima."); return; }
                if (!await MessaggioBox.Conferma("🧪 AZZERA DATI DI PROVA",
                        "Vengono CANCELLATI:\n• tavoli e conti aperti, storni, stampe in coda\n• tutti gli asporto e i clienti\n• sospesi dei fattorini\n" +
                        "• vendite, movimenti di cassa e incassi operatori\n• tutti i progressivi (ripartono da 1)\n\n" +
                        "Restano: articoli, operatori, stampanti e impostazioni.\nIl registratore fiscale NON viene toccato.\n\n" +
                        "Prima viene salvata una copia. Poi l'app si chiude: riaprila.\n\nContinuare?"))
                    return;
                string scritto = await TestoBox.Chiedi("Scrivi AZZERA per confermare", "", 10);
                if (!string.Equals(scritto?.Trim(), "AZZERA", StringComparison.OrdinalIgnoreCase))
                {
                    if (scritto != null) await MessaggioBox.Avviso("AZZERA DATI DI PROVA", "Parola non corretta: non è stato cancellato nulla.");
                    return;
                }
                string copia;
                try { copia = await ManutenzioneDati.AzzeraDatiProvaAsync(); }
                catch (Exception ex)
                {
                    LogManager.Error($"Azzera dati di prova: {ex}");
                    await MessaggioBox.Errore("AZZERA DATI DI PROVA", $"Azzeramento NON completato:\n{ex.Message}\n\nRiapri l'app e controlla i dati.");
                    return;
                }
                await MessaggioBox.Successo("🧪 DATI AZZERATI", $"Fatto. Copia salvata in:\n{Path.GetFileName(copia)}\n\nOra l'app si chiude: riaprila.");
                PosTouch.Core.Diagnostica.LogManager.Svuota();   // la traccia dell'azzeramento resta nel log
#if ANDROID
                Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
#else
                Application.Current?.Quit();
#endif
            }
            finally { _azzeraInCorso = false; }
        }

        /// <summary>🧪 Prove di velocità: 1000 clienti e 100 ordini da asporto (50 ritiro, 50 consegna), senza stampe.</summary>
        private async void OnDatiCarico(object sender, EventArgs e)
        {
            if (_azzeraInCorso) return;
            _azzeraInCorso = true;
            try
            {
                if (!await Accesso.VerificaAsync(Permesso.BackOffice, "DATI DI CARICO")) return;
                if (!await MessaggioBox.Conferma("🧪 DATI DI CARICO",
                        "Vengono AGGIUNTI:\n• 1000 clienti\n• 50 asporto RITIRO e 50 CONSEGNA, per le prossime 4 ore, con articoli del catalogo\n\n" +
                        "Nessuna comanda viene stampata.\nPer toglierli dopo: 🧪 AZZERA DATI DI PROVA.\n\nContinuare?"))
                    return;
                await MessaggioBox.Info("🧪 DATI DI CARICO", "Tocca OK e attendi: ci vuole qualche secondo.");
                var (clienti, ordini) = await Task.Run(() => DatiDiCarico.Crea());
                await MessaggioBox.Successo("🧪 DATI DI CARICO", $"Creati {clienti} clienti e {ordini} ordini da asporto.");
            }
            catch (Exception ex)
            {
                LogManager.Error($"Dati di carico: {ex}");
                await MessaggioBox.Errore("DATI DI CARICO", $"Non completato:\n{ex.Message}");
            }
            finally { _azzeraInCorso = false; }
        }

        private async void OnDatiProva(object sender, EventArgs e)
        {
            if (_azzeraInCorso) return;
            _azzeraInCorso = true;
            try { await DatiProvaAsync(); }
            finally { _azzeraInCorso = false; }
        }

        private async Task DatiProvaAsync()
        {
            if (!await Accesso.VerificaAsync(Permesso.BackOffice, "DATI DI PROVA")) return;
            var blocco = ManutenzioneDati.BloccoDatiProva();
            if (blocco != null) { await MessaggioBox.Avviso("DATI DI PROVA", blocco); return; }
            if (!await MessaggioBox.Conferma("🧪 DATI DI PROVA",
                    "Il catalogo del tablet verrà SOSTITUITO da un catalogo di prova (10 categorie, 58 articoli, 25 varianti).\n\n" +
                    "Vengono impostate anche: 2 sale (SALA 1 e TERRAZZA) con coperto, conti clienti, portate, uscite CUCINA / BAR / PIZZERIA.\n" +
                    "Le stampanti e le impostazioni fiscali NON cambiano.\n\nIl catalogo attuale resta come copia (.bak) recuperabile solo dall'assistenza.\n\nContinuare?"))
                return;
            try
            {
                int n = await ManutenzioneDati.CaricaDatiProvaAsync();
                MostraInfoCatalogo();
                await MessaggioBox.Successo("🧪 DATI DI PROVA CARICATI",
                    $"{n} articoli in {ContestoCassa.Catalogo.TutteCategorie.Count} categorie.\n\n" +
                    "Da provare:\n• PIZZA ½ + ½ e PIZZA 3 GUSTI (combinazioni)\n• GASTRONOMIA a peso (etichetta bilancia 2 00011 …)\n" +
                    "• Barcode bevande (es. 5449000000996 = COCA COLA)\n• VAR＋/VAR﹣ su pizze, primi, secondi, bevande\n• ⬅ SALA: SALA 1 (1-10) e TERRAZZA (101-110)\n\n" +
                    "Imposta gli IP delle stampanti in 🍽️ SALE E STAMPE → OPZIONI DI STAMPA.");
                // la firma NON si azzera: le impostazioni cambiate a video e non salvate restano da salvare
            }
            catch (Exception ex)
            {
                LogManager.Error($"Dati di prova: {ex}");
                await MessaggioBox.Errore("DATI DI PROVA", ex.Message);
            }
        }

        private void MostraInfoCatalogo() =>
            InfoCatalogo.Text = $"{ContestoCassa.Catalogo.TutteCategorie.Count} categorie, {ContestoCassa.Catalogo.TuttiProdotti.Count} prodotti";

        /// <summary>Dopo l'import: uscite usate dal catalogo del PC ma non impostate qui (le comande non uscirebbero).</summary>
        private static async Task AvvisaUsciteMancantiAsync()
        {
            var usati = ManutenzioneDati.UsciteMancanti();
            if (usati.Count > 0)
                await MessaggioBox.Avviso("CENTRI DI PRODUZIONE", $"Il catalogo usa uscite (centri) non impostate sul tablet (n. {string.Join(", ", usati)}).\n\n" +
                                          "Aggiungi le uscite con quei numeri in 🖨️ OPZIONI DI STAMPA, altrimenti quegli articoli non vanno in comanda.");
            // coperto delle sale: con il catalogo nuovo il vecchio Id può essere un altro articolo (es. ACQUA) o non esserci
            var prodotti = ContestoCassa.Catalogo.TuttiProdotti;
            var sbagliate = (ContestoCassa.Impostazioni.Sale?.Sale ?? new())
                .Where(x => x.CopertoProdottoId > 0 && prodotti.FirstOrDefault(p => p.Id == x.CopertoProdottoId) is not { IsCoperto: true })
                .Select(x => x.Nome).ToList();
            if (sbagliate.Count > 0)
                await MessaggioBox.Avviso("COPERTO DELLE SALE", $"Con il catalogo nuovo il COPERTO di queste sale non è più un articolo coperto:\n{string.Join(", ", sbagliate)}\n\n" +
                                          "Sceglilo di nuovo in 🍽️ SALE E STAMPE, altrimenti ai tavoli verrebbe aggiunto l'articolo sbagliato.");
        }

        private async void OnSalvaLog(object sender, EventArgs e)
        {
            try
            {
                var nome = await Task.Run(ManutenzioneDati.SalvaLogInDownload);
                if (nome == null) { await MessaggioBox.Info("LOG", "Nessun log presente."); return; }
                await MessaggioBox.Successo("💾 LOG SALVATO", $"File salvato nella cartella Download:\n\n{nome}\n\nPrendilo col cavo USB dal PC (Download) o col file manager.");
            }
            catch (Exception ex)
            {
                LogManager.Error($"Salva log: {ex}");
                await MessaggioBox.Errore("LOG", $"Log NON salvato:\n{ex.Message}\n\nUsa ⏱ VEDI TEMPI e fai una foto.");
            }
        }

        private async void OnVediTempi(object sender, EventArgs e)
        {
            try
            {
                var righe = await Task.Run(() => ManutenzioneDati.RigheTempi(25));
                if (righe.Count == 0)
                {
                    await MessaggioBox.Info("⏱ TEMPI", "Nessun tempo nel log.\n\nMetti il livello di log su INFO, salva, usa l'app (cambia sala, apri asporto e impostazioni) e riprova.");
                    return;
                }
                // solo ora e testo: la riga intera non ci sta a schermo
                var testo = string.Join("\n", righe.Select(r => { int i = r.IndexOf("⏱"); string ora = r.Length >= 19 ? r.Substring(11, 8) : ""; return $"{ora} {r.Substring(i)}"; }));
                await MessaggioBox.Info("⏱ TEMPI (ultimi)", testo);
            }
            catch (Exception ex) { await MessaggioBox.Errore("⏱ TEMPI", ex.Message); }
        }

        private async void OnCondividiLog(object sender, EventArgs e)
        {
            try
            {
                var copia = ManutenzioneDati.CopiaLog();
                if (copia == null) { await MessaggioBox.Info("LOG", "Nessun log presente."); return; }
                await Share.Default.RequestAsync(new ShareFileRequest { Title = "Log POS Touch", File = new ShareFile(copia) });
            }
            catch (Exception ex) { await MessaggioBox.Errore("LOG", ex.Message); }
        }
    }
}
