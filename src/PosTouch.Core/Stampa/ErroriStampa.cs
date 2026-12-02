using System;

namespace PosTouch.Core.Stampa
{
    /// <summary>Causa di una stampa ferma in poche parole, per l'avviso all'operatore (il testo completo resta nel log e nella coda).</summary>
    public static class ErroriStampa
    {
        public static string Breve(string errore)
        {
            string e = errore ?? "";
            bool Ha(string s) => e.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            // prima le cause il cui testo cita altre parole (la taglierina dice "apri il coperchio")
            if (Ha("Taglierina")) return "Taglierina bloccata: apri, togli la carta inceppata";
            if (Ha("Testina")) return "Testina calda: attendi qualche minuto";
            if (Ha("Carta finita")) return "Carta finita: cambia il rotolo";
            if (Ha("Coperchio")) return "Coperchio aperto: chiudilo";
            if (Ha("Guasto") || Ha("in errore")) return "Guasto: spegnila e riaccendila";
            if (Ha("occupata")) return "Occupata da un'altra stampa";
            if (Ha("Rete non disponibile")) return "Tablet senza rete (Wi-Fi o cavo)";
            if (Ha("rifiutato")) return "Accesa ma non pronta";
            if (Ha("oltre 6 ore")) return "Comanda di oltre 6 ore fa: solo a mano dalla coda";
            return "Spenta o scollegata";
        }
    }
}
