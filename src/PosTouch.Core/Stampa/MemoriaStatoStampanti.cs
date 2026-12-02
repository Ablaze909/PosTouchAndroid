using System;
using System.Collections.Generic;

namespace PosTouch.Core.Stampa
{
    /// <summary>
    /// Decide se chiedere lo stato a una stampante (IP:porta) prima di stampare.
    /// Una stampante che ha risposto almeno una volta lo sa dare: le si chiede sempre (una risposta mancata è solo rete lenta).
    /// Una che non ha mai risposto, dopo <see cref="MaxSenzaRisposta"/> volte di fila, la si richiede solo ogni <see cref="Riprova"/>:
    /// ogni domanda senza risposta fa aspettare quasi un secondo prima della stampa. La comanda parte comunque.
    /// </summary>
    public class MemoriaStatoStampanti
    {
        public const int MaxSenzaRisposta = 2;
        public static readonly TimeSpan Riprova = TimeSpan.FromMinutes(1);

        private class Info { public bool HaRisposto; public int SenzaRisposta; public DateTime UltimaDomanda; }
        private readonly Dictionary<string, Info> _info = new Dictionary<string, Info>();
        private readonly object _blocco = new object();

        public bool DaChiedere(string chiave, DateTime adesso)
        {
            lock (_blocco)
            {
                if (!_info.TryGetValue(chiave, out var i) || i.HaRisposto || i.SenzaRisposta < MaxSenzaRisposta) return true;
                return adesso - i.UltimaDomanda >= Riprova;
            }
        }

        /// <summary>Registra l'esito della domanda. True solo la volta in cui la stampante diventa "da richiedere ogni minuto" (per il log).</summary>
        public bool Esito(string chiave, bool risposto, DateTime adesso)
        {
            lock (_blocco)
            {
                if (!_info.TryGetValue(chiave, out var i)) _info[chiave] = i = new Info();
                i.UltimaDomanda = adesso;
                if (risposto) { i.HaRisposto = true; i.SenzaRisposta = 0; return false; }
                i.SenzaRisposta++;
                return !i.HaRisposto && i.SenzaRisposta == MaxSenzaRisposta;
            }
        }
    }
}
