using System;
using System.Diagnostics;
using System.Threading.Tasks;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Fiscale;

namespace PosTouch.Core.Vendita
{
    /// <summary>
    /// Numero dello scontrino sul registratore, per i casi dubbi ("VERIFICARE LO SCONTRINO"): si legge a scontrino chiuso,
    /// sulla stessa connessione, e nel dubbio si confronta con una lettura nuova. Solo un aiuto: decide sempre l'operatore.
    /// Se il registratore non risponde a questa domanda per 2 volte, non si chiede più fino al riavvio (niente attese a vuoto).
    /// </summary>
    public partial class ServizioVendita
    {
        private (int Azzeramento, int Scontrino)? _progressivoNoto;   // ultima lettura a scontrino chiuso (null = sconosciuta)
        // il numero di PRIMA della vendita in corso: preso all'inizio di ogni emissione, poi _progressivoNoto si azzera
        // (prima, dopo un dubbio risolto a mano, restava quello vecchio e un "+1" poteva essere lo scontrino precedente)
        private (int Azzeramento, int Scontrino)? _progressivoPrima;

        /// <summary>Inizio di un'emissione: il numero noto diventa "quello di prima" e si dimentica.</summary>
        private void InizioProgressivo() { _progressivoPrima = _progressivoNoto; _progressivoNoto = null; }
        private int _progressiviFalliti;
        private const int MaxProgressiviFalliti = 2;

        /// <summary>
        /// Legge e ricorda il numero, solo a fine scontrino e subito prima di chiudere il collegamento (una risposta in
        /// ritardo non può finire su un altro comando). Non fa mai fallire la vendita.
        /// </summary>
        private async Task RicordaProgressivoAsync(IFiscalConnector rt)
        {
            if (_progressiviFalliti >= MaxProgressiviFalliti) { _progressivoNoto = null; return; }
            var sw = Stopwatch.StartNew();
            try
            {
                var p = await rt.LeggiProgressiviVeloceAsync();
                if (p == null) { _progressiviFalliti++; _progressivoNoto = null; return; }
                _progressiviFalliti = 0;
                _progressivoNoto = p;
            }
            catch (Exception ex) { _progressiviFalliti++; _progressivoNoto = null; LogManager.Debug($"Progressivo RT: {ex.Message}"); }
            finally { if (sw.ElapsedMilliseconds > 300) LogManager.Info($"⏱ PROGRESSIVO RT: {sw.ElapsedMilliseconds} ms"); }
        }

        /// <summary>
        /// Nel dubbio dopo la chiusura: confronta il numero dello scontrino con quello di prima della vendita.
        /// Restituisce una frase per l'operatore, o null se non si può dire nulla (registratore muto, azzeramento fatto, salti).
        /// </summary>
        public async Task<string> ConfrontaProgressivoAsync()
        {
            var prima = _progressivoPrima;
            if (prima == null || _progressiviFalliti >= MaxProgressiviFalliti) return null;
            // mai più di 4 s davanti al cliente: il dubbio nasce spesso da un registratore lento (poi decide l'operatore)
            var lavoro = ConfrontaInternoAsync(prima.Value);
            var finito = await Task.WhenAny(lavoro, Task.Delay(TimeSpan.FromSeconds(4)));
            if (finito != lavoro) { LogManager.Info("Confronto progressivo RT: oltre 4 s, saltato"); return null; }
            return await lavoro;
        }

        private async Task<string> ConfrontaInternoAsync((int Azzeramento, int Scontrino) prima)
        {
            if (!await AccessoRT.PrendiAsync(TimeSpan.FromSeconds(5))) return null;
            try
            {
                using var rt = _creaRT(_impostazioni());
                if (!await rt.ConnectAsync()) return null;
                try
                {
                    bool? aperto = null;
                    try { aperto = await rt.StatoScontrinoDopoChiusuraAsync(); } catch { }
                    if (aperto == true)
                        return "Il registratore ha ancora lo scontrino APERTO: non è uscito, ma sistemata la carta o il coperchio potrebbe uscire da solo.";
                    // il confronto vale solo a scontrino sicuramente CHIUSO (Epson qui non lo dice: nessun aiuto)
                    if (aperto != false) return null;
                    var ora = await rt.LeggiProgressiviVeloceAsync();
                    if (ora == null || ora.Value.Azzeramento != prima.Azzeramento) return null;
                    int diff = ora.Value.Scontrino - prima.Scontrino;
                    LogManager.Info($"Progressivo RT nel dubbio: prima {prima.Scontrino}, adesso {ora.Value.Scontrino}");
                    if (diff == 1) return $"Il registratore segna UNO SCONTRINO IN PIÙ (n. {prima.Scontrino} → {ora.Value.Scontrino}): molto probabilmente è USCITO.";
                    if (diff == 0) return "Il registratore NON segna scontrini in più: molto probabilmente NON è uscito.";
                    return null;
                }
                finally { rt.Disconnect(); }
            }
            catch (Exception ex) { LogManager.Debug($"Confronto progressivo RT: {ex.Message}"); return null; }
            finally { AccessoRT.Rilascia(); }
        }
    }
}
