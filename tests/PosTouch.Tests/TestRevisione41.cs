using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using PosTouch.Core.Stampa;
using PosTouch.Core.Vendita;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>Correzioni della revisione v0.41: stampe, SPOSTA CONTO, asporto, descrizioni.</summary>
    public static class TestRevisione41
    {
        public static void Esegui()
        {
            // ── stato stampante: chi ha risposto una volta si richiede sempre; chi non risponde mai, ogni minuto ──
            var m = new MemoriaStatoStampanti();
            var t0 = new DateTime(2026, 12, 2, 20, 0, 0);
            Ok(m.DaChiedere("A", t0), "stampante nuova: si chiede lo stato");
            m.Esito("A", true, t0);
            m.Esito("A", false, t0); m.Esito("A", false, t0); m.Esito("A", false, t0);
            Ok(m.DaChiedere("A", t0), "ha risposto almeno una volta: si chiede sempre, anche dopo risposte mancate (Wi-Fi lento)");
            Ok(!m.Esito("B", false, t0), "prima mancata risposta: niente log");
            Ok(m.Esito("B", false, t0), "seconda mancata risposta di una che non ha mai risposto: log una volta");
            Ok(!m.DaChiedere("B", t0.AddSeconds(30)), "mai risposto: non si richiede prima di un minuto");
            Ok(m.DaChiedere("B", t0.AddMinutes(1)), "dopo un minuto si richiede");
            m.Esito("B", true, t0.AddMinutes(1));
            m.Esito("B", false, t0.AddMinutes(2)); m.Esito("B", false, t0.AddMinutes(2));
            Ok(m.DaChiedere("B", t0.AddMinutes(2)), "ha risposto al nuovo tentativo: da lì si chiede sempre");

            // ── cause in poche parole: la taglierina non è il coperchio ──
            Uguale("Taglierina bloccata: apri, togli la carta inceppata", ErroriStampa.Breve("Taglierina bloccata: apri il coperchio, togli la carta inceppata e richiudi."), "taglierina (il testo cita il coperchio)");
            Uguale("Testina calda: attendi qualche minuto", ErroriStampa.Breve("Testina troppo calda: attendi qualche minuto, ripartirà da sola."), "testina");
            Uguale("Coperchio aperto: chiudilo", ErroriStampa.Breve("Coperchio della stampante aperto: chiudilo."), "coperchio");
            Uguale("Carta finita: cambia il rotolo", ErroriStampa.Breve("Carta finita: cambia il rotolo."), "carta");

            // ── righe di stampa: si contano come escono ──
            Ok(LayoutComanda.ACapo("PIZZA € 5", 48, 48)[0] == "PIZZA euro 5", "a capo sul testo come esce (€ → euro)");
            string sep = LayoutComanda.RigaSeparatore("SECONDI DI MARE", 9);
            Ok(sep.Length <= 16, $"separatore in stile 3x3 sta su una riga ({sep.Length} colonne)");
            Uguale("---------SEGUE---------", LayoutComanda.RigaSeparatore("SEGUE", 4), "SEGUE resta con 9 trattini");
            string prova = System.Text.Encoding.Latin1.GetString(LayoutComanda.ProvaStili(8, 5, 4));
            Ok(!prova.Contains("2?2") && prova.Contains("2x2"), "TEST STILI: niente '?' al posto di ×");

            // ── conto: descrizione lunga a capo, non tagliata ──
            var righe = new List<RigaScontrino> { new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = 1, Descrizione = "PIZZA PROSCIUTTO COTTO E FUNGHI CHAMPIGNON FRESCHI", Quantita = 1, PrezzoCentesimi = 900 } };
            string conto = System.Text.Encoding.Latin1.GetString(LayoutConto.Crea(righe, 1, "PIZZERIA", "", "", true, t0, piede: new List<string> { new string('A', 47) + "€" }));
            Ok(conto.Contains("FRESCHI") && !conto.Contains("..."), "conto: descrizione lunga a capo a parola intera");
            // righe dell'articolo contate dalla quantità ("1x "): prima ci sono i comandi di allineamento della stampante
            Ok(conto.Split('\n').Where(r => r.Contains("PIZZA") || r.Contains("FRESCHI"))
                    .All(r => (r.Contains("1x ") ? r.Substring(r.IndexOf("1x ")) : r).Length <= 48), "conto: le righe dell'articolo stanno nella carta");
            Ok(!conto.Contains(new string('A', 47) + "euro"), "messaggio di cortesia con € tagliato alla riga");

            // ── scontrino: taglio a parola intera ──
            Uguale("PIZZA PROSCIUTTO COTTO E FUNGHI", ServizioVendita.TagliaAParola("PIZZA PROSCIUTTO COTTO E FUNGHI CHAMPIGNON", 38), "scontrino: tagliato all'ultima parola intera");
            Uguale("MARGHERITA", ServizioVendita.TagliaAParola("MARGHERITA", 38), "corta: uguale");

            // ── accorpamento fiscale: stessa breve, lunghe diverse = righe diverse ──
            var acc = AccorpamentoRighe.Accorpa(new[]
            {
                new RigaScontrino { Tipo = TipoRiga.Prodotto, Descrizione = "PIZZA", DescrizioneLunga = "PIZZA ROSSA", Quantita = 1, PrezzoCentesimi = 500, RepartoFiscale = 1 },
                new RigaScontrino { Tipo = TipoRiga.Prodotto, Descrizione = "PIZZA", DescrizioneLunga = "PIZZA BIANCA", Quantita = 1, PrezzoCentesimi = 500, RepartoFiscale = 1 },
            }, r => r.DescrizioneLunga);
            Uguale(2, acc.Count, "con la lunga sullo scontrino: lunghe diverse non si accorpano");

            ConArchivio(a =>
            {
                // ── avviso: un solo tentativo fallito non ferma la stampante per le comande nuove ──
                JobStampa J(string d) => new JobStampa { Tipo = TipoJob.Comanda, Descrizione = $"COMANDA Sala 1 — {d}", Stampante = "PIZZERIA", IP = "192.0.2.1", Porta = 9100, Dati = new byte[] { 1 }, SalaId = 1, NumeroTavolo = 1 };
                a.AccodaStampe(new[] { J("TAVOLO 1") });
                var prima = a.CodaDaStampare(true).Single();
                a.EsitoJob(prima.Id, false, "Stampante non risponde", false);   // primo tentativo fallito, non ancora in errore
                var avvisi = new List<JobStampa>();
                var sp = new SpoolerComande(a);
                sp.Pausa();   // nessun invio vero: si guarda solo l'avviso
                sp.StampaInErrore += j => { lock (avvisi) avvisi.Add(j); };
                a.AccodaStampe(new[] { J("TAVOLO 2") });
                var metodo = typeof(SpoolerComande).GetMethod("AvvisaNuoveSuFerme", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                metodo.Invoke(sp, new object[] { a.CodaDaStampare(true) });
                lock (avvisi) Uguale(0, avvisi.Count, "un tentativo fallito (colpo perso sul Wi-Fi): nessun avviso falso");
                a.EsitoJob(prima.Id, false, "Stampante non risponde", true);
                metodo.Invoke(sp, new object[] { a.CodaDaStampare(true) });
                lock (avvisi) Uguale(1, avvisi.Count, "in errore dopo 2 tentativi: la comanda nuova viene avvisata");

                // ── DEVIA: la RISTAMPA resta (decisione v0.42) ──
                a.EsitoJob(prima.Id, false, "interrotta", true, inviataInParte: true);
                Ok(a.CodaDaStampare(true).Single(j => j.Id == prima.Id).Ristampa, "interrotta a metà: RISTAMPA");
                a.DeviaJob(prima.Id, "BAR", "192.0.2.9", 9100);
                Ok(a.CodaDaStampare(true).Single(j => j.Id == prima.Id).Ristampa, "deviata sulla stampante di riserva: resta RISTAMPA (stesso reparto, metà comanda già uscita)");
            });

            ConArchivio(a =>
            {
                // ── SPOSTA CONTO su tavolo libero: niente scambio, nome e preconto via ──
                var c = a.ApriTavolo(ConfigSale.SalaConti, 3, "ROSSI");
                c.Preconto = true;
                a.Salva(c, new List<RigaScontrino> { Articolo("BIRRA", 1) });
                a.SpostaTavolo(c.Id, 1, 12, soloSeLibero: true);
                var spostato = a.Aperti().Single(x => x.Id == c.Id);
                Ok(spostato.SalaId == 1 && spostato.Numero == 12 && spostato.NomeCliente == "" && !spostato.Preconto, "conto → tavolo libero: nome cliente e preconto tolti");
                var c2 = a.ApriTavolo(ConfigSale.SalaConti, 4, "BIANCHI");
                a.Salva(c2, new List<RigaScontrino> { Articolo("ACQUA", 1) });
                bool errore = false;
                try { a.SpostaTavolo(c2.Id, 1, 12, soloSeLibero: true); } catch (InvalidOperationException) { errore = true; }
                Ok(errore && a.Aperti().Single(x => x.Id == c2.Id).SalaId == ConfigSale.SalaConti, "tavolo occupato nel frattempo: errore, mai scambio");

                // ── UNISCI di un conto: in cucina "CONTO" / nome del cliente, non "TAVOLO" ──
                var imp = ImpConStampante();
                var c5 = a.ApriTavolo(ConfigSale.SalaConti, 5, "");
                a.Salva(c5, new List<RigaScontrino> { Articolo("PIZZA", 1, comandata: true) });
                var s12 = new SessioneTavolo(a, new SpoolerComande(a), () => imp, 1, 12);
                foreach (var j in a.CodaDaStampare(true)) a.EliminaJob(j.Id);
                s12.Unisci(new[] { c5.Id });
                string foglio = string.Join("|", a.CodaDaStampare(true).Select(j => System.Text.Encoding.Latin1.GetString(j.Dati)));
                Ok(foglio.Contains("CONTO 5") && !foglio.Contains("TAVOLO 5"), "unione di un conto: il foglio dice CONTO 5");
            });

            ConArchivio(a =>
            {
                // ── uscita cancellata: la comanda non risulta inviata e si avvisa ──
                var imp = ImpConStampante();
                var s = new SessioneTavolo(a, new SpoolerComande(a), () => imp, 1, 7);
                s.Carrello.Carica(new List<RigaScontrino> { Articolo("PIZZA", 1, centro: 1), Articolo("DOLCE", 1, centro: 6) });
                var esito = s.EsciConComanda();
                Ok(esito.Avvisi.Any(x => x.Contains("non esiste più") && x.Contains("DOLCE")), "uscita inesistente: avviso con l'articolo");
                var dopo = a.Righe(s.Tavolo.Id);
                Ok(dopo.Single(r => r.Descrizione == "PIZZA").Comandata && !dopo.Single(r => r.Descrizione == "DOLCE").Comandata, "solo l'articolo con l'uscita valida risulta inviato");
                imp.Stampe.Base.Uscite[1].IP = "";   // "nessuna stampante" scelta: nessun avviso
                var s2 = new SessioneTavolo(a, new SpoolerComande(a), () => imp, 1, 8);
                s2.Carrello.Carica(new List<RigaScontrino> { Articolo("PIZZA", 1, centro: 1) });
                Uguale(0, s2.EsciConComanda().Avvisi.Count, "uscita senza stampante per scelta: nessun avviso");
                var vuote = new Impostazioni();
                vuote.Sale.AbilitaComande = true;
                vuote.Stampe = new ConfigStampe();
                var s3 = new SessioneTavolo(a, new SpoolerComande(a), () => vuote, 1, 9);
                s3.Carrello.Carica(new List<RigaScontrino> { Articolo("DOLCE", 1, centro: 6) });
                Uguale(0, s3.EsciConComanda().Avvisi.Count, "nessuna uscita creata (stampe non impostate): nessun avviso");
            });

            ConArchivio(a =>
            {
                // ── asporto: ↩ NON CONSEGNATA toglie il fattorino; l'aggiunta porta orario e indirizzo sull'ordine ──
                var imp = new Impostazioni();
                var s = new SessioneTavolo(a, new SpoolerComande(a), () => imp, ConfigSale.SalaAsporto, 1);
                s.ImpostaAsporto(new DatiAsporto { Consegna = true, Orario = DateTime.Today.AddHours(20), Nome = "ROSSI", Indirizzo = "VIA ROMA 1", Completo = true });
                s.Carrello.Carica(new List<RigaScontrino> { Articolo("PIZZA", 1) });
                s.ChiudiPagato();
                long id = s.Tavolo.Id;
                a.AffidaPagatoEUscito(id, 7, "MARIO");
                var o = a.OrdineRegistro(id);
                Ok(o.Evaso && o.FattorinoId == 7, "AFFIDA già pagata: affidata e uscita insieme");
                a.SegnaEvaso(id, false);
                o = a.OrdineRegistro(id);
                Ok(!o.Evaso && o.FattorinoId == 0 && o.Fattorino == "", "↩ NON CONSEGNATA: torna da fare e senza fattorino");

                var ag = new SessioneTavolo(a, new SpoolerComande(a), () => imp, ConfigSale.SalaAsporto, 1);
                ag.ImpostaAsporto(new DatiAsporto { Consegna = true, Orario = DateTime.Today.AddHours(21), Nome = "ROSSI", Indirizzo = "VIA NAPOLI 5", Completo = true, AggiuntaDi = id });
                ag.Carrello.Carica(new List<RigaScontrino> { Articolo("COCA", 1) });
                ag.ChiudiPagato();
                o = a.OrdineRegistro(id);
                Ok(o.Indirizzo == "VIA NAPOLI 5" && o.Orario.Hour == 21, "aggiunta pagata: indirizzo e orario nuovi sull'ordine");
                Ok(o.TotaleCent == 1000, "aggiunta pagata: totale sommato");
            });
        }

        private static RigaScontrino Articolo(string d, int qta, bool comandata = false, int centro = 1) =>
            new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = d.Length, Descrizione = d, Quantita = qta, PrezzoCentesimi = 500, CentroProduzioneId = centro, Comandata = comandata };

        private static Impostazioni ImpConStampante()
        {
            var imp = new Impostazioni();
            imp.Sale.AbilitaComande = true;
            imp.Stampe = new ConfigStampe();
            imp.Stampe.Uscite.Add(new Uscita { Numero = 1, Nome = "PIZZERIA" });
            imp.Stampe.Base.Uscite[1] = new ParametriStampa { IP = "192.0.2.1" };
            imp.Stampe.Normalizza();
            return imp;
        }

        private static void ConArchivio(Action<ArchivioTavoli> prova)
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { prova(new ArchivioTavoli(dir)); }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
