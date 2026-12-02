using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Stampa;

namespace PosTouch.Core.Sale
{
    /// <summary>
    /// Coda di stampa delle comande (come SpoolerStampa del PC): lavora in sottofondo sulla coda salvata in tavoli.db.
    /// Una stampa che non esce viene ritentata; dopo <see cref="MaxTentativi"/> va "in errore" e l'operatore
    /// viene avvisato; le stampe in errore vengono comunque ritentate ogni 20 secondi.
    /// L'ordine per stampante è rispettato: se la cucina non risponde, le sue comande successive aspettano.
    /// </summary>
    public class SpoolerComande
    {
        /// <summary>
        /// Tentativi prima dell'avviso: 2 (circa 15 s con la stampante spenta; con 4 erano circa 35 s). Già dal primo
        /// tentativo fallito il tavolo si segna sulla mappa. Il collegamento ha comunque due prove da 3 s ciascuna.
        /// </summary>
        public const int MaxTentativi = 2;
        private static readonly int[] AttesaTentativoMs = { 1000, 3000, 6000 };
        private static readonly TimeSpan IntervalloErrori = TimeSpan.FromSeconds(20);

        private readonly ArchivioTavoli _archivio;
        private readonly SemaphoreSlim _sveglia = new SemaphoreSlim(0);
        private long _ultimoGiroErrori = long.MinValue / 2;   // Environment.TickCount64: non salta con l'ora legale
        private int _avviato;

        /// <summary>
        /// Una stampa è appena andata in errore, OPPURE una comanda nuova è finita in coda dietro una stampante già ferma
        /// (avviso subito all'uscita dal tavolo, a ogni comanda e non solo alla prima). UltimoErrore = causa.
        /// </summary>
        public event Action<JobStampa> StampaInErrore;
        /// <summary>Cambiato il numero di stampe in errore.</summary>
        public event Action<int> Cambiato;
        /// <summary>Il ciclo delle stampe fallisce di continuo (archivio rovinato o pieno): le comande non escono. Una volta.</summary>
        public event Action<string> CicloBloccato;
        private int _giriFalliti;
        private const int GiriFallitiPerAvviso = 3;

        public SpoolerComande(ArchivioTavoli archivio) { _archivio = archivio; }

        public void Avvia()
        {
            if (Interlocked.Exchange(ref _avviato, 1) == 1) return;
            Task.Run(CicloAsync);
        }

        /// <summary>Da chiamare dopo aver accodato nuove stampe.</summary>
        /// <summary>Sveglia il ciclo: una sola sveglia in attesa basta (prima si accumulavano e ogni giro in più rileggeva tutta la coda).</summary>
        public void Sveglia()
        {
            lock (_statoBlocco) { if (_sveglia.CurrentCount > 0) return; _sveglia.Release(); }
        }

        /// <summary>La rete del locale è tornata: si riprova subito anche ciò che era in errore (senza aspettare il giro).</summary>
        public void ReteTornata()
        {
            Interlocked.Exchange(ref _ultimoGiroErrori, long.MinValue / 2);
            lock (_statoBlocco) _nonPrimaDi.Clear();   // rete tornata: niente pause, si riprova subito
            Sveglia();
        }

        public void RiprovaTutto()
        {
            _archivio.RiprovaTutto();
            Sveglia();
        }

        public void RiprovaJob(long id)
        {
            _archivio.RiprovaJob(id);
            Sveglia();
        }

        /// <summary>Stampe ferme: in errore o in attesa dietro una in errore della stessa stampante.</summary>
        public int InErrore => _archivio.ContaInErrore();

        public List<DeviazioneStampa> Deviazioni() => _archivio.Deviazioni();

        public void AttivaDeviazione(DeviazioneStampa d) { _archivio.AttivaDeviazione(d); Sveglia(); Cambiato?.Invoke(InErrore); }

        public void RimuoviDeviazioni() { _archivio.RimuoviDeviazioni(); Cambiato?.Invoke(InErrore); }

        public void DeviaJob(long id, string nome, string ip, int porta) { _archivio.DeviaJob(id, nome, ip, porta); Sveglia(); Cambiato?.Invoke(InErrore); }

