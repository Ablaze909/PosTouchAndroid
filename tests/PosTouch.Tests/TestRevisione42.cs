using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Dati;
using PosTouch.Core.Fiscale;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using PosTouch.Core.Stampa;
using PosTouch.Core.Vendita;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>Correzioni della revisione v0.42: documento in corso, numero RT, salvataggi, coda stampe, uscite, sconto.</summary>
    public static class TestRevisione42
    {
        private static RigaScontrino Art(string d, int prezzo = 500, int centro = 1, bool comandata = false, int? id = null) =>
            new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = id ?? d.Length, Descrizione = d, Quantita = 1, PrezzoCentesimi = prezzo, PrezzoOriginaleCentesimi = prezzo, RepartoFiscale = 1, CentroProduzioneId = centro, Comandata = comandata };

        public static void Esegui()
        {
            // ── segno "documento in corso": si scrive e si rilegge uguale ──
            var d = new DocumentoInCorso { Tipo = DocumentoInCorso.Scontrino, Metodo = MetodiPagamento.Misto, TotaleCent = 4500, MistoContantiCent = 2000, Riferimento = "abc", FattorinoId = 3, FattorinoNome = "MARIO", EvasoOra = false };
            var letto = DocumentoInCorso.Leggi(d.Scrivi());
            Ok(letto != null && letto.TotaleCent == 4500 && letto.MistoContantiCent == 2000 && letto.Riferimento == "abc" && letto.FattorinoId == 3 && !letto.EvasoOra, "documento in corso: scritto e riletto uguale");
            Ok(DocumentoInCorso.Leggi("") == null && DocumentoInCorso.Leggi("{rotto") == null, "documento in corso vuoto o illeggibile: nessuno");
            Ok(d.Descrizione.Contains("SCONTRINO") && d.Descrizione.Contains("45"), "descrizione per la domanda: tipo e importo");

            // ── separatore sempre con un trattino; nota di soli simboli non stampata ──
            string sep = LayoutComanda.RigaSeparatore("SECONDI DI MARE ALLA GRIGLIA", 9);
            Ok(sep.StartsWith("-") && sep.EndsWith("-") && sep.Length <= 16, $"separatore lungo nei caratteri larghi: trattini e una riga ({sep})");
            var conNota = new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = 1, Descrizione = "PIZZA", Quantita = 1, PrezzoCentesimi = 500, VariantiTesto = "*✅" };
            var dc = new DatiComanda { NomeCentro = "PIZZERIA", NomeTavolo = "TAVOLO 1", NomeSala = "SALA", Righe = new List<RigaScontrino> { conNota } };
            string comanda = System.Text.Encoding.Latin1.GetString(LayoutComanda.Comanda(dc, 1, 4, 0, false, 5));
            Ok(!comanda.Contains("***  ***"), "nota fatta solo di simboli: niente riga vuota");

            // ── numero di portata enorme: niente eccezione ──
            bool ok = true;
            try { Portate.Assegna(new List<RigaScontrino> { new RigaScontrino { Tipo = TipoRiga.Portata, Descrizione = "── SEGUE 99999999999 ──" }, Art("PIZZA") }, new List<string> { "SEGUE" }); }
            catch { ok = false; }
            Ok(ok, "separatore con numero enorme: nessun errore");

            // ── accorpamento: conta il testo che va al registratore ──
            var cfgL = new Impostazioni { DescrizioneLungaScontrino = true };
            var r1 = Art("PIZZA"); r1.DescrizioneLunga = "PIZZA PROSCIUTTO COTTO E FUNGHI CHAMPIGNON A";
            var r2 = Art("PIZZA"); r2.DescrizioneLunga = "PIZZA PROSCIUTTO COTTO E FUNGHI CHAMPIGNON B";
            Uguale(1, AccorpamentoRighe.Accorpa(new[] { r1, r2 }, r => ServizioVendita.TestoRiga(cfgL, r)).Count, "lunghe diverse solo dopo il 38° carattere: stampate uguali, una riga");
            Uguale("PIZZA PROSCIUTTO COTTO E FUNGHI", ServizioVendita.TestoRiga(new Impostazioni(), Art("PIZZA PROSCIUTTO COTTO E FUNGHI CHAMPIGNON")), "anche la breve lunga si taglia a parola");

            // ── uscita cancellata: la riga riprende l'uscita corretta dall'articolo ──
            var risolvi = Carrello.RisolviProdotto;
            try
            {
                Carrello.RisolviProdotto = id => new Prodotto { Id = id, Descrizione = "PIZZA", CentroStampa = 1 };
                var st = new ConfigStampe();
                st.Uscite.Add(new Uscita { Numero = 1, Nome = "PIZZERIA" });
                st.Normalizza();
                var righe = new List<RigaScontrino> { Art("PIZZA", centro: 6) };
                Uguale(1, UsciteRighe.Aggiorna(righe, st), "riga con uscita cancellata: corretta");
                Uguale(1, righe[0].CentroProduzioneId, "riga con uscita cancellata: presa quella dell'articolo");
                var restaCancellata = new List<RigaScontrino> { Art("DOLCE", centro: 6) };
                Carrello.RisolviProdotto = id => new Prodotto { Id = id, Descrizione = "DOLCE", CentroStampa = 6 };
                UsciteRighe.Aggiorna(restaCancellata, st);
                Ok(UsciteRighe.Cancellate(restaCancellata, st).Single().Contains("DOLCE"), "articolo non corretto: avviso con l'articolo");
            }
            finally { Carrello.RisolviProdotto = risolvi; }

            ConCartella(dir =>
            {
                // ── storico: il riferimento dice se il documento è già registrato ──
                var arch = new ArchivioVendite(dir);
                arch.Salva(new VenditaRegistrata { TotaleCentesimi = 500, Righe = new List<RigaScontrino> { Art("PIZZA") }, Riferimento = "rif-v" });
                arch.SalvaConto(new List<RigaScontrino> { Art("PIZZA") }, 1, DateTime.Now, true, "rif-c");
                Ok(arch.EsisteRiferimento("rif-v") && arch.EsisteRiferimento("rif-c"), "scontrino e conto ritrovati dal riferimento");
                Ok(!arch.EsisteRiferimento("altro") && !arch.EsisteRiferimento(""), "riferimento sconosciuto o vuoto: non registrato");
                Ok(arch.Problema() == null, "controllo archivio vendite: a posto");

                // ── riapertura con "è stato stampato? SÌ": incasso registrato una volta, senza registratore ──
                var (rt, finto) = RegistratoreFinto.Crea();
                var srv = new ServizioVendita(() => new Impostazioni { TipoCassa = TipoCassaFiscale.RT3i }, arch, _ => rt);
                var rec = srv.RegistraRecuperata(new List<RigaScontrino> { Art("BIRRA") }, Pagamento.Contanti(), "rif-rec");
                Ok(rec.Stato == StatoEsito.Riuscito && arch.EsisteRiferimento("rif-rec"), "scontrino confermato alla riapertura: registrato");
                Ok(finto.Comandi.Count == 0, "scontrino confermato alla riapertura: nessun comando al registratore");
                var e = srv.EmettiAsync(new List<RigaScontrino> { Art("ACQUA") }, Pagamento.Carta(), 0, "rif-emesso").GetAwaiter().GetResult();
                Ok(e.Stato == StatoEsito.Riuscito && arch.EsisteRiferimento("rif-emesso"), "scontrino dal tavolo: registrato col suo riferimento");
                var srvC = new PosTouch.Core.Conti.ServizioConto(() => new Impostazioni(), arch);
                var c = srvC.RegistraRecuperato(new List<RigaScontrino> { Art("PIZZA") }, "rif-conto");
                Ok(c.Stato == PosTouch.Core.Conti.StatoConto.Stampato && arch.EsisteRiferimento("rif-conto"), "conto confermato alla riapertura: salvato");
            });

            ConCartella(dir =>
            {
                // ── numero dello scontrino sul registratore (3i finto) ──
                ImpostazioniFiscali.Correnti = new ImpostazioniFiscali { TimeoutConnessioneRT_ms = 2000, TimeoutRispostaRT_ms = 1500 };
                using var f = new Finto3i();
                ServizioVendita Srv() => new ServizioVendita(() => new Impostazioni { TipoCassa = TipoCassaFiscale.RT3i, IP_RT = "127.0.0.1", Porta_RT = f.Porta },
                                                              new ArchivioVendite(dir), _ => new RT3iConnector("127.0.0.1", f.Porta));
                var a = Srv();
                var e1 = a.EmettiAsync(new List<RigaScontrino> { Art("CAFFE", 120) }, Pagamento.Contanti()).GetAwaiter().GetResult();
                Ok(e1.Stato == StatoEsito.Riuscito && f.Comandi.Any(x => x.EndsWith("84F")), "a fine scontrino si legge il numero sul registratore");
                // la rete cade subito dopo la chiusura: dubbio, ma il registratore segna uno scontrino in più
                f.Guasto = Guasto3i.ReteCadeDopoChiusura;
                var e2 = a.EmettiAsync(new List<RigaScontrino> { Art("CAFFE", 120) }, Pagamento.Contanti()).GetAwaiter().GetResult();
                f.Guasto = Guasto3i.Nessuno;
                string unoInPiu = a.ConfrontaProgressivoAsync().GetAwaiter().GetResult();
                Ok(e2.Stato == StatoEsito.Incerto && unoInPiu != null && unoInPiu.Contains("IN PIÙ"), $"dubbio con scontrino uscito: 'uno in più' ({unoInPiu})");
                // carta finita in chiusura: lo scontrino non si è chiuso
                f.Guasto = Guasto3i.CartaFinitaInChiusura;
                a.EmettiAsync(new List<RigaScontrino> { Art("CAFFE", 120) }, Pagamento.Contanti()).GetAwaiter().GetResult();
                f.Guasto = Guasto3i.Nessuno;
                string nonUscito = a.ConfrontaProgressivoAsync().GetAwaiter().GetResult();
                Ok(nonUscito == null || nonUscito.Contains("NON") || nonUscito.Contains("APERTO"), $"dubbio con scontrino non chiuso: mai 'uscito' ({nonUscito})");
            });

            ConArchivio((a, dir) =>
            {
                // ── segno sul tavolo, e UNISCI bloccata con un documento uscito o in corso ──
                var t5 = a.ApriTavolo(1, 5);
                a.Salva(t5, new List<RigaScontrino> { Art("PIZZA") });
                a.SegnaDocumentoInCorso(t5.Id, d);
                Ok(a.LeggiDocumentoInCorso(t5.Id)?.Riferimento == "abc", "segno documento in corso letto dal tavolo");
                a.Salva(t5, new List<RigaScontrino> { Art("PIZZA"), Art("BIRRA") });
                Ok(a.LeggiDocumentoInCorso(t5.Id) != null, "il salvataggio delle righe non toglie il segno");
                var t6 = a.ApriTavolo(1, 6);
                a.Salva(t6, new List<RigaScontrino> { Art("ACQUA") });
                bool bloccata = false;
                try { a.UnisciTavoli(t6.Id, new[] { t5.Id }); } catch (InvalidOperationException) { bloccata = true; }
                Ok(bloccata && a.Righe(t5.Id).Count == 2, "UNISCI di un tavolo con documento in corso: bloccata, niente spostato");
                a.TogliDocumentoInCorso(t5.Id);
                Ok(a.LeggiDocumentoInCorso(t5.Id) == null, "segno tolto");
                a.SegnaDocumentoEmesso(t6.Id);
                bloccata = false;
                try { a.UnisciTavoli(t6.Id, new[] { t5.Id }); } catch (InvalidOperationException) { bloccata = true; }
                Ok(bloccata, "UNISCI su un tavolo con documento già uscito: bloccata");
                Ok(a.Problema() == null, "controllo archivio tavoli: a posto");

                // ── UNISCI non riuscita: lo sconto in percentuale torna com'era ──
                var imp = new Impostazioni();
                var s6 = new SessioneTavolo(a, new SpoolerComande(a), () => imp, 1, 6);
                s6.Carrello.ScontoPercentuale(10);
                int? pcPrima = s6.Carrello.Sconto?.ScontoPercentualeCent;
                bool errore = false;
                try { s6.Unisci(new[] { t5.Id }); } catch (InvalidOperationException) { errore = true; }
                Ok(errore && pcPrima != null && s6.Carrello.Sconto?.ScontoPercentualeCent == pcPrima, "unione bloccata: sconto ancora in percentuale");

                // ── comanda "in invio" quando l'app muore: al riavvio esce come RISTAMPA; coda vecchia tolta ──
                a.AccodaStampe(new[] { new JobStampa { Tipo = TipoJob.Comanda, Descrizione = "COMANDA T1", Stampante = "PIZZERIA", IP = "192.0.2.1", Porta = 9100, Dati = new byte[] { 1 }, SalaId = 1, NumeroTavolo = 1 } });
                var job = a.CodaDaStampare(true).Single();
                a.SegnaInInvio(job.Id);
                a.AccodaStampe(new[] { new JobStampa { Tipo = TipoJob.Comanda, Descrizione = "COMANDA VECCHIA", Stampante = "PIZZERIA", IP = "192.0.2.1", Porta = 9100, Dati = new byte[] { 1 }, SalaId = 1, NumeroTavolo = 2 } });
                long vecchia = a.CodaDaStampare(true).Single(j => j.Descrizione == "COMANDA VECCHIA").Id;
                using (var cn = new SqliteConnection($"Data Source={Path.Combine(dir, "tavoli.db")}"))
                {
                    cn.Open();
                    using var cmd = cn.CreateCommand();
                    cmd.CommandText = "UPDATE CodaStampa SET DataCreazione = datetime('now','localtime','-5 days') WHERE Id = $id";
                    cmd.Parameters.AddWithValue("$id", vecchia);
                    cmd.ExecuteNonQuery();
                }
                var riaperto = new ArchivioTavoli(dir);   // = riavvio dell'app
                var coda = riaperto.CodaDaStampare(true);
                Ok(coda.Single(j => j.Id == job.Id).Ristampa, "comanda in invio alla chiusura: al riavvio esce come RISTAMPA");
                Ok(coda.All(j => j.Id != vecchia), "stampa di più di 3 giorni fa: tolta dalla coda");
                riaperto.EsitoJob(job.Id, false, "spenta", false);
                var dopo = new ArchivioTavoli(dir).CodaDaStampare(true).Single(j => j.Id == job.Id);
                Ok(dopo.Ristampa, "tentativo fallito: resta RISTAMPA e il segno 'in invio' si toglie");
            });

            ConArchivio((a, dir) =>
            {
                // ── sessione chiusa: un'uscita arrivata dopo non manda comande ──
                var imp = new Impostazioni();
                imp.Sale.AbilitaComande = true;
                imp.Stampe = new ConfigStampe();
                imp.Stampe.Uscite.Add(new Uscita { Numero = 1, Nome = "PIZZERIA" });
                imp.Stampe.Base.Uscite[1] = new ParametriStampa { IP = "192.0.2.1" };
                imp.Stampe.Normalizza();
                var s = new SessioneTavolo(a, new SpoolerComande(a), () => imp, 1, 3);
                s.Carrello.Carica(new List<RigaScontrino> { Art("PIZZA") });
                s.EsciSenzaInvio();
                foreach (var j in a.CodaDaStampare(true)) a.EliminaJob(j.Id);
                s.EsciConComanda();
                Uguale(0, a.CodaDaStampare(true).Count, "uscita da una sessione già chiusa: nessuna comanda");

                // ── un ritiro non ha fattorino (anche se l'affido è solo nell'archivio) ──
                var o = new SessioneTavolo(a, new SpoolerComande(a), () => imp, ConfigSale.SalaAsporto, 1);
                o.ImpostaAsporto(new DatiAsporto { Consegna = true, Orario = DateTime.Today.AddHours(20), Nome = "ROSSI", Completo = true });
                o.Carrello.Carica(new List<RigaScontrino> { Art("PIZZA") });
                o.SalvaBozza();
                a.AffidaOrdine(o.Tavolo.Id, 7, "MARIO");
                o.ImpostaAsporto(new DatiAsporto { Consegna = false, Orario = DateTime.Today.AddHours(20), Nome = "ROSSI", Completo = true });
                o.SalvaBozza();
                Ok(a.Aperti().Single(t => t.Id == o.Tavolo.Id).Asporto?.AffidatoId == 0, "diventato ritiro: affido tolto anche dall'archivio");
            });
        }

        private static void ConCartella(Action<string> prova)
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_t42_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { prova(dir); }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void ConArchivio(Action<ArchivioTavoli, string> prova) => ConCartella(dir => prova(new ArchivioTavoli(dir), dir));
    }
}
