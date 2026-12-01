using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>tavoli.db vero (SQLite): tavolo aperto anche vuoto, storni persistenti, coda in ordine, eliminacode.</summary>
    public static class TestArchivio
    {
        public static void Esegui()
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var a = new ArchivioTavoli(dir);
                var t = a.ApriTavolo(1, 5);
                Ok(t != null && t.Id > 0, "apre il tavolo 5");
                var riga = new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = 1, Descrizione = "PIZZA", Quantita = 2, PrezzoCentesimi = 600, CentroProduzioneId = 3 };
                a.Salva(t, new List<RigaScontrino> { riga });
                Uguale(1, a.Righe(t.Id).Count, "riga salvata");
                Uguale(1200, a.Aperti().Single(x => x.Numero == 5).TotaleCent, "totale del tavolo nella mappa");

                a.Salva(t, new List<RigaScontrino>(), storniPendenti: new[] { riga });
                Ok(a.Aperti().Any(x => x.Id == t.Id), "salvataggio continuo vuoto: il tavolo resta aperto");
                Uguale(1, a.StorniPendenti(t.Id).Count, "storno pendente salvato");
                Uguale(0, a.Righe(t.Id).Count, "lo storno non conta come riga del conto");

                var job = new JobStampa { Tipo = TipoJob.Comanda, Descrizione = "COMANDA T5", Stampante = "PIZZERIA", IP = "10.0.0.1", Porta = 9100, Dati = new byte[] { 1, 2, 3 } };
                a.Salva(t, new List<RigaScontrino> { riga }, new[] { job });
                var coda = a.CodaDaStampare(true);
                Ok(coda.Count == 1 && coda[0].SalaId == 1 && coda[0].NumeroTavolo == 5, "stampa in coda con il suo tavolo");
                a.EsitoJob(coda[0].Id, false, "spenta", true);
                Ok(a.TavoliConErroreStampa().Contains("1:5"), "tavolo segnato con errore di stampa");

                a.SpostaTavolo(t.Id, 1, 9);
                Ok(a.TavoliConErroreStampa().Contains("1:9") && !a.TavoliConErroreStampa().Contains("1:5"), "l'errore di stampa segue il tavolo spostato");
                Ok(a.Aperti().Single(x => x.Id == t.Id).Numero == 9, "tavolo spostato al 9");

                a.Salva(t, new List<RigaScontrino>(), storniPendenti: new[] { riga });
                var soloStorni = a.Aperti().Single(x => x.Id == t.Id);
                Ok(soloStorni.Occupato && soloStorni.Articoli == 0, "tavolo con soli storni da inviare: resta occupato in mappa");

                int e1 = a.ProssimoEliminacode(), e2 = a.ProssimoEliminacode();
                Uguale(e1 + 1, e2, "eliminacode progressivo");
                a.AzzeraEliminacode();
                Uguale(1, a.ProssimoEliminacode(), "dopo la chiusura riparte da 1");

                a.Salva(t, new List<RigaScontrino>(), liberaSeVuoto: true);
                Ok(!a.Aperti().Any(x => x.Id == t.Id), "uscendo vuoto il tavolo si libera");

                // numeri: la giornata cambia alle 5, non a mezzanotte; la chiusura azzera anche il progressivo comande
                Uguale("2026-11-27", ArchivioTavoli.GiornataLavorativa(new DateTime(2026, 11, 28, 1, 30, 0)), "all'1:30 è ancora la giornata di ieri");
                Uguale("2026-11-28", ArchivioTavoli.GiornataLavorativa(new DateTime(2026, 11, 28, 5, 1, 0)), "dalle 5 è la giornata nuova");
                a.ProssimoProgressivoComanda(); a.ProssimoProgressivoComanda();
                a.AzzeraEliminacode();
                Uguale(1, a.ProssimoProgressivoComanda(), "chiusura fiscale: anche il progressivo comande riparte da 1");

                // UNISCI tra tavoli a punti diversi: il VAI stampa solo i piatti non ancora partiti
                var imp = new PosTouch.Core.Configurazione.Impostazioni();
                imp.Sale.AbilitaPortate = true;
                imp.Sale.SeparatoriPortate = new List<string> { "SEGUE", "SEGUE 2" };
                RigaScontrino Sep() => new RigaScontrino { Tipo = TipoRiga.Portata, Descrizione = Portate.Descrizione("SEGUE"), Quantita = 0, Portata = 1 };
                RigaScontrino Piatto(string d) => new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = 7, Descrizione = d, Quantita = 1, PrezzoCentesimi = 1000, CentroProduzioneId = 2, Portata = 1, Comandata = true };
                var t3 = a.ApriTavolo(1, 3);
                a.Salva(t3, new List<RigaScontrino> { Sep(), Piatto("CARBONARA") });
                var t6 = a.ApriTavolo(1, 6);
                t6.PortataCorrente = 1;   // il 6 ha già fatto VAI SEGUE
                a.Salva(t6, new List<RigaScontrino> { Sep(), Piatto("TAGLIATA") });
                Uguale(1, a.Aperti().Single(x => x.Id == t6.Id).PortataCorrente, "portata corrente del 6 salvata");
                var s3 = new SessioneTavolo(a, new SpoolerComande(a), () => imp, 1, 3);
                s3.Unisci(new[] { t6.Id });
                Uguale(0, s3.Tavolo.PortataCorrente, "unito: portata corrente del tavolo più indietro");
                var av = s3.PreparaAvanza();
                Ok(av.Possibile && av.Messaggio.Contains("CARBONARA") && !av.Messaggio.Contains("TAGLIATA"), "VAI dopo UNISCI: solo i piatti non ancora partiti");
                Ok(a.Righe(t3.Id).Any(r => r.Descrizione == "TAGLIATA" && r.VaiPartito), "piatto già partito ricordato nell'archivio");

                // ⏱ tempi e ☕ fine pasto salvati col tavolo
                var t8 = a.ApriTavolo(1, 8);
                t8.UltimoOrdine = new DateTime(2026, 11, 28, 20, 10, 0);
                t8.UltimoVai = new DateTime(2026, 11, 28, 20, 40, 0);
                t8.FinePasto = true;
                a.Salva(t8, new List<RigaScontrino> { Piatto("TIRAMISU") });
                var l8 = a.Aperti().Single(x => x.Id == t8.Id);
                Ok(l8.UltimoOrdine == t8.UltimoOrdine && l8.UltimoVai == t8.UltimoVai && l8.FinePasto, "tempi e fine pasto salvati");
                Uguale("VAI", l8.UltimoEvento?.tipo, "ultimo evento = il più recente (VAI)");
                Ok(a.ApriTavolo(1, 8).FinePasto, "riaprendo il tavolo il fine pasto resta");

                // 🖨️ più comande per la stessa stampante spenta: tutte "ferme", RIPROVA di una riparte dalla prima
                foreach (var vecchia in a.CodaDaStampare(true)) a.EliminaJob(vecchia.Id);
                JobStampa J(string d, string ip) => new JobStampa { Tipo = TipoJob.Comanda, Descrizione = d, Stampante = "CUCINA", IP = ip, Porta = 9100, Dati = new byte[] { 1 } };
                a.AccodaStampe(new[] { J("C1", "10.0.0.5"), J("C2", "10.0.0.5"), J("C3", "10.0.0.5"), J("B1", "10.0.0.6") });
                var cq = a.CodaDaStampare(true);
                a.EsitoJob(cq[0].Id, false, "spenta", true);   // C1 in errore
                Uguale(3, a.ContaInErrore(), "C1 in errore + C2 e C3 ferme dietro (B1 di un'altra stampante no)");
                a.RiprovaJob(cq[2].Id);   // RIPROVA su C3
                var dopoR = a.CodaDaStampare(true);
                Ok(dopoR.All(j => j.Stato == StatoJob.InAttesa) && dopoR.First(j => j.Descrizione == "C1").Tentativi == 0, "RIPROVA su C3 fa ripartire anche C1 (prima di lei) con i tentativi da capo");
                Uguale(0, a.ContaInErrore(), "dopo RIPROVA nessuna stampa ferma");
                foreach (var j in dopoR) a.EliminaJob(j.Id);

                // 🖨️ primo tentativo fallito (non ancora avviso): il tavolo si segna subito; interrotta a metà = RISTAMPA
                var jt = J("C9", "10.0.0.7"); jt.SalaId = 1; jt.NumeroTavolo = 9;
                a.AccodaStampe(new[] { jt });
                var c9 = a.CodaDaStampare(true).Single(j => j.Descrizione == "C9");
                Ok(!c9.Ristampa && !a.TavoliConErroreStampa().Contains("1:9"), "comanda appena accodata: tavolo non segnato");
                a.EsitoJob(c9.Id, false, "spenta", false, inviataInParte: true);
                c9 = a.CodaDaStampare(true).Single(j => j.Descrizione == "C9");
                Ok(a.TavoliConErroreStampa().Contains("1:9"), "primo tentativo fallito: tavolo segnato subito");
                Ok(c9.Ristampa && c9.Stato == StatoJob.InAttesa, "invio interrotto a metà: resta in attesa e la prossima esce come RISTAMPA");
                a.EliminaJob(c9.Id);
                Ok(!a.TavoliConErroreStampa().Contains("1:9"), "stampata: segno tolto");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
