using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;

namespace PosTouch.Core.Stampa
{
    /// <summary>
    /// 🧾 Foglio consegna (solo domicilio): numero e orario, cliente e indirizzo grandi, articoli e totale,
    /// fattorino e barcode da leggere al rientro.
    /// </summary>
    public static class LayoutConsegna
    {
        private static readonly CultureInfo It = new CultureInfo("it-IT");
        private static string E(int cent) => (cent / 100m).ToString("F2", It);

        /// <param name="pagamento">riga grande per il fattorino: "GIA' PAGATO" o "DA INCASSARE ..." (null = nessuna)</param>
        /// <param name="righeTesto">ordine già chiuso: righe dal riepilogo ("2 x Margherita") e <paramref name="totaleCent"/></param>
        public static byte[] Crea(string intestazione, int numero, DatiAsporto a, IList<RigaScontrino> righe, string fattorino, long tavoloId, DateTime quando,
                                  string pagamento = null, IList<string> righeTesto = null, int? totaleCent = null)
        {
            const int L = EscPos.Colonne;
            var p = new EscPos();
            if (!string.IsNullOrWhiteSpace(intestazione)) p.Centrato(intestazione, true, false);
            p.Centro().Grassetto(true).DoppiaDimensione().Inverso(true).Testo($" CONSEGNA N. {numero} ").Inverso(false).Normale();
            if (a?.Orario != null)
            {
                bool altroGiorno = ArchivioTavoli.GiornataLavorativa(a.Orario.Value) != ArchivioTavoli.GiornataLavorativa(quando);
                p.DoppiaDimensione().Testo(altroGiorno ? $"{a.Orario.Value:dd/MM} ORE {a.Orario.Value:HH:mm}" : $"ORE {a.Orario.Value:HH:mm}").Normale();
            }
            p.Grassetto(false).Sinistra().Testo(new string('=', L));
            if (a != null)
            {
                if (!string.IsNullOrWhiteSpace(a.Nome)) p.Grassetto(true).DoppiaAltezza().Testo(a.Nome.Trim().ToUpperInvariant()).Normale().Grassetto(false);
                if (!string.IsNullOrWhiteSpace(a.Indirizzo)) p.Grassetto(true).DoppiaAltezza().Testo(a.Indirizzo.Trim()).Normale().Grassetto(false);
                if (!string.IsNullOrWhiteSpace(a.Dettagli)) p.Testo(a.Dettagli.Trim());
                if (!string.IsNullOrWhiteSpace(a.Telefono)) p.Grassetto(true).Testo($"Tel. {a.Telefono.Trim()}").Grassetto(false);
                if (!string.IsNullOrWhiteSpace(a.NotaCliente)) p.Testo($"Nota: {a.NotaCliente.Trim()}");
                if (!string.IsNullOrWhiteSpace(a.NotaOrdine)) p.Grassetto(true).Inverso(true).Testo($" {a.NotaOrdine.Trim()} ").Inverso(false).Grassetto(false);
            }
            p.Testo(new string('-', L));
            var art = (righe ?? new List<RigaScontrino>()).Where(r => r.Tipo == TipoRiga.Prodotto).ToList();
            foreach (var t in righeTesto ?? new List<string>())
                if (!string.IsNullOrWhiteSpace(t)) p.Testo(t.Length > L ? t.Substring(0, L) : t);
            foreach (var r in art)
            {
                string qta = r.Quantita.ToString("0.###", It);
                string desc = r.Descrizione ?? "";
                string prezzo = E(r.ImportoCentesimi);
                int max = L - qta.Length - 2 - prezzo.Length - 1;
                if (desc.Length > max) desc = desc.Substring(0, Math.Max(max - 1, 1)) + ".";
                p.Testo(EscPos.DueColonne($"{qta}x {desc}", prezzo));
            }
            foreach (var s in (righe ?? new List<RigaScontrino>()).Where(r => r.Tipo == TipoRiga.Sconto))
                p.Testo(EscPos.DueColonne(s.Descrizione.Replace("€", "euro"), E(s.ImportoCentesimi)));
            int totale = totaleCent ?? (righe ?? new List<RigaScontrino>()).Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi);
            p.Testo(new string('-', L));
            p.Grassetto(true).DoppiaAltezza().Testo(EscPos.DueColonne("TOTALE EURO", E(totale), 24)).Normale().Grassetto(false);
            // il fattorino deve sapere a colpo d'occhio se chiedere i soldi
            if (!string.IsNullOrWhiteSpace(pagamento))
                p.Vuota().Centro().Grassetto(true).DoppiaDimensione().Inverso(true).Testo($" {pagamento.Trim()} ").Inverso(false).Normale().Grassetto(false).Sinistra();
            if (!string.IsNullOrWhiteSpace(fattorino)) p.Testo(new string('-', L)).Grassetto(true).Testo($"Fattorino: {fattorino.Trim().ToUpperInvariant()}").Grassetto(false);
            p.Vuota().Centro().Barcode128(SospesoFattorino.CodiceConsegna(tavoloId));
            p.Testo(quando.ToString("dd/MM/yyyy HH:mm", It)).Sinistra();
            return p.Byte();
        }
    }
}
