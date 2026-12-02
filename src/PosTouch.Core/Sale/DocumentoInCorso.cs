using System;
using System.Text.Json;

namespace PosTouch.Core.Sale
{
    /// <summary>
    /// Segno scritto sul tavolo PRIMA di mandare scontrino o conto: se l'app si chiude a metà (Android, batteria),
    /// alla riapertura si sa cosa stava uscendo e si chiede se è stato stampato (niente secondo scontrino).
    /// Tolto se il documento sicuramente non è uscito; il tavolo pagato si chiude e il segno sparisce con lui.
    /// </summary>
    public class DocumentoInCorso
    {
        public const string Scontrino = "SCONTRINO";
        public const string Conto = "CONTO";

        /// <summary>SCONTRINO o CONTO.</summary>
        public string Tipo { get; set; } = Scontrino;
        /// <summary>Metodo di pagamento (Contanti, Carta, Misto); vuoto per il conto.</summary>
        public string Metodo { get; set; } = "";
        public int TotaleCent { get; set; }
        public int VersatoCent { get; set; }
        public int MistoContantiCent { get; set; }
        /// <summary>Lo stesso riferimento va con la vendita (o il conto) nello storico: se c'è, il documento è già registrato.</summary>
        public string Riferimento { get; set; } = "";
        public DateTime Ora { get; set; } = DateTime.Now;
        // asporto: fattorino scelto e "uscito adesso" al momento del pagamento (alla riapertura non si richiede)
        public int FattorinoId { get; set; }
        public string FattorinoNome { get; set; } = "";
        public bool EvasoOra { get; set; } = true;

        public string Descrizione
        {
            get
            {
                string metodo = Metodo switch
                {
                    "" or null => "",
                    _ => " " + Metodo.ToUpperInvariant()
                };
                return $"{Tipo}{metodo} € {TotaleCent / 100m:N2}";
            }
        }

        public string Scrivi() => JsonSerializer.Serialize(this);

        /// <summary>null se vuoto o illeggibile.</summary>
        public static DocumentoInCorso Leggi(string testo)
        {
            if (string.IsNullOrWhiteSpace(testo)) return null;
            try { return JsonSerializer.Deserialize<DocumentoInCorso>(testo); }
            catch { return null; }
        }
    }
}
