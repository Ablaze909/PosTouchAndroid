using PosTouch.Core.Configurazione;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Sale;

namespace PosTouch.App.Servizi
{
    /// <summary>
    /// 🧪 Solo per le prove di velocità: 1000 clienti e 100 ordini da asporto (50 ritiro, 50 consegna) creati con le
    /// stesse funzioni dell'app. Gli ordini si salvano con NO STAMPA: nessuna comanda esce sulle stampanti.
    /// </summary>
    public static class DatiDiCarico
    {
        private static readonly string[] Nomi = { "MARIO", "LUIGI", "ANNA", "GIULIA", "FRANCESCO", "SARA", "ANTONIO", "CHIARA", "GIUSEPPE", "LAURA",
            "SALVATORE", "ELENA", "VINCENZO", "MARTINA", "CIRO", "FEDERICA", "GENNARO", "ROSA", "PASQUALE", "TERESA" };
        private static readonly string[] Cognomi = { "ESPOSITO", "RUSSO", "ROMANO", "DE LUCA", "IOVINE", "CIRILLO", "AMATO", "RICCIO", "FERRARA", "D'ANGELO",
            "GRECO", "COPPOLA", "SORRENTINO", "MARINO", "DI MARTINO", "CAPUTO", "LANGELLA", "VITALE", "APREA", "GALLO" };
        private static readonly string[] Vie = { "VIA ROMA", "VIA NAZIONALE", "CORSO ITALIA", "VIA DEI MILLE", "VIA GARIBALDI", "VIA PASCOLI", "VIA PETRARCA",
            "VIA CAVOUR", "VIA VESUVIO", "VIA DEL MARE", "VIA SAN FRANCESCO", "VIA MAZZINI" };
        private static readonly string[] Comuni = { "SANT'ANTONIO ABATE", "SCAFATI", "ANGRI", "POMPEI", "GRAGNANO", "CASTELLAMMARE", "LETTERE", "PAGANI" };

        /// <summary>Crea clienti e ordini; restituisce (clienti, ordini). Da chiamare fuori dal thread grafico.</summary>
        public static (int clienti, int ordini) Crea(int nClienti = 1000, int nRitiro = 50, int nConsegna = 50)
        {
            var rnd = new Random(2026);
            var archivio = ContestoCassa.Tavoli;

            var clienti = new List<Cliente>(nClienti);
            for (int i = 0; i < nClienti; i++)
            {
                var k = new Cliente
                {
                    Nome = $"{Cognomi[rnd.Next(Cognomi.Length)]} {Nomi[rnd.Next(Nomi.Length)]} {i + 1}",
                    Telefono = $"3{rnd.Next(20, 99)}{rnd.Next(1000000, 9999999)}",
                    Via = $"{Vie[rnd.Next(Vie.Length)]} {rnd.Next(1, 200)}",
                    Comune = Comuni[rnd.Next(Comuni.Length)],
                    Citofono = i % 3 == 0 ? $"INT. {rnd.Next(1, 30)}" : "",
                    Piano = i % 4 == 0 ? rnd.Next(0, 6).ToString() : "",
                    Note = i % 10 == 0 ? "SUONARE DUE VOLTE" : ""
                };
                k.Id = archivio.SalvaCliente(k);
                clienti.Add(k);
            }

            var prodotti = ContestoCassa.Catalogo.TuttiProdotti
                .Where(p => p.Attivo && !p.IsCombinazione && !p.VenditaAPeso && !p.IsCoperto).ToList();
            if (prodotti.Count == 0) throw new InvalidOperationException("Nel catalogo non ci sono articoli da usare negli ordini.");

            // orari: dalla prossima fascia (+30 min) per 4 ore, ordini sparsi tra le fasce
            int passo = Math.Max(5, ContestoCassa.Impostazioni.Sale?.Asporto?.IntervalloMinuti ?? 15);
            var ora = DateTime.Now.AddMinutes(30);
            var inizio = new DateTime(ora.Year, ora.Month, ora.Day, ora.Hour, 0, 0).AddMinutes((ora.Minute / passo + 1) * passo);
            int fasce = Math.Max(1, 240 / passo);

            // ritiri e consegne mescolati
            var tipi = Enumerable.Repeat(false, nRitiro).Concat(Enumerable.Repeat(true, nConsegna)).OrderBy(_ => rnd.Next()).ToList();
            int fatti = 0;
            for (int i = 0; i < tipi.Count; i++)
            {
                bool consegna = tipi[i];
                var cliente = clienti[rnd.Next(clienti.Count)];
                var dati = new DatiAsporto { Consegna = consegna, Orario = inizio.AddMinutes(passo * rnd.Next(fasce)), Completo = true };
                dati.DaCliente(cliente);
                if (i % 7 == 0) dati.NotaOrdine = "PIZZE TAGLIATE";

                int numero = archivio.ProssimoNumeroAsporto();
                var s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, numero, dati.Nome);
                s.ImpostaAsporto(dati);
                int righe = rnd.Next(1, 7);
                for (int r = 0; r < righe; r++)
                    s.Carrello.Aggiungi(prodotti[rnd.Next(prodotti.Count)], rnd.Next(1, 4), null, true);
                s.EsciNoStampa();   // salvato e segnato come comandato, senza stampare
                try { archivio.RegistraOrdineCliente(cliente.Id); } catch { }
                fatti++;
            }
            LogManager.Info($"🧪 DATI DI CARICO: {clienti.Count} clienti, {fatti} ordini asporto");
            return (clienti.Count, fatti);
        }
    }
}
