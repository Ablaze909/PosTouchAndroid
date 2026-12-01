using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace PosTouch.Core.Stampa
{
    /// <summary>Una stampa alla volta per ogni stampante (IP:porta): conti, comande e prove non si accavallano.</summary>
    public static class AccessoStampanti
    {
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> _blocchi = new ConcurrentDictionary<string, SemaphoreSlim>();

        private static SemaphoreSlim Blocco(string ip, int porta) =>
            _blocchi.GetOrAdd($"{ip}:{porta}", _ => new SemaphoreSlim(1, 1));

        public static Task<bool> PrendiAsync(string ip, int porta, TimeSpan attesa) => Blocco(ip, porta).WaitAsync(attesa);

        public static void Rilascia(string ip, int porta) => Blocco(ip, porta).Release();

        /// <summary>Collega, invia e chiude, con il blocco della stampante. Restituisce null se ok, altrimenti l'errore.</summary>
        public static async Task<string> InviaAsync(string ip, int porta, byte[] dati, TimeSpan attesa, bool controlloStato = false)
            => (await InviaConEsitoAsync(ip, porta, dati, attesa, controlloStato)).errore;

        /// <summary>Stampanti (IP:porta) che non hanno mai risposto alla domanda sullo stato: volte di fila.</summary>
        private static readonly ConcurrentDictionary<string, int> _mutePerStato = new ConcurrentDictionary<string, int>();
        /// <summary>Dopo tante volte senza risposta non si chiede più (ogni domanda senza risposta costava 0,8 s).</summary>
        public const int MaxSenzaRispostaStato = 2;

        /// <summary>
        /// Come <see cref="InviaAsync"/>, e in più dice se l'invio si è interrotto DOPO aver cominciato a mandare i dati
        /// (parte della stampa può essere uscita: chi ritenta lo segnala con RISTAMPA).
        /// </summary>
        public static async Task<(string errore, bool inviatoInParte)> InviaConEsitoAsync(string ip, int porta, byte[] dati, TimeSpan attesa, bool controlloStato = false)
        {
            if (!await PrendiAsync(ip, porta, attesa)) return ("Stampante occupata da un'altra stampa.", false);
            bool invioIniziato = false;
            try
            {
                using var st = new StampanteTermica(ip, porta);
                if (!await st.ConnettiAsync()) return (st.UltimoErrore, false);
                string chiave = $"{ip}:{porta}";
                if (controlloStato && (_mutePerStato.TryGetValue(chiave, out var mute) ? mute : 0) < MaxSenzaRispostaStato)
                {
                    var (problema, risposto) = await st.StatoAsync();
                    if (risposto) _mutePerStato.TryRemove(chiave, out _);
                    else if (_mutePerStato.AddOrUpdate(chiave, 1, (_, n) => n + 1) == MaxSenzaRispostaStato)
                        PosTouch.Core.Diagnostica.LogManager.Warning($"Stampante {chiave}: non risponde al controllo di stato, non lo si chiede più (stampa senza controllo)");
                    if (problema != null) return (problema, false);
                }
                invioIniziato = true;
                await st.InviaAsync(dati);
                return (null, false);
            }
            catch (Exception ex)
            {
                return (PosTouch.Core.Diagnostica.ErroriRete.Testo(ex), invioIniziato);
            }
            finally
            {
                Rilascia(ip, porta);
            }
        }
    }
}