        private async Task CicloAsync()
        {
            while (true)
            {
                try
                {
                    if (Volatile.Read(ref _inPausa)) { await Task.Delay(500); continue; }   // uscita dall'app: niente stampe nuove
                    long ora = Environment.TickCount64;
                    bool anche = ora - Interlocked.Read(ref _ultimoGiroErrori) >= (long)IntervalloErrori.TotalMilliseconds;
                    if (anche) Interlocked.Exchange(ref _ultimoGiroErrori, ora);
                    _codaVuota = await GiroAsync(anche);
                    _giriFalliti = 0;
                }
                catch (Exception ex)
                {
                    _codaVuota = false;
                    LogManager.Error($"SPOOLER: errore imprevisto: {ex.Message}");
                    // prima solo nel log: con la coda rovinata le comande non uscivano e nessuno lo sapeva
                    if (++_giriFalliti == GiriFallitiPerAvviso)
                        try { CicloBloccato?.Invoke(ex.Message); } catch { }
                }
                // coda vuota: niente letture del database ogni 5 s (una stampa nuova sveglia subito il ciclo)
                await _sveglia.WaitAsync(TimeSpan.FromSeconds(_codaVuota ? 30 : 5));
            }
        }

        private bool _codaVuota;
        /// <summary>Stampe già segnalate come "in coda dietro una stampante ferma" (un avviso per stampa).</summary>
        private readonly HashSet<long> _avvisate = new HashSet<long>();

        /// <summary>
        /// Comande nuove (mai tentate) per una stampante già ferma (la prima in coda è in errore o ha già fallito):
        /// non verranno tentate finché la prima non esce, quindi senza questo nessuno se ne accorgerebbe.
        /// </summary>
        private void AvvisaNuoveSuFerme(List<JobStampa> coda)
        {
            var ferme = new Dictionary<string, string>();   // IP:porta → causa
            var daAvvisare = new List<JobStampa>();
            var presenti = new HashSet<long>();
            var adesso = DateTime.Now;
            foreach (var job in coda)
            {
                presenti.Add(job.Id);
                string chiave = $"{job.IP}:{job.Porta}";
                // ferma = la prima in coda è IN ERRORE (2 tentativi falliti): un solo tentativo fallito può essere un colpo
                // perso sul Wi-Fi, e la comanda nuova verrebbe segnalata per niente
                if (job.Stato == StatoJob.Errore && adesso - job.Creato <= ScadenzaRiprovaAutomatica)
                {
                    if (!ferme.ContainsKey(chiave)) ferme[chiave] = job.UltimoErrore;
                    continue;
                }
                if (job.Tentativi > 0) continue;   // in ritentativo: non è "nuova" e non ferma ancora le altre
                if (job.Stato == StatoJob.InAttesa && ferme.TryGetValue(chiave, out var causa))
                {
                    lock (_statoBlocco) { if (!_avvisate.Add(job.Id)) continue; }
                    job.UltimoErrore = causa;
                    daAvvisare.Add(job);
                }
            }
            lock (_statoBlocco) _avvisate.RemoveWhere(id => !presenti.Contains(id));
            foreach (var j in daAvvisare)
            {
                LogManager.Warning($"SPOOLER ⏸ {j.Descrizione} → {j.Stampante}: in coda, stampante ferma ({ErroriStampa.Breve(j.UltimoErrore)})");
                StampaInErrore?.Invoke(j);
            }
        }
        /// <summary>Già stampate ma non ancora tolte dalla coda (database non raggiungibile): mai ristampate.</summary>
        private readonly HashSet<long> _giaStampate = new HashSet<long>();
        /// <summary>Stampe in errore da più di tanto (es. dal giorno prima): solo con RIPROVA a mano, mai da sole.</summary>
        private static readonly TimeSpan ScadenzaRiprovaAutomatica = TimeSpan.FromHours(6);

        // ── stato per stampante (chiave IP:porta): invio in corso e attesa prima del prossimo tentativo ──
        private readonly object _statoBlocco = new object();
        private readonly HashSet<string> _inVolo = new HashSet<string>();
        // stampe in invio per Id: deviata mentre il vecchio tentativo è ancora aperto non deve partire due volte
        private readonly HashSet<long> _idInVolo = new HashSet<long>();

        /// <summary>true mentre una stampa è in invio (all'uscita si aspetta: chiusa a metà ripartirebbe alla riapertura).</summary>
        public bool InVolo { get { lock (_statoBlocco) return _inVolo.Count > 0; } }

        private bool _inPausa;
        /// <summary>Ferma i giri (all'uscita, prima di riordinare gli archivi): una stampa partita a metà ripartirebbe alla riapertura.</summary>
        public void Pausa() => Volatile.Write(ref _inPausa, true);
        /// <summary>Di nuovo al lavoro (app riaperta senza che il processo fosse chiuso).</summary>
        public void Riprendi() { Volatile.Write(ref _inPausa, false); Sveglia(); }
        private readonly Dictionary<string, long> _nonPrimaDi = new Dictionary<string, long>();   // TickCount64
        private bool _controlloAvvioFatto;

