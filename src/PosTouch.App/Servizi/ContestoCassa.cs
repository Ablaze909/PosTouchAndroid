using PosTouch.Core.Cassa;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Dati;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Fiscale;
using PosTouch.Core.Sale;
using PosTouch.Core.Vendita;

namespace PosTouch.App.Servizi
{
    /// <summary>
    /// Punto unico da cui le pagine prendono i servizi della cassa.
    /// Creato una volta all'avvio dell'app.
    /// </summary>
    public static class ContestoCassa
    {
        public static string CartellaDati { get; private set; }
        public static Impostazioni Impostazioni { get; private set; }
        public static ArchivioImpostazioni ArchivioImpostazioni { get; private set; }
        public static Catalogo Catalogo { get; private set; }
        public static GestioneCatalogo GestioneCatalogo { get; private set; }
        public static ArchivioVendite Vendite { get; private set; }
        public static ServizioVendita ServizioVendita { get; private set; }
        public static PosTouch.Core.Conti.ServizioConto ServizioConto { get; private set; }
        public static FunzioniCassa FunzioniCassa { get; private set; }
        public static Carrello Carrello { get; } = new Carrello();
        public static ArchivioTavoli Tavoli { get; private set; }
        public static SpoolerComande Spooler { get; private set; }
        /// <summary>Comanda da banco con eliminacode (scontrino e conto al banco).</summary>
        public static ComandaBanco ComandaBanco { get; private set; }
        /// <summary>Operatori e turni (gestione attivabile da Impostazioni → Sicurezza).</summary>
        public static ServizioOperatori Operatori { get; private set; }

        /// <summary>Apre un tavolo (lo crea se libero) con le impostazioni correnti.</summary>
        public static SessioneTavolo ApriTavolo(int salaId, int numero, string nomeCliente = null)
            => new SessioneTavolo(Tavoli, Spooler, () => Impostazioni, salaId, numero, nomeCliente);

        private static PosTouch.App.Pagine.VenditaPage _paginaVendita;
        /// <summary>Una sola schermata vendita per tutta l'app (lo scontrino in corso è uno solo).</summary>
        public static PosTouch.App.Pagine.VenditaPage PaginaVendita => _paginaVendita ??= new PosTouch.App.Pagine.VenditaPage();
        /// <summary>La vendita se è già stata aperta (null altrimenti): per salvare quando l'app va in background.</summary>
        public static PosTouch.App.Pagine.VenditaPage PaginaVenditaAperta => _paginaVendita;

        /// <summary>Aumenta a ogni salvataggio impostazioni: la vendita si ridisegna solo se serve.</summary>
        public static int VersioneImpostazioni { get; private set; }

        /// <summary>Messaggi da mostrare una volta all'avvio (impostazioni o operatori ripristinati).</summary>
        public static List<string> AvvisiAvvio { get; } = new List<string>();

        /// <summary>
        /// operatori.db rovinato: prima la cassa non partiva più. Ora il file si mette da parte e si riparte con l'archivio
        /// operatori vuoto (gli operatori vanno ricreati), avvisando.
        /// </summary>
        private static ArchivioOperatori ApriArchivioOperatori(string cartella)
        {
            for (int tentativo = 1; ; tentativo++)
            {
                try
                {
                    var a = new ArchivioOperatori(cartella);
                    // si apriva anche con la tabella Turni rovinata: poi nessuno poteva aprire un turno (né spegnere la gestione)
                    string problema = a.Problema();
                    if (problema != null) return MettiDaParte(cartella, new InvalidDataException($"controllo archivio: {problema}"));
                    return a;
                }
                catch (Exception ex) when (!Rovinato(ex) && tentativo < 3)
                {
                    LogManager.Warning($"operatori.db non aperto (tentativo {tentativo}): {ex.Message}");
                    System.Threading.Thread.Sleep(500);
                }
                catch (Exception ex) when (Rovinato(ex)) { return MettiDaParte(cartella, ex); }
                // altri errori (memoria piena, file occupato): il file NON si tocca, l'avvio mostra il motivo
            }
        }

        /// <summary>Solo un file davvero rovinato (SQLite CORRUPT / NOTADB) si mette da parte: turni e fondo cassa sono lì.</summary>
        private static bool Rovinato(Exception ex) =>
            ex is Microsoft.Data.Sqlite.SqliteException se && (se.SqliteErrorCode == 11 || se.SqliteErrorCode == 26)
            || ex.InnerException != null && Rovinato(ex.InnerException);

