using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PosTouch.Core.Sale;
using PosTouch.Core.Stampa;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>Comanda nuova per una stampante già ferma: avviso subito (prima arrivava solo per la prima comanda).</summary>
    public static class TestAvvisoFerme
    {
        public static void Esegui()
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var a = new ArchivioTavoli(dir);
                JobStampa J(string d, int tav) => new JobStampa { Tipo = TipoJob.Comanda, Descrizione = $"COMANDA Sala 1 — {d}", Stampante = "PIZZERIA", IP = "192.0.2.1", Porta = 9100, Dati = new byte[] { 1 }, SalaId = 1, NumeroTavolo = tav };
                a.AccodaStampe(new[] { J("TAVOLO 1", 1) });
                var prima = a.CodaDaStampare(true).Single();
                a.EsitoJob(prima.Id, false, "Stampante non raggiungibile (192.0.2.1:9100): spento", true);

                var avvisi = new List<JobStampa>();
                var sp = new SpoolerComande(a);
                sp.StampaInErrore += j => { lock (avvisi) avvisi.Add(j); };
                a.AccodaStampe(new[] { J("TAVOLO 20", 20) });
                sp.Avvia();
                sp.Sveglia();
                for (int i = 0; i < 30 && avvisi.Count == 0; i++) Thread.Sleep(100);
                List<JobStampa> copia; lock (avvisi) copia = avvisi.ToList();
                Ok(copia.Any(j => j.Descrizione.EndsWith("TAVOLO 20")), "comanda nuova dietro una stampante ferma: avviso subito");
                Uguale("Spenta o scollegata", ErroriStampa.Breve(copia.FirstOrDefault()?.UltimoErrore), "causa in poche parole");
                sp.Sveglia();
                Thread.Sleep(300);
                lock (avvisi) Uguale(1, avvisi.Count(j => j.Descrizione.EndsWith("TAVOLO 20")), "un solo avviso per comanda");
                Uguale("Carta finita: cambia il rotolo", ErroriStampa.Breve("Carta finita: cambia il rotolo."), "carta finita");
                Uguale("Coperchio aperto: chiudilo", ErroriStampa.Breve("Coperchio della stampante aperto: chiudilo."), "coperchio");
                sp.Pausa();
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