        /// <summary>
        /// true se la coda era vuota. Ogni stampante va per conto suo: il giro manda la prima stampa in attesa di ogni
        /// stampante libera e NON aspetta l'esito (una stampante spenta non rallenta più le altre); a stampa finita
        /// il ciclo si risveglia. L'ordine per stampante resta: finché una stampa è in volo le sue successive aspettano.
        /// </summary>
        private Task<bool> GiroAsync(bool ancheInErrore)
        {
            var coda = _archivio.CodaDaStampare(true);   // sempre anche quelle in errore: servono a tenere l'ordine
            AvvisaNuoveSuFerme(coda);
            if (coda.Count == 0)
            {
                lock (_statoBlocco) { if (_inVolo.Count == 0) _giaStampate.Clear(); }
                _controlloAvvioFatto = true;
                return Task.FromResult(true);
            }
            bool primoGiro = !_controlloAvvioFatto;
            _controlloAvvioFatto = true;
            var bloccate = new HashSet<string>();
            bool cambiato = false;
            var adesso = DateTime.Now;
            foreach (var job in coda)
            {
                string chiave = $"{job.IP}:{job.Porta}";
                if (bloccate.Contains(chiave)) continue;   // una stampa per stampante, in ordine
                bool giaUscita, occupata;
                bool stessaInVolo;
                lock (_statoBlocco) { giaUscita = _giaStampate.Contains(job.Id); occupata = _inVolo.Contains(chiave); stessaInVolo = _idInVolo.Contains(job.Id); }
                if (occupata) { bloccate.Add(chiave); continue; }
                if (stessaInVolo) { bloccate.Add(chiave); continue; }   // deviata durante un tentativo: ripartirà a tentativo finito, e le successive restano dietro
                if (giaUscita) { TogliDallaCoda(job); continue; }
                bool vecchia = adesso - job.Creato > ScadenzaRiprovaAutomatica;
                if (primoGiro && job.Stato != StatoJob.Errore && vecchia)
                {
                    // solo all'avvio: rimasta in coda da ore (app chiusa la sera con la stampante spenta), mai stampata da sola
                    // il giorno dopo. Con RIPROVA/DEVIA dalla coda invece esce, anche se vecchia.
                    _archivio.EsitoJob(job.Id, false, "Stampa di oltre 6 ore fa: non ristampata da sola. Se serve, RIPROVA dalla coda.", true);
                    LogManager.Warning($"SPOOLER ⌛ {job.Descrizione} → {job.Stampante}: troppo vecchia, messa in errore");
                    cambiato = true;
                    continue;   // resta in coda (RIPROVA a mano) ma NON ferma le comande nuove della stessa stampante
                }
                if (job.Stato == StatoJob.Errore)
                {
                    // vecchia di ore: non si ritenta da sola e non blocca più la stampante (prima la cucina, il giorno dopo,
                    // non riceveva più nessuna comanda senza nessun avviso)
                    if (vecchia) continue;
                    if (!ancheInErrore) { bloccate.Add(chiave); continue; }   // in errore recente: le successive aspettano, in ordine
                }
                bloccate.Add(chiave);
                lock (_statoBlocco)
                {
                    // pausa tra un tentativo e l'altro (1, 3, 6 s): non accorciata da altre stampe che svegliano il ciclo
                    if (job.Stato != StatoJob.Errore && _nonPrimaDi.TryGetValue(chiave, out var quando) && Environment.TickCount64 < quando) continue;
                    _inVolo.Add(chiave);
                    _idInVolo.Add(job.Id);
                }
                _ = InviaAsync(job, chiave);
            }
            if (cambiato) Cambiato?.Invoke(_archivio.ContaInErrore());
            return Task.FromResult(false);
        }