        private static ArchivioOperatori MettiDaParte(string cartella, Exception ex)
        {
            {
                LogManager.Error($"operatori.db rovinato: {ex}");
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                string db = System.IO.Path.Combine(cartella, "operatori.db"), suff = $".rotto-{DateTime.Now:yyyyMMdd-HHmmss}";
                foreach (var f in new[] { db, db + "-wal", db + "-shm" })
                    try { if (System.IO.File.Exists(f)) System.IO.File.Move(f, f + suff, overwrite: true); } catch { }
                // spostamento non riuscito: riaprire lo stesso file rovinato non serve, l'avvio mostra il motivo
                if (System.IO.File.Exists(db)) throw new InvalidOperationException($"operatori.db rovinato e non spostabile: {ex.Message}", ex);
                AvvisiAvvio.Add("L'archivio degli OPERATORI era rovinato ed è stato messo da parte.\nGli operatori (e i fattorini) vanno ricreati in Back office → OPERATORI.");
                return new ArchivioOperatori(cartella);
            }
        }

        public static void Avvia(string cartellaDati)
        {
            if (CartellaDati != null) { Spooler?.Riprendi(); return; }   // processo rimasto vivo dopo ESCI: le stampe ripartono
            CartellaDati = cartellaDati;
            LogManager.Inizializza(cartellaDati);
            LogManager.Info($"=== Avvio POS Touch Android {AppInfo.Current.VersionString} (build {AppInfo.Current.BuildString}) ===");

            ArchivioImpostazioni = new ArchivioImpostazioni(cartellaDati);
            Impostazioni = ArchivioImpostazioni.Carica();
            if (ArchivioImpostazioni.AvvisoCaricamento != null) AvvisiAvvio.Add(ArchivioImpostazioni.AvvisoCaricamento);
            ImpostazioniFiscali.Correnti = Impostazioni.ComeImpostazioniFiscali();
            LogManager.SetLivelloMinimo(Impostazioni.LivelloLog);
            ArchivioTavoli.MinutiFineGiornata = Impostazioni.Sale?.MinutiFineGiornata ?? 300;

            Catalogo = new Catalogo(cartellaDati);
            // comanda: gli articoli delle categorie ⚡ SUBITO escono sempre con "!! SUBITO !!"
            PosTouch.Core.Sale.Portate.CategoriaSubito = id => Catalogo.TutteCategorie.Any(c => c.Id == id && c.Subito);
            PosTouch.Core.Sale.Portate.CategoriaFinePasto = id => Catalogo.TutteCategorie.Any(c => c.Id == id && c.FinePasto);
            try { Catalogo.Carica(); }
            catch (Exception ex)
            {
                LogManager.Error($"Catalogo non caricato: {ex.Message}");
                // prima solo nel log: la cassa partiva senza articoli e nessuno capiva perché
                if (Catalogo.Presente)
                    AvvisiAvvio.Add($"Il CATALOGO (articoli e categorie) non si è caricato:\n{ex.Message}\n\nImportalo di nuovo da IMPOSTAZIONI → ⚙️ AVANZATE → 📥 IMPORTA CATALOGO, o chiama l'assistenza (c'è una copia .bak).");
            }

            GestioneCatalogo = new GestioneCatalogo(Catalogo);
            Carrello.RisolviProdotto = id => Catalogo.ProdottoDa(id);   // ricalcolo combinazioni

            Vendite = new ArchivioVendite(cartellaDati);
            Operatori = new ServizioOperatori(ApriArchivioOperatori(cartellaDati), Vendite, () => Impostazioni.AbilitaGestioneOperatori);
            // vendite, conti e stampe registrano l'operatore del turno senza doverlo passare a ogni chiamata
            Vendite.OperatoreCorrente = () => Operatori.Abilitata && Operatori.Corrente is { } o ? (o.Id, o.Nome) : ((int, string)?)null;
            PosTouch.Core.Stampa.OperatoreStampa.Nome = () => Operatori.Abilitata ? Operatori.Corrente?.Nome : null;
            ServizioVendita = new ServizioVendita(() => Impostazioni, Vendite);
            ServizioConto = new PosTouch.Core.Conti.ServizioConto(() => Impostazioni, Vendite);
            FunzioniCassa = new FunzioniCassa(() => Impostazioni);

            Tavoli = new ArchivioTavoli(cartellaDati);
            Operatori.RettificaSospesi = (da, a) => Tavoli.RettificaSospesi(da, a);
            Operatori.RettificaSospesiOperatore = (da, a, op) => Tavoli.RettificaSospesi(da, a, op);
            ArchivioTavoli.OperatoreCorrente = () => Operatori.Abilitata ? Operatori.Corrente?.Id ?? 0 : 0;
            try { Tavoli.PulisciTavoliVuoti(); } catch (Exception ex) { LogManager.Error($"Pulizia tavoli vuoti: {ex.Message}"); }
            Spooler = new SpoolerComande(Tavoli);
            Spooler.StampaInErrore += job => MainThread.BeginInvokeOnMainThread(() => _ = AvvisoStampaAsync(job));
            Spooler.CicloBloccato += errore => MainThread.BeginInvokeOnMainThread(() => _ = PosTouch.App.Dialoghi.MessaggioBox.Errore("🖨️ COMANDE FERME",
                $"Le comande non riescono a uscire: l'archivio delle stampe dà errore.\n{errore}\n\nChiudi e riapri l'app. Se si ripete, chiama l'assistenza (IMPOSTAZIONI → INVIA LOG)."));
            Spooler.Avvia();
            _ = ControllaArchiviAsync();
            ComandaBanco = new ComandaBanco(Tavoli, Spooler, () => Impostazioni, () => Catalogo);
        }

