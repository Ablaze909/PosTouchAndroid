using System.Collections.Generic;
using System.Linq;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Vendita;

namespace PosTouch.Core.Sale
{
    /// <summary>
    /// La riga tiene l'uscita che aveva l'articolo quando è stata battuta. Se quell'uscita è stata cancellata e poi
    /// l'articolo è stato corretto, prima di comandare si riprende l'uscita dall'articolo: prima la riga restava bloccata
    /// (avviso a ogni uscita dal tavolo, e anche le aggiunte dello stesso articolo si sommavano a lei).
    /// </summary>
    public static class UsciteRighe
    {
        /// <summary>Aggiorna le righe non comandate con uscita cancellata; restituisce quante ne ha corrette.</summary>
        public static int Aggiorna(IEnumerable<RigaScontrino> righe, ConfigStampe stampe)
        {
            if (righe == null || stampe == null || Carrello.RisolviProdotto == null) return 0;
            int n = 0;
            foreach (var r in righe.Where(r => r.Tipo == TipoRiga.Prodotto && !r.Comandata && r.CentroProduzioneId > 0 && stampe.UscitaCancellata(r.CentroProduzioneId)))
            {
                if (r.ProdottoId is not int id) continue;
                var p = Carrello.RisolviProdotto(id);
                if (p == null || p.CentroStampa == r.CentroProduzioneId) continue;
                r.CentroProduzioneId = p.CentroStampa;
                n++;
            }
            return n;
        }

        /// <summary>Avvisi per le righe che hanno ancora un'uscita che non esiste più (articolo non corretto).</summary>
        public static List<string> Cancellate(IEnumerable<RigaScontrino> righe, ConfigStampe stampe)
        {
            var l = new List<string>();
            if (righe == null || stampe == null) return l;
            foreach (var g in righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.CentroProduzioneId > 0 && stampe.UscitaCancellata(r.CentroProduzioneId))
                                   .GroupBy(r => r.CentroProduzioneId))
                l.Add($"{stampe.NomeUscita(g.Key)} non esiste più: comanda NON stampata.\nAVVISA A VOCE il reparto:\n" +
                      string.Join("\n", g.Select(r => $"• {r.Quantita:0.###} x {r.Descrizione}")) +
                      "\nCorreggi l'uscita di questi articoli (o della loro categoria).");
            return l;
        }
    }
}