        /// <summary>Invio di una stampa (in sottofondo) e registrazione dell'esito; alla fine risveglia il ciclo.</summary>
        private async Task InviaAsync(JobStampa job, string chiave)
        {
            try
            {
                string errore;
                bool inParte = false;
                try { _archivio.SegnaInInvio(job.Id); }
                catch (Exception ex) { LogManager.Warning($"SPOOLER: segno 'in invio' non scritto ({ex.Message}): si stampa lo stesso"); }
                try { (errore, inParte) = await AccessoStampanti.InviaConEsitoAsync(job.IP, job.Porta, job.Ristampa ? ConRistampa(job.Dati) : job.Dati, TimeSpan.FromSeconds(15), job.ControlloStato); }
                catch (Exception ex) { errore = PosTouch.Core.Diagnostica.ErroriRete.Testo(ex); }

                if (errore == null)
                {
                    lock (_statoBlocco) { _giaStampate.Add(job.Id); _nonPrimaDi.Remove(chiave); }
                    TogliDallaCoda(job);
                    LogManager.Info($"SPOOLER ✅ {job.Descrizione} → {job.Stampante}");
                    if (job.Stato == StatoJob.Errore || job.Tentativi > 0) Cambiato?.Invoke(_archivio.ContaInErrore());   // il segno sul tavolo va tolto
                    return;
                }
                bool giaInErrore = job.Stato == StatoJob.Errore;
                bool inErrore = giaInErrore || job.Tentativi + 1 >= MaxTentativi;
                // deviata nel frattempo (IP/porta cambiati): l'esito del vecchio tentativo non la rimette in errore
                if (!_archivio.EsitoJob(job.Id, false, errore, inErrore, job.IP, job.Porta, inParte))
                {
                    LogManager.Info($"SPOOLER: {job.Descrizione} deviata durante il tentativo, esito ignorato");
                    return;
                }
                LogManager.Warning($"SPOOLER ⏳ {job.Descrizione} → {job.Stampante}: {errore} (tentativo {job.Tentativi + 1}){(inParte ? " — interrotta a metà: la prossima esce come RISTAMPA" : "")}");
                if (inErrore && !giaInErrore)
                {
                    // le comande già in coda dietro questa sono contate nel suo avviso ("N stampe in attesa"):
                    // niente secondo avviso subito dopo per le stesse
                    try
                    {
                        var dietro = _archivio.CodaDaStampare(true).Where(j => j.Id != job.Id && j.IP == job.IP && j.Porta == job.Porta && j.Tentativi == 0).Select(j => j.Id).ToList();
                        lock (_statoBlocco) foreach (var id in dietro) _avvisate.Add(id);
                    }
                    catch (Exception ex) { LogManager.Warning($"SPOOLER: coda non letta per l'avviso: {ex.Message}"); }
                    job.UltimoErrore = errore;
                    StampaInErrore?.Invoke(job);
                    Cambiato?.Invoke(_archivio.ContaInErrore());
                }
                else if (!inErrore)
                {
                    if (job.Tentativi == 0) Cambiato?.Invoke(_archivio.ContaInErrore());   // primo tentativo fallito: tavolo segnato subito
                    // nuovo tentativo a breve, ogni volta un po' più in là
                    int attesa = AttesaTentativoMs[Math.Min(job.Tentativi, AttesaTentativoMs.Length - 1)];
                    lock (_statoBlocco) _nonPrimaDi[chiave] = Environment.TickCount64 + attesa;
                    _ = Task.Delay(attesa + 50).ContinueWith(_ => Sveglia());
                }
            }
            catch (Exception ex) { LogManager.Error($"SPOOLER: esito di {job.Descrizione} non registrato: {ex.Message}"); }
            finally
            {
                lock (_statoBlocco) { _inVolo.Remove(chiave); _idInVolo.Remove(job.Id); }
                Sveglia();   // stampante libera: la sua prossima stampa (se c'è) parte subito
            }
        }

        /// <summary>"*** RISTAMPA ***" grande e centrato in testa: la cucina capisce che è una copia di una comanda uscita a metà.</summary>
        private static byte[] ConRistampa(byte[] dati)
        {
            var testa = new List<byte> { 0x1B, 0x40, 0x1B, 0x61, 0x01, 0x1D, 0x21, 0x11 };   // reset, centrato, doppia altezza e larghezza
            testa.AddRange(System.Text.Encoding.ASCII.GetBytes("*** RISTAMPA ***\n"));
            testa.AddRange(new byte[] { 0x1D, 0x21, 0x00, 0x1B, 0x61, 0x00 });                // normale, a sinistra
            testa.AddRange(dati ?? Array.Empty<byte>());
            return testa.ToArray();
        }

        /// <summary>Stampata: si toglie dalla coda; se il database non risponde resta in memoria che è già uscita (niente doppioni).</summary>
        private void TogliDallaCoda(JobStampa job)
        {
            try
            {
                _archivio.EsitoJob(job.Id, true, null, false);
                lock (_statoBlocco) _giaStampate.Remove(job.Id);
            }
            catch (Exception ex) { LogManager.Error($"SPOOLER: {job.Descrizione} stampata ma non tolta dalla coda: {ex.Message}"); }
        }
    }
}