        /// <summary>
        /// Controllo degli archivi tavoli e vendite (prima solo operatori): dietro le quinte, 20 s dopo l'avvio, per non
        /// appesantire la partenza. Un archivio rovinato da uno spegnimento brusco si scopre subito, non a fine serata.
        /// </summary>
        private static async Task ControllaArchiviAsync()
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20));
                var problemi = await Task.Run(() =>
                {
                    var l = new List<string>();
                    try { if (Tavoli.Problema() is string p) l.Add($"TAVOLI: {p}"); } catch (Exception ex) { l.Add($"TAVOLI: {ex.Message}"); }
                    try { if (Vendite.Problema() is string p) l.Add($"VENDITE: {p}"); } catch (Exception ex) { l.Add($"VENDITE: {ex.Message}"); }
                    return l;
                });
                if (problemi.Count == 0) { LogManager.Info("Controllo archivi tavoli e vendite: a posto"); return; }
                LogManager.Error("ARCHIVIO DANNEGGIATO: " + string.Join(" | ", problemi));
                MainThread.BeginInvokeOnMainThread(() => _ = PosTouch.App.Dialoghi.MessaggioBox.Errore("⚠️ ARCHIVIO DANNEGGIATO",
                    "Il controllo degli archivi ha trovato un problema:\n" + string.Join("\n", problemi) +
                    "\n\nPuoi continuare a lavorare, ma chiama l'assistenza: in IMPOSTAZIONI invia il log e una copia dei dati."));
            }
            catch (Exception ex) { LogManager.Warning($"Controllo archivi: {ex.Message}"); }
        }

        /// <summary>Stampanti con l'avviso "stampa non riuscita" già a video: un avviso per stampante, non uno per comanda.</summary>
        private static readonly HashSet<string> _avvisiStampa = new HashSet<string>();

        private static async Task AvvisoStampaAsync(JobStampa job)
        {
            string chiave = $"{job.IP}:{job.Porta}";
            if (!_avvisiStampa.Add(chiave)) return;   // c'è già l'avviso per questa stampante: non se ne impilano altri
            try
            {
                int ferme = 0;
                // solo quelle che usciranno da sole (le stampe di oltre 6 ore fa restano in coda ma solo con RIPROVA a mano)
                var limite = DateTime.Now.AddHours(-6);
                try { ferme = await Task.Run(() => Tavoli.CodaDaStampare(true).Count(j => j.IP == job.IP && j.Porta == job.Porta && j.Creato >= limite)); } catch { }
                // "COMANDA Sala 2 — TAVOLO 20" → "TAVOLO 20"
                string cosa = job.Descrizione ?? "";
                int trattino = cosa.LastIndexOf('—');
                if (trattino >= 0) cosa = cosa[(trattino + 1)..].Trim();
                string inCoda = ferme > 1 ? $"{cosa}: in coda ({ferme} stampe in attesa)" : $"{cosa}: in coda";
                bool apriCoda = await PosTouch.App.Dialoghi.MessaggioBox.AvvisoStampa($"🖨️ {job.Stampante} NON STAMPA",
                    $"{inCoda}\n\n{PosTouch.Core.Stampa.ErroriStampa.Breve(job.UltimoErrore)}\n\nUscirà da sola quando torna.");
                if (apriCoda) await PosTouch.App.Dialoghi.CodaStampaBox.Mostra();
            }
            finally { _avvisiStampa.Remove(chiave); }
        }

        public static void SalvaImpostazioni(Impostazioni nuove)
        {
            ArchivioImpostazioni.Salva(nuove);
            Impostazioni = nuove;
            ArchivioTavoli.MinutiFineGiornata = nuove.Sale?.MinutiFineGiornata ?? 300;
            VersioneImpostazioni++;
        }
    }
}
