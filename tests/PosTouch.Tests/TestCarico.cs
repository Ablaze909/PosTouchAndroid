using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Dati;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using PosTouch.Core.Vendita;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>
    /// Test di carico (solo con POSTOUCH_CARICO=1): una serata piena simulata sugli archivi veri (SQLite),
    /// con una stampante di rete finta e il registratore finto. Misura i tempi della logica, non del tablet.
    /// </summary>
    public static class TestCarico
    {
        private static readonly List<string> _report = new();

        private static void Misura(string cosa, int quante, Action azione)
        {
            var sw = Stopwatch.StartNew();
            azione();
            sw.Stop();
            Riga(cosa, quante, sw.Elapsed.TotalMilliseconds);
        }

        private static void Riga(string cosa, int quante, double ms)
        {
            string r = quante > 1
                ? $"{cosa,-58} {quante,6} in {ms / 1000,7:F2} s  →  {ms / quante,8:F2} ms l'una"
                : $"{cosa,-58} {ms,8:F1} ms";
            _report.Add(r);
            Console.WriteLine("  ⏱  " + r);
        }

        /// <summary>Stampante di rete finta: accetta, legge tutto e conta le stampe ricevute.</summary>
        private sealed class StampanteFinta : IDisposable
        {
            private readonly TcpListener _l = new(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource _stop = new();
            public int Porta => ((IPEndPoint)_l.LocalEndpoint).Port;
            public int Ricevute;
            public long Byte;

            public StampanteFinta()
            {
                _l.Start();
                _ = Task.Run(async () =>
                {
                    while (!_stop.IsCancellationRequested)
                    {
                        TcpClient c;
                        try { c = await _l.AcceptTcpClientAsync(_stop.Token); } catch { break; }
                        _ = Task.Run(async () =>
                        {
                            using (c)
                            {
                                var buf = new byte[8192];
                                var s = c.GetStream();
                                int n, tot = 0;
                                try { while ((n = await s.ReadAsync(buf, 0, buf.Length)) > 0) tot += n; } catch { }
                                if (tot > 0) { Interlocked.Increment(ref Ricevute); Interlocked.Add(ref Byte, tot); }
                            }
                        });
                    }
                });
            }

            public void Dispose() { _stop.Cancel(); try { _l.Stop(); } catch { } }
        }

        public static void Esegui()
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_carico_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            using var cucina = new StampanteFinta();
            using var bar = new StampanteFinta();
            try
            {
                // ── configurazione: 2 uscite (CUCINA, BAR), portate e comande accese, asporto con fasce da 15' ──
                var imp = new Impostazioni();
                imp.Sale.AbilitaComande = true;
                imp.Sale.AbilitaPortate = true;
                imp.Sale.SeparatoriPortate = new List<string> { "SEGUE", "SEGUE 2" };
                imp.Sale.FineGiornata = "05:00";
                imp.Sale.Asporto = new ConfigAsporto { Abilita = true, AbilitaConsegna = true, OrarioBase = "18:30", IntervalloMinuti = 15, MaxOrdiniFascia = 8, UsaFattorini = true };
                imp.Stampe = new ConfigStampe();
                imp.Stampe.Uscite.Add(new Uscita { Numero = 1, Nome = "CUCINA" });
                imp.Stampe.Uscite.Add(new Uscita { Numero = 2, Nome = "BAR" });
                imp.Stampe.Base.Uscite[1] = new ParametriStampa { IP = "127.0.0.1", Porta = cucina.Porta };
                imp.Stampe.Base.Uscite[2] = new ParametriStampa { IP = "127.0.0.1", Porta = bar.Porta };

                var archivio = new ArchivioTavoli(dir);
                var spooler = new SpoolerComande(archivio);
                var rnd = new Random(42);

                // catalogo in memoria: 300 articoli (pizze, primi, bibite)
                var prodotti = Enumerable.Range(1, 300).Select(i => new Prodotto
                {
                    Id = i, Descrizione = $"ARTICOLO {i}", PrezzoCentesimi = 150 + (i % 40) * 50,
                    RepartoFiscale = 1, AliquotaIVA = 10, CentroProduzioneId = i % 3 == 0 ? 2 : 1, CentroStampa = i % 3 == 0 ? 2 : 1
                }).ToList();
                Prodotto Caso() => prodotti[rnd.Next(prodotti.Count)];

                Console.WriteLine("\n  ── SALA: 120 tavoli aperti in serata ──");
                const int TAVOLI = 120;
                var sessioni = new List<SessioneTavolo>();
                Misura("apri tavolo + 8 articoli + esci con comanda", TAVOLI, () =>
                {
                    for (int n = 1; n <= TAVOLI; n++)
                    {
                        var s = new SessioneTavolo(archivio, spooler, () => imp, 1, n);
                        for (int k = 0; k < 8; k++) s.Carrello.Aggiungi(Caso(), 1 + rnd.Next(2), null, accorpa: true);
                        s.EsciConComanda();
                        sessioni.Add(s);
                    }
                });
                Misura("mappa tavoli: lettura di tutti i tavoli aperti", 50, () => { for (int i = 0; i < 50; i++) archivio.Aperti(); });
                Ok(archivio.Aperti().Count(t => t.SalaId == 1 && t.Occupato) == TAVOLI, $"{TAVOLI} tavoli occupati in mappa");

                Misura("salvataggio continuo (bozza) su un tavolo pieno", 500, () =>
                {
                    var s = new SessioneTavolo(archivio, spooler, () => imp, 1, 1);
                    for (int i = 0; i < 500; i++) s.SalvaBozza();
                });

                Misura("riapri tavolo + 4 articoli + esci (secondo giro)", TAVOLI, () =>
                {
                    for (int n = 1; n <= TAVOLI; n++)
                    {
                        var s = new SessioneTavolo(archivio, spooler, () => imp, 1, n);
                        for (int k = 0; k < 4; k++) s.Carrello.Aggiungi(Caso(), 1, null, accorpa: true);
                        s.EsciConComanda();
                    }
                });

                Console.WriteLine("\n  ── STAMPE: coda comande verso 2 stampanti di rete ──");
                int inCoda = archivio.CodaDaStampare(true).Count;
                var sw = Stopwatch.StartNew();
                spooler.Avvia();
                while (archivio.CodaDaStampare(true).Count > 0 && sw.Elapsed < TimeSpan.FromMinutes(5)) Thread.Sleep(100);
                sw.Stop();
                Riga("coda svuotata (comande stampate)", Math.Max(1, inCoda), sw.Elapsed.TotalMilliseconds);
                Thread.Sleep(500);
                Ok(inCoda >= TAVOLI * 2, $"comande in coda dopo due giri: {inCoda}");
                Ok(archivio.CodaDaStampare(true).Count == 0, $"tutte le {inCoda} comande uscite");
                Ok(cucina.Ricevute + bar.Ricevute >= inCoda, $"stampanti: {cucina.Ricevute} cucina + {bar.Ricevute} bar ricevute (attese {inCoda})");

                Console.WriteLine("\n  ── ASPORTO: 600 clienti, 160 ordini su 2 giorni ──");
                Misura("nuovo cliente in archivio", 600, () =>
                {
                    for (int i = 1; i <= 600; i++)
                        archivio.SalvaCliente(new Cliente { Nome = $"CLIENTE {i:000} ROSSI", Telefono = $"333-{i:0000000}", Via = $"Via Roma {i}", Comune = "NAPOLI" });
                });
                Ok(archivio.ContaClienti() == 600, "600 clienti salvati");
                Misura("ricerca cliente per nome (\"ross\")", 100, () => { for (int i = 0; i < 100; i++) archivio.CercaClienti("ross"); });
                Misura("ricerca cliente per telefono (\"3330000123\")", 100, () => { for (int i = 0; i < 100; i++) archivio.CercaClienti("3330000123"); });
                Ok(archivio.CercaClienti("3330000123").Count == 1, "telefono scritto con il trattino trovato");

                var cfg = imp.Sale;
                DateTime oggi = DateTime.Today, domani = oggi.AddDays(1);
                var asporto = new List<SessioneTavolo>();
                var numeri = new HashSet<int>();
                bool doppi = false;
                Misura("ordine asporto: numero + cliente + orario + 6 articoli + comanda", 160, () =>
                {
                    for (int i = 0; i < 160; i++)
                    {
                        int num = archivio.ProssimoNumeroAsporto();
                        if (!numeri.Add(num)) doppi = true;
                        var s = new SessioneTavolo(archivio, spooler, () => imp, ConfigSale.SalaAsporto, num);
                        var giorno = i < 120 ? oggi : domani;
                        var orario = giorno.AddHours(18).AddMinutes(30 + 15 * (i % 20));
                        var cli = archivio.CercaClienti($"CLIENTE {i + 1:000}").First();
                        var d = new DatiAsporto { Consegna = i % 2 == 0, Orario = orario, ClienteId = cli.Id, Completo = true };
                        d.DaCliente(cli);
                        s.ImpostaAsporto(d);
                        for (int k = 0; k < 6; k++) s.Carrello.Aggiungi(Caso(), 1, null, accorpa: true);
                        s.EsciConComanda();
                        asporto.Add(s);
                    }
                });
                Ok(!doppi, "160 numeri d'ordine tutti diversi");
                Misura("conteggio ordini per fascia (maschera orario)", 100, () => { for (int i = 0; i < 100; i++) archivio.ConteggiFasce(cfg, oggi.AddHours(12), oggi.AddHours(29)); });
                Misura("elenco ordini asporto della giornata (registro)", 100, () => { for (int i = 0; i < 100; i++) archivio.OrdiniAsporto(oggi, domani.AddDays(1)); });
                var conteggi = archivio.ConteggiFasce(cfg, oggi.AddHours(12), oggi.AddHours(29));
                Ok(conteggi.Values.Sum() == 120, $"ordini di oggi contati nelle fasce: {conteggi.Values.Sum()} (attesi 120)");

                Console.WriteLine("\n  ── INCASSI: 120 tavoli + 120 asporti di oggi + 1.800 scontrini al banco ──");
                var (rt, finto) = RegistratoreFinto.Crea();
                var vendite = new ArchivioVendite(dir);
                var servizio = new ServizioVendita(() => imp, vendite, _ => rt);
                int scontrini = 0;
                Misura("incasso tavolo: scontrino + chiusura tavolo", TAVOLI, () =>
                {
                    foreach (var s in sessioni)
                    {
                        var r = new SessioneTavolo(archivio, spooler, () => imp, 1, s.Tavolo.Numero);
                        var righe = r.Carrello.Fotografia();
                        var e = servizio.EmettiAsync(righe, Pagamento.Contanti()).GetAwaiter().GetResult();
                        if (e.Stato == StatoEsito.Riuscito) { r.ChiudiPagato(righe); scontrini++; }
                    }
                });
                int fattorini = 0;
                Misura("incasso asporto (consegne col fattorino → sospesi)", 120, () =>
                {
                    foreach (var s0 in asporto.Take(120))
                    {
                        var r = new SessioneTavolo(archivio, spooler, () => imp, ConfigSale.SalaAsporto, s0.Tavolo.Numero);
                        if (r.Tavolo.Asporto?.Consegna == true) { r.Tavolo.FattorinoId = 1 + fattorini % 3; r.Tavolo.FattorinoNome = $"FATTORINO {1 + fattorini % 3}"; fattorini++; }
                        var righe = r.Carrello.Fotografia();
                        var e = servizio.EmettiAsync(righe, Pagamento.Contanti()).GetAwaiter().GetResult();
                        if (e.Stato == StatoEsito.Riuscito) { r.ChiudiPagato(righe); scontrini++; }
                    }
                });
                Ok(archivio.SospesiAperti().Count == fattorini, $"sospesi fattorini: {archivio.SospesiAperti().Count} (attesi {fattorini})");
                Misura("vendita al banco (3 articoli, contanti)", 1800, () =>
                {
                    for (int i = 0; i < 1800; i++)
                    {
                        var c = new Carrello();
                        for (int k = 0; k < 3; k++) c.Aggiungi(Caso(), 1, null, accorpa: true);
                        var e = servizio.EmettiAsync(c.Fotografia(), Pagamento.Contanti()).GetAwaiter().GetResult();
                        if (e.Stato == StatoEsito.Riuscito) scontrini++;
                    }
                });
                Ok(scontrini == TAVOLI + 120 + 1800, $"{scontrini} scontrini registrati");
                Misura("totali del giorno (2.040 scontrini)", 20, () => { for (int i = 0; i < 20; i++) vendite.TotaliDi(DateTime.Today); });
                Misura("SALDA TUTTO i sospesi dei fattorini", 1, () => archivio.SaldaSospesi(archivio.SospesiAperti().Select(x => x.Id).ToList()));
                Ok(archivio.SospesiAperti().Count == 0, "sospesi saldati");
                Ok(!archivio.Aperti().Any(t => t.SalaId == 1 && t.Occupato), "tutti i tavoli liberati dopo l'incasso");

                // comande dell'asporto (coda già avviata): devono uscire tutte
                var sw2 = Stopwatch.StartNew();
                while (archivio.CodaDaStampare(true).Count > 0 && sw2.Elapsed < TimeSpan.FromMinutes(3)) Thread.Sleep(100);
                Ok(archivio.CodaDaStampare(true).Count == 0, "comande dell'asporto tutte uscite");
                Riga($"stampe ricevute in totale: {cucina.Ricevute} cucina + {bar.Ricevute} bar ({(cucina.Byte + bar.Byte) / 1024} KB)", 1, 0);
                long dbKb = Directory.GetFiles(dir).Sum(f => new FileInfo(f).Length) / 1024;
                Riga($"spazio occupato dagli archivi: {dbKb} KB", 1, 0);
            }
            finally
            {
                Console.WriteLine("\n  ═══ RIEPILOGO CARICO ═══");
                foreach (var r in _report) Console.WriteLine("  " + r);
                try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
