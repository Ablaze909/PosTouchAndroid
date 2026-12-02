using System;
using System.Collections.Generic;
using System.Linq;
using PosTouch.Core.Modelli;

namespace PosTouch.Core.Vendita
{
    /// <summary>
    /// Raggruppa righe identiche (stesso reparto + descrizione + prezzo) sommando le quantità.
    /// Stessa regola di MainWindow.AccorpaRigheFiscali. Le righe originali non vengono modificate.
    /// </summary>
    public static class AccorpamentoRighe
    {
        /// <param name="testoRT">Testo che andrà davvero al registratore (breve o lunga, senza accenti, tagliato):
        /// righe con lo stesso testo stampato si uniscono, con testi diversi no. null = descrizione breve.</param>
        public static List<RigaScontrino> Accorpa(IEnumerable<RigaScontrino> righe, Func<RigaScontrino, string> testoRT = null)
        {
            testoRT ??= r => r.Descrizione;
            var risultato = new List<RigaScontrino>();
            foreach (var r in righe)
            {
                // come il PC: righe a peso mai accorpate (i centesimi arrotondati per riga non tornerebbero);
                // lo stesso per le quantità con decimali (2 × 0,5 a € 7,99 = 8,00 in cassa ma 7,99 accorpate sull'RT)
                bool intera = r.Quantita == decimal.Truncate(r.Quantita);
                var esistente = r.IsAPeso || !intera ? null : risultato.FirstOrDefault(x => !x.IsAPeso && x.Quantita == decimal.Truncate(x.Quantita) &&
                    x.RepartoFiscale == r.RepartoFiscale &&
                    testoRT(x) == testoRT(r) &&   // conta quello che si stampa (con la lunga: lunghe diverse = righe diverse)
                    x.PrezzoCentesimi == r.PrezzoCentesimi &&
                    (x.VariantiTesto ?? "") == (r.VariantiTesto ?? ""));   // varianti diverse = righe diverse
                if (esistente != null)
                    esistente.Quantita += r.Quantita;
                else
                    risultato.Add(r.Copia());
            }
            return risultato;
        }
    }
}
