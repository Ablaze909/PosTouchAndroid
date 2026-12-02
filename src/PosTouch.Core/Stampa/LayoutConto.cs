using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PosTouch.Core.Modelli;

namespace PosTouch.Core.Stampa
{
    /// <summary>
    /// Conto non fiscale su termica 80 mm: stessa impaginazione di StampaContoAsync del PC
    /// (intestazione, righe, subtotale/sconto, TOTALE EURO, contanti/resto, data e ora, taglio).
    /// </summary>
    public static class LayoutConto
    {
        private static readonly CultureInfo It = new CultureInfo("it-IT");
        private static string E(decimal v) => v.ToString("F2", It);

        /// <summary>Copie delle righe con la descrizione lunga al posto della breve (solo per stampare: il conto salvato resta com'è).</summary>
        public static List<RigaScontrino> ConDescrizioneLunga(IEnumerable<RigaScontrino> righe)
            => righe.Select(r => { var c = r.Copia(); c.Descrizione = r.DescrizioneLungaOBreve; return c; }).ToList();

        public static byte[] Crea(IList<RigaScontrino> righe, int numero, string intestazione1, string intestazione2,
                                  string intestazione3, bool accorpa, DateTime quando, decimal versato = 0, decimal resto = 0,
                                  bool stampaNumero = false, bool varianti = false, int eliminacode = 0, int coperti = 0,
                                  IList<string> cliente = null, IList<string> piede = null)
        {
            const int L = EscPos.Colonne;
            var p = new EscPos();

            p.Centrato(string.IsNullOrWhiteSpace(intestazione1) ? "CONTO" : intestazione1, true, true);
            if (!string.IsNullOrWhiteSpace(intestazione2)) p.Centrato(intestazione2, false, false);
            if (!string.IsNullOrWhiteSpace(intestazione3)) p.Centrato(intestazione3, false, false);
            p.Linea().Vuota();
            if (cliente != null && cliente.Count > 0)
            {
                // asporto: tipo, orario e cliente sotto l'intestazione
                p.Sinistra().Grassetto(true).Testo(cliente[0]).Grassetto(false);
                foreach (var riga in cliente.Skip(1)) p.Testo(riga);
                p.Linea().Vuota();
            }

            var prodotti = righe.Where(r => r.Tipo == TipoRiga.Prodotto).ToList();
            var daStampare = accorpa ? Accorpa(prodotti) : Esplodi(prodotti);

            p.Sinistra();
            foreach (var r in daStampare)
            {
                string qta = r.IsAPeso ? r.Quantita.ToString("F3", It) : r.Quantita.ToString("0.###", It);   // 1,5 resta 1,5 (prima "2x")
                string unita = r.IsAPeso ? $" {r.UnitaPeso}" : "x";
                string prezzo = E(r.ImportoEuro);
                string desc = r.Descrizione ?? "";
                int maxDesc = L - qta.Length - unita.Length - 1 - prezzo.Length - 1;
                // descrizione lunga (fino a 50): a capo a parola intera, la seconda riga sotto la descrizione (prima: tagliata con "...")
                int rientro = Math.Min(qta.Length + unita.Length + 1, L / 2);
                var parti = LayoutComanda.ACapo(desc, Math.Max(maxDesc, 4), L - rientro);
                p.Testo(EscPos.DueColonne($"{qta}{unita} {parti[0]}", prezzo));
                foreach (var seguito in parti.Skip(1)) p.Testo(new string(' ', rientro) + seguito);
                foreach (var vt in Vendita.Combinazioni.RigheSotto(r.VariantiTesto, varianti))   // gusti sempre, varianti se richieste
                    p.Testo($"    {vt}");
            }

            var sconti = righe.Where(r => r.Tipo == TipoRiga.Sconto).ToList();
            if (sconti.Count > 0)
            {
                p.Testo(new string('-', L));
                int subtot = prodotti.Sum(r => r.ImportoCentesimi);
                p.Grassetto(true).Testo(EscPos.DueColonne("SUBTOTALE", E(subtot / 100m))).Grassetto(false);
                foreach (var s in sconti)
                    p.Grassetto(true).Testo(EscPos.DueColonne(s.Descrizione.Replace("€", "euro"), E(s.ImportoCentesimi / 100m))).Grassetto(false);
            }

            decimal totale = righe.Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi) / 100m;
            p.Linea().Vuota();
            p.DoppiaAltezza().Grassetto(true)
             .Testo(EscPos.DueColonne("TOTALE EURO", E(totale), 24))
             .Grassetto(false).Normale();

            // MEDIA PER COPERTO (opzione "Totale a persona", come il PC): solo con i coperti
            if (coperti > 0)
            {
                decimal media = Math.Round(totale / coperti, 2, MidpointRounding.AwayFromZero);
                p.Vuota().Testo(EscPos.DueColonne($"Coperti {coperti}  Totale/Persona:", E(media)));
            }

            if (versato > 0 && resto >= 0)
            {
                p.Vuota();
                p.Testo(EscPos.DueColonne("CONTANTI", E(versato)));
                p.Grassetto(true).Testo(EscPos.DueColonne("RESTO", E(resto))).Grassetto(false);
            }

            p.Vuota().Linea().Vuota();
            if (stampaNumero) p.Centrato($"Conto N. {numero}", true, false);
            string operatore = OperatoreStampa.Corrente();
            if (operatore.Length > 0) p.Centrato($"Operatore: {operatore}", false, false);
            if (eliminacode > 0)   // comanda da banco: numero da consegnare al cliente
            {
                p.Centrato("*** BANCO - ELIMINACODE ***", true, false);
                p.Centro().Stile(8).Testo($"N. {eliminacode:D3}").ResetStile().Sinistra();
            }
            p.Centrato(quando.ToString("dd/MM/yyyy - HH:mm:ss", It), false, false);
            if (piede != null && piede.Any(x => !string.IsNullOrWhiteSpace(x)))
            {
                p.Vuota();
                foreach (var riga in piede.Where(x => !string.IsNullOrWhiteSpace(x)))
                {
                    // messaggio di cortesia: contato come esce ("€" → "euro") e mai oltre la riga (non va a capo storto)
                    string t = EscPos.Sanitizza(riga.Trim());
                    p.Centrato(t.Length > L ? t.Substring(0, L) : t, false, false);
                }
            }
            return p.Byte();   // salto righe e taglio: Finitura (parametri preconti)
        }

        /// <summary>Stampa di prova dalle impostazioni.</summary>
        public static byte[] Prova(string intestazione1, string ip, int porta)
        {
            var p = new EscPos();
            p.Centrato(string.IsNullOrWhiteSpace(intestazione1) ? "POS TOUCH" : intestazione1, true, true);
            p.Linea().Centrato("STAMPA DI PROVA", true, false).Linea().Vuota();
            p.Testo(EscPos.DueColonne("Stampante", $"{ip}:{porta}"));
            p.Testo(EscPos.DueColonne("Accentate", "à è é ì ò ù"));
            p.Testo(EscPos.DueColonne("Maiuscole", "À È É Ì Ò Ù"));
            p.Testo(EscPos.DueColonne("Allineamento", "1234,56"));
            p.Vuota().Centrato(DateTime.Now.ToString("dd/MM/yyyy - HH:mm:ss", It), false, false);
            return p.Byte();
        }

        // Accorpa: stesso articolo e stesso prezzo in una riga (pesi esclusi), come il PC
        private static List<RigaScontrino> Accorpa(List<RigaScontrino> righe)
        {
            var r = new List<RigaScontrino>();
            foreach (var x in righe)
            {
                // solo quantità intere: 0,5 + 0,5 a 7,99 darebbe una riga da 7,99 con un totale di 8,00 (righe che non tornano)
                bool intera = x.Quantita == Math.Floor(x.Quantita);
                var es = intera && !x.IsAPeso && x.ProdottoId.HasValue && string.IsNullOrEmpty(x.VariantiTesto)
                    ? r.FirstOrDefault(y => !y.IsAPeso && y.Quantita == Math.Floor(y.Quantita) && y.ProdottoId == x.ProdottoId && y.PrezzoCentesimi == x.PrezzoCentesimi && string.IsNullOrEmpty(y.VariantiTesto))
                    : null;
                if (es != null) es.Quantita += x.Quantita;
                else r.Add(x.Copia());
            }
            return r;
        }

        // Esplodi: una riga per pezzo (pesi e quantità decimali restano intere)
        private static List<RigaScontrino> Esplodi(List<RigaScontrino> righe)
        {
            var r = new List<RigaScontrino>();
            foreach (var x in righe)
            {
                if (!x.IsAPeso && x.Quantita > 1 && x.Quantita == Math.Floor(x.Quantita))
                    for (int i = 0; i < (int)x.Quantita; i++) { var c = x.Copia(); c.Quantita = 1; r.Add(c); }
                else r.Add(x.Copia());
            }
            return r;
        }
    }
}
