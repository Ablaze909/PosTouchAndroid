using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using PosTouch.Core.Stampa;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>Asporto: fasce orarie, campi obbligatori, comanda con il cliente; con SQLite numeri, registro e clienti.</summary>
    public static class TestAsporto
    {
        private static ConfigSale Cfg(int intervallo = 15, int max = 0) => new ConfigSale
        {
            Asporto = new ConfigAsporto { Abilita = true, OrarioBase = "18:30", IntervalloMinuti = intervallo, MaxOrdiniFascia = max },
            FineGiornata = "05:00"
        };

        public static void Esegui()
        {
            var cfg = Cfg(15, 3);
            var giorno = new DateTime(2026, 11, 28);
            var adesso = new DateTime(2026, 11, 28, 19, 52, 0);
            var conteggi = new Dictionary<DateTime, int> { [giorno.AddHours(20)] = 3, [giorno.AddHours(20).AddMinutes(15)] = 2 };
            var f = FasceAsporto.Genera(cfg, giorno, conteggi, adesso);
            Uguale(giorno.AddHours(18).AddMinutes(30), f.First().Inizio, "prima fascia = orario base");
            Uguale(giorno.AddDays(1).AddHours(4).AddMinutes(45), f.Last().Inizio, "ultima fascia prima della fine giornata (05:00)");
            Ok(f.Single(x => x.Inizio.Hour == 19 && x.Inizio.Minute == 45).Passata, "19:45 alle 19:52: già iniziata");
            Ok(f.Single(x => x.Inizio.Hour == 20 && x.Inizio.Minute == 0).Piena, "20:00 con 3/3: piena");
            Ok(f.Single(x => x.Inizio.Hour == 20 && x.Inizio.Minute == 15).QuasiPiena, "20:15 con 2/3: quasi piena");
            Uguale(giorno.AddHours(20).AddMinutes(15), FasceAsporto.Proposta(f, adesso).Inizio, "proposta: prima non passata e non piena (20:00 piena → 20:15)");

            Uguale(giorno.AddHours(20).AddMinutes(15), FasceAsporto.InizioFascia(cfg, giorno.AddHours(20).AddMinutes(22)), "20:22 sta nella fascia delle 20:15");
            Uguale(giorno.AddDays(1).AddMinutes(30), FasceAsporto.InizioFascia(Cfg(60), giorno.AddDays(1).AddMinutes(45)), "dopo mezzanotte con fasce da 60: 00:45 → 00:30");
            Uguale(giorno, FasceAsporto.Giornata(cfg, giorno.AddDays(1).AddHours(2)), "le 02:00 sono ancora la serata prima");

            // campi obbligatori
            var a = new ConfigAsporto();
            Ok(a.Obbligatorio(ConfigAsporto.CampoVia, true) && !a.Obbligatorio(ConfigAsporto.CampoVia, false), "indirizzo obbligatorio solo per la consegna");
            Ok(a.Obbligatorio(ConfigAsporto.CampoTelefono, true) && !a.Obbligatorio(ConfigAsporto.CampoTelefono, false), "telefono obbligatorio solo per la consegna");
            a.Campi[ConfigAsporto.CampoNote] = (int)ModoCampo.Obbligatorio;
            Ok(a.Obbligatorio(ConfigAsporto.CampoNote, false), "un campo non di indirizzo obbligatorio vale anche per il ritiro");
            var copia = cfg.Copia();
            copia.Asporto.MaxOrdiniFascia = 9;
            Uguale(3, cfg.Asporto.MaxOrdiniFascia, "la copia delle impostazioni non tocca l'originale");

            // comanda con il cliente
            var d = new DatiComanda
            {
                NomeCentro = "PIZZERIA", NomeTavolo = "CONSEGNA N° 13", NomeSala = "ASPORTO", Operatore = "",
                Quando = giorno.AddHours(19).AddMinutes(52),
                Asporto = new DatiAsporto { Consegna = true, Orario = giorno.AddHours(20).AddMinutes(15), Nome = "Esposito Mario", Indirizzo = "Via Roma 12", Telefono = "333 1234567", NotaOrdine = "pizze tagliate" },
                Righe = new List<RigaScontrino> { new RigaScontrino { Tipo = TipoRiga.Prodotto, Descrizione = "MARGHERITA", Quantita = 2, PrezzoCentesimi = 600, CentroProduzioneId = 1 } }
            };
            string testo = System.Text.Encoding.Latin1.GetString(LayoutComanda.Comanda(d, 8, 4, 0, true));

            // gusti e varianti allineati sotto il nome (articolo 2×2: "1  " = 6 colonne; variante larghezza 1 = 6 spazi)
            var dg = new DatiComanda { NomeCentro = "PIZZERIA", NomeTavolo = "TAVOLO 5", NomeSala = "SALA", Quando = giorno.AddHours(20),
                Righe = new List<RigaScontrino> { new RigaScontrino { Tipo = TipoRiga.Prodotto, Descrizione = "PIZZA 2 GUSTI", Quantita = 1, CentroProduzioneId = 1, VariantiTesto = "½ DIAVOLA|+ BUFALA" } } };
            string tg = System.Text.Encoding.Latin1.GetString(LayoutComanda.Comanda(dg, 8, 4, 0, false, 5));
            Ok(tg.Contains("1  PIZZA 2 GUSTI") && tg.Contains("      + BUFALA") && !tg.Contains("       + BUFALA"), "varianti rientrate sotto il nome dell'articolo");
            // uscita con descrizione lunga (stile 6, 45 caratteri per riga) e gusti in uno stile diverso dalle varianti
            var dlu = new DatiComanda { NomeCentro = "PIZZERIA", NomeTavolo = "TAVOLO 5", NomeSala = "SALA", Quando = giorno.AddHours(20), DescrizioneLunga = true, StileLunga = 6, StileGusto = 3,
                Righe = new List<RigaScontrino> { new RigaScontrino { Tipo = TipoRiga.Prodotto, Descrizione = "PROSC. FUNGHI", DescrizioneLunga = "PIZZA PROSCIUTTO COTTO E FUNGHI", Quantita = 1, CentroProduzioneId = 1, VariantiTesto = "½ DIAVOLA|+ BUFALA" } } };
            string tdl = System.Text.Encoding.Latin1.GetString(LayoutComanda.Comanda(dlu, 8, 4, 0, false, 5));
            Ok(tdl.Contains("1  PIZZA PROSCIUTTO COTTO E FUNGHI") && !tdl.Contains("PROSC. FUNGHI"), "uscita con descrizione lunga: stampa la lunga su una riga");
            var conto = PosTouch.Core.Stampa.LayoutConto.ConDescrizioneLunga(dlu.Righe);
            Ok(conto[0].Descrizione == "PIZZA PROSCIUTTO COTTO E FUNGHI" && dlu.Righe[0].Descrizione == "PROSC. FUNGHI", "conto con la lunga senza toccare le righe originali");
            var imp0 = new PosTouch.Core.Configurazione.Impostazioni();
            string tc = System.Text.Encoding.Latin1.GetString(PosTouch.Core.Stampa.LayoutConto.Crea(dlu.Righe, 1, "PIZZERIA", "", "", true, giorno, piede: imp0.PiedeConto()));
            Ok(tc.Contains("SI PREGA DI RITIRARE") && tc.Contains("LO SCONTRINO FISCALE ALLA CASSA") && tc.IndexOf("SI PREGA") > tc.LastIndexOf("/"),
               "messaggio di cortesia di base in fondo al conto");
            var sep = LayoutComanda.ProvaStili(8, 5, 4);
            Ok(sep.Length > 200, "test stili: si costruisce");
            var lunga = new DatiComanda { NomeCentro = "PIZZERIA", NomeTavolo = "TAVOLO 5", NomeSala = "SALA", Quando = giorno.AddHours(20),
                Righe = new List<RigaScontrino> { new RigaScontrino { Tipo = TipoRiga.Prodotto, Descrizione = "PROSCIUTTO E FUNGHI PICCANTE", Quantita = 1, CentroProduzioneId = 1 } } };
            string tl = System.Text.Encoding.Latin1.GetString(LayoutComanda.Comanda(lunga, 8, 4, 0, false, 5));
            Ok(tl.Contains("1  PROSCIUTTO E FUNGHI\n") && tl.Contains("\n   PICCANTE\n"), "nome lungo: a capo a parola intera, seconda riga sotto il nome");
            Uguale("PROSCIUTTOCOTTO|ALFORNO", string.Join("|", LayoutComanda.ACapo("PROSCIUTTOCOTTOALFORNO", 15, 15)), "parola più lunga della riga: spezzata");
            Ok(LayoutComanda.RigaSeparatore("SEGUE 2", 4).Length * 2 <= 48 && LayoutComanda.RigaSeparatore("SEGUE", 4) == "---------SEGUE---------",
               "SEGUE 2 sta su una riga (niente trattino a capo), SEGUE resta con 9 trattini");
            Ok(testo.Contains("ORE 20:15") && testo.Contains("ESPOSITO MARIO") && testo.Contains("Via Roma 12") && testo.Contains("Tel. 333 1234567") && testo.Contains("pizze tagliate"),
               "comanda: orario, cliente, indirizzo, telefono e nota");
            d.Asporto.Orario = giorno.AddDays(1).AddHours(20);
            testo = System.Text.Encoding.Latin1.GetString(LayoutComanda.Comanda(d, 8, 4, 0, true));
            Ok(testo.Contains("29/11 ORE 20:00"), "ordine per domani: data accanto all'ora");

            // variazioni e ordine completo
            var prima = new DatiAsporto { Orario = giorno.AddHours(20), Nome = "ROSSI", Indirizzo = "Via A 1", Completo = true };
            var dopo = prima.Copia(); dopo.Orario = giorno.AddHours(20).AddMinutes(30);
            var diff = SessioneTavolo.Differenze(prima, dopo);
            Ok(diff.Count == 1 && diff[0] == "ORE 20:00 -> 20:30", "variazione: orario cambiato");
            dopo.Indirizzo = "Via B 2";
            Ok(SessioneTavolo.Differenze(prima, dopo).Contains("NUOVO INDIRIZZO"), "variazione: indirizzo cambiato");
            Uguale(0, SessioneTavolo.Differenze(prima, prima.Copia()).Count, "nessuna differenza: nessuna variazione");
            d.Variazioni = diff;
            testo = System.Text.Encoding.Latin1.GetString(LayoutComanda.Variazione(d, 8, true));
            Ok(testo.Contains("VARIAZIONE") && testo.Contains("ORE 20:00 -> 20:30") && testo.Contains("MARGHERITA"), "stampa della variazione con l'ordine");
            d.Variazioni = null;
            d.Precedenti = new List<RigaScontrino> { new RigaScontrino { Tipo = TipoRiga.Prodotto, Descrizione = "DIAVOLA", Quantita = 1, PrezzoCentesimi = 700, CentroProduzioneId = 1 } };
            testo = System.Text.Encoding.Latin1.GetString(LayoutComanda.Comanda(d, 8, 4, 0, true));
            Ok(testo.Contains("ORDINE COMPLETO") && testo.IndexOf("DIAVOLA") < testo.IndexOf("AGGIUNTI") && testo.IndexOf("AGGIUNTI") < testo.IndexOf("MARGHERITA") && testo.Contains("Pezzi: 3"),
               "ordine completo: prima il già mandato, poi le aggiunte, pezzi totali");

            // foglio consegna con barcode
            var foglio = LayoutConsegna.Crea("PIZZERIA", 13, new DatiAsporto { Consegna = true, Orario = giorno.AddHours(20), Nome = "Rossi", Indirizzo = "Via Roma 1", Telefono = "333" },
                                             d.Righe, "MARIO", 42, giorno.AddHours(19));
            string fg = System.Text.Encoding.Latin1.GetString(foglio);
            Ok(fg.Contains("CONSEGNA N. 13") && fg.Contains("ROSSI") && fg.Contains("Via Roma 1") && fg.Contains("Fattorino: MARIO") && fg.Contains("{BA42"),
               "foglio consegna: numero, cliente, indirizzo, fattorino e barcode A42");
            Uguale(42L, SospesoFattorino.IdDaCodice("a42"), "codice letto: id dell'ordine");
            Uguale(0L, SospesoFattorino.IdDaCodice("42"), "un numero da solo non è un codice consegna");
        }

        /// <summary>Con SQLite vero: numeri che saltano gli aperti, registro che resta dopo il pagamento, ricerca clienti.</summary>
        public static void EseguiDb()
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_asporto_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var a = new ArchivioTavoli(dir);
                int n1 = a.ProssimoNumeroAsporto();
                var t = a.ApriTavolo(ConfigSale.SalaAsporto, n1);
                Ok(t.Asporto != null, "il tavolo dell'asporto legge i dati asporto");
                var ora = DateTime.Today.AddHours(20);
                t.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "ROSSI", Indirizzo = "Via Napoli 4", Telefono = "081 1", Completo = true };
                a.SalvaAsporto(t);
                var riga = new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = 1, Descrizione = "PIZZA", Quantita = 1, PrezzoCentesimi = 700, CentroProduzioneId = 1 };
                a.Salva(t, new List<RigaScontrino> { riga });
                var letto = a.Aperti().Single(x => x.Id == t.Id);
                Ok(letto.Asporto.Consegna && letto.Asporto.Orario == ora && letto.Asporto.Indirizzo == "Via Napoli 4" && letto.NomeCliente == "ROSSI", "dati asporto riletti dal tavolo");

                // il numeratore è stato riportato indietro (es. chiusura fiscale): non deve ridare un numero ancora aperto
                a.AzzeraEliminacode();
                int n2 = a.ProssimoNumeroAsporto();
                Ok(n2 != n1, "dopo l'azzeramento salta il numero ancora aperto");

                var cfg = Cfg();
                var conteggi = a.ConteggiFasce(cfg, ora.AddHours(-3), ora.AddHours(3));
                Uguale(1, conteggi.TryGetValue(ora, out var c1) ? c1 : 0, "l'ordine conta nella sua fascia");
                Uguale(0, a.ConteggiFasce(cfg, ora.AddHours(-3), ora.AddHours(3), t.Id).Count, "l'ordine in modifica non conta nella sua fascia");

                // pagato: il tavolo si libera, l'ordine resta nel registro come pagato
                t.TotaleCent = 700;
                t.PagatoOra = true;
                a.Salva(t, new List<RigaScontrino>(), liberaSeVuoto: true);
                Ok(!a.Aperti().Any(x => x.Id == t.Id), "pagato: tavolo liberato");
                var reg = a.OrdiniAsporto(ora.AddHours(-3), ora.AddHours(3));
                Ok(reg.Count == 1 && reg[0].Pagato && reg[0].TotaleCent == 700, "pagato: resta nel registro della giornata");

                // annullato (svuotato senza pagare): sparisce anche dal registro
                var t2 = a.ApriTavolo(ConfigSale.SalaAsporto, n2);
                t2.Asporto = new DatiAsporto { Orario = ora, Nome = "BIANCHI", Completo = true };
                a.SalvaAsporto(t2);
                a.Salva(t2, new List<RigaScontrino>(), liberaSeVuoto: true);
                Uguale(1, a.OrdiniAsporto(ora.AddHours(-3), ora.AddHours(3)).Count, "annullato: tolto dal registro");

                // sospesi fattorini: consegna pagata e affidata
                var t3 = a.ApriTavolo(ConfigSale.SalaAsporto, a.ProssimoNumeroAsporto());
                t3.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "VERDI", Indirizzo = "Via C 3", Completo = true };
                a.SalvaAsporto(t3);
                t3.PagatoOra = true; t3.TotaleCent = 2500; t3.FattorinoId = 7; t3.FattorinoNome = "MARIO"; t3.SospesoContantiCent = 1500; t3.SospesoCartaCent = 1000;
                a.Salva(t3, new List<RigaScontrino>(), liberaSeVuoto: true);
                var sosp = a.SospesiAperti();
                Ok(sosp.Count == 1 && sosp[0].Fattorino == "MARIO" && sosp[0].ContantiCent == 1500 && sosp[0].CartaCent == 1000 && sosp[0].Codice == $"A{t3.Id}",
                   "consegna pagata col fattorino: sospeso con contanti e carta");
                var tot = a.TotaliSospesi();
                Ok(tot.Count == 1 && tot[0].contantiCent == 1500 && tot[0].consegne == 1, "totale sospesi per fattorino");
                Uguale(1, a.SaldaSospesi(new[] { sosp[0].Id }), "saldato");
                Ok(a.SospesiAperti().Count == 0 && a.SospesoDiOrdine(t3.Id).Saldato, "dopo il saldo non è più tra i sospesi");
                Uguale(0, a.SaldaSospesi(new[] { sosp[0].Id }), "saldare due volte non conta");
                var r3 = a.OrdineRegistro(t3.Id);
                Ok(r3 != null && r3.Evaso && r3.DaFattorino && r3.Fattorino == "MARIO", "consegna partita col fattorino: uscita, soldi dal fattorino");

                // v0.29: consegna pagata QUI in anticipo → resta da far partire, nessun sospeso; AFFIDA e CONSEGNATA
                var t4 = a.ApriTavolo(ConfigSale.SalaAsporto, a.ProssimoNumeroAsporto());
                t4.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "NERI", Indirizzo = "Via D 4", Completo = true };
                a.SalvaAsporto(t4);
                t4.PagatoOra = true; t4.TotaleCent = 1800; t4.EvasoOra = false; t4.ChiusoConConto = false;
                a.Salva(t4, new List<RigaScontrino>(), liberaSeVuoto: true);
                Ok(a.SospesiAperti().Count == 0, "pagata qui: nessun sospeso");
                Ok(a.OrdiniDaEvadere().Any(o => o.TavoloId == t4.Id), "pagata qui e non partita: da far uscire");
                a.AffidaOrdine(t4.Id, 9, "LUCA");
                var r4 = a.OrdineRegistro(t4.Id);
                Ok(r4.FattorinoId == 9 && r4.Fattorino == "LUCA" && !r4.DaFattorino && r4.DaEvadere, "affidata già pagata: col fattorino, senza soldi");
                Ok(r4.Anticipo, "pagata prima di uscire: PAGATA IN ANTICIPO");
                a.SegnaEvaso(t4.Id);
                Ok(!a.OrdiniDaEvadere().Any(o => o.TavoloId == t4.Id), "consegnata: esce dall'elenco");
                a.SegnaEvaso(t4.Id, false);
                Ok(a.OrdiniDaEvadere().Any(o => o.TavoloId == t4.Id), "↩ NON CONSEGNATA: torna da far uscire");
                a.SegnaEvaso(t4.Id);

                // affidata SENZA incassare (scontrino al rientro): resta aperta, col fattorino
                var t5 = a.ApriTavolo(ConfigSale.SalaAsporto, a.ProssimoNumeroAsporto());
                t5.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "GIALLI", Completo = true };
                a.SalvaAsporto(t5);
                a.AffidaOrdine(t5.Id, 9, "LUCA");
                var ap5 = a.Aperti().First(x => x.Id == t5.Id);
                Ok(ap5.Asporto.AffidatoId == 9 && ap5.Asporto.AffidatoNome == "LUCA", "affidata da incassare: segnata sull'ordine aperto");
                a.SalvaAsporto(ap5);   // la maschera cliente non cancella l'affido
                Ok(a.Aperti().First(x => x.Id == t5.Id).Asporto.AffidatoId == 9, "affido conservato salvando i dati del cliente");
                // incassata al rientro (PAGATO QUI): uscita, col fattorino, nessun sospeso
                ap5.PagatoOra = true; ap5.TotaleCent = 900; ap5.EvasoOra = true;
                a.Salva(ap5, new List<RigaScontrino>(), liberaSeVuoto: true);
                var r5 = a.OrdineRegistro(t5.Id);
                Ok(r5.Evaso && r5.Fattorino == "LUCA" && !r5.DaFattorino && a.SospesiAperti().Count == 0, "incassata al rientro: uscita, nessun sospeso");
                Ok(!r5.Anticipo, "incassata al rientro: non in anticipo (INCASSATA)");

                // conto o scontrino nei sospesi
                var t6 = a.ApriTavolo(ConfigSale.SalaAsporto, a.ProssimoNumeroAsporto());
                t6.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "ROSA", Completo = true };
                a.SalvaAsporto(t6);
                t6.PagatoOra = true; t6.TotaleCent = 1200; t6.FattorinoId = 7; t6.FattorinoNome = "MARIO"; t6.SospesoContantiCent = 1200; t6.ChiusoConConto = true;
                a.Salva(t6, new List<RigaScontrino>(), liberaSeVuoto: true);
                Ok(a.SospesiAperti().Single().Conto, "sospeso chiuso col conto: segnato come conto");

                // v0.31: aggiunta a un ordine pagato in anticipo → si incassa solo la differenza, confluisce nell'originale
                var t7 = a.ApriTavolo(ConfigSale.SalaAsporto, a.ProssimoNumeroAsporto());
                t7.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "BLU", Completo = true };
                a.SalvaAsporto(t7);
                t7.PagatoOra = true; t7.TotaleCent = 3800; t7.EvasoOra = false; t7.RiepilogoPagato = "2 x Pizza";
                a.Salva(t7, new List<RigaScontrino>(), liberaSeVuoto: true);
                int registro = a.OrdiniAsporto(ora.AddHours(-3), ora.AddHours(3)).Count;
                var ag = a.ApriTavolo(ConfigSale.SalaAsporto, t7.Numero);
                ag.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "BLU", Completo = true, AggiuntaDi = t7.Id };
                a.SalvaAsporto(ag);
                Uguale(registro, a.OrdiniAsporto(ora.AddHours(-3), ora.AddHours(3)).Count, "aggiunta aperta: nessun ordine in più nel registro");
                ag.PagatoOra = true; ag.TotaleCent = 400; ag.FattorinoId = 7; ag.FattorinoNome = "MARIO"; ag.SospesoContantiCent = 400; ag.RiepilogoPagato = "1 x Bibita";
                a.Salva(ag, new List<RigaScontrino>(), liberaSeVuoto: true);
                var r7 = a.OrdineRegistro(t7.Id);
                Ok(r7.TotaleCent == 4200 && r7.Riepilogo.Contains("Bibita") && r7.Evaso && r7.Fattorino == "MARIO", "aggiunta pagata: confluisce nell'ordine originale");
                Ok(a.OrdineRegistro(ag.Id) == null, "aggiunta: nessuna riga sua nel registro");
                Ok(a.SospesiAperti().Any(x => x.TavoloId == ag.Id && x.ContantiCent == 400), "sospeso solo della differenza");
                Ok(r7.Anticipo && r7.AggiuntaDopoCent == 400, "anticipo + aggiunta incassata dopo: ANTICIPO + € 4,00");
                Ok(a.OrdiniDaSaldare().Contains(t7.Id), "il sospeso dell'aggiunta risulta sull'ordine principale (DA SALDARE)");

                // aggiunta affidata (differenza incassata al rientro): confluisce col suo fattorino, nessun sospeso
                var t8 = a.ApriTavolo(ConfigSale.SalaAsporto, a.ProssimoNumeroAsporto());
                t8.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "VIOLA", Completo = true };
                a.SalvaAsporto(t8);
                t8.PagatoOra = true; t8.TotaleCent = 2000; t8.EvasoOra = false; t8.RiepilogoPagato = "1 x Pizza";
                a.Salva(t8, new List<RigaScontrino>(), liberaSeVuoto: true);
                int sospPrima = a.SospesiAperti().Count;
                var ag8 = a.ApriTavolo(ConfigSale.SalaAsporto, t8.Numero);
                ag8.Asporto = new DatiAsporto { Consegna = true, Orario = ora, Nome = "VIOLA", Completo = true, AggiuntaDi = t8.Id };
                a.SalvaAsporto(ag8);
                a.AffidaOrdine(ag8.Id, 9, "LUCA");
                var ag8b = a.Aperti().First(x => x.Id == ag8.Id);
                ag8b.PagatoOra = true; ag8b.TotaleCent = 500; ag8b.RiepilogoPagato = "1 x Birra";
                a.Salva(ag8b, new List<RigaScontrino>(), liberaSeVuoto: true);
                var r8 = a.OrdineRegistro(t8.Id);
                Ok(r8.TotaleCent == 2500 && r8.Evaso && r8.Fattorino == "LUCA" && !r8.DaFattorino && a.SospesiAperti().Count == sospPrima,
                   "aggiunta affidata incassata al rientro: uscita col fattorino, nessun sospeso");
                Uguale(500, r8.AggiuntaDopoCent, "aggiunta incassata al rientro: parte pagata dopo");

                // clienti
                var k = new Cliente { Nome = "Esposito Mario", Telefono = "333 123 4567", Via = "Via Roma 12", Comune = "Sant'Antonio Abate", Citofono = "Esposito" };
                a.SalvaCliente(k);
                Ok(k.Id > 0, "cliente salvato");
                Ok(a.CercaClienti("espo").Any(x => x.Id == k.Id), "trovato per nome");
                Ok(a.CercaClienti("1234567").Any(x => x.Id == k.Id), "trovato per telefono (senza spazi)");
                Ok(!a.CercaClienti("50%").Any(), "i caratteri speciali non fanno trovare tutto");
                a.RegistraOrdineCliente(k.Id);
                Uguale(1, a.LeggiCliente(k.Id).Ordini, "storico: un ordine");
                var dati = new DatiAsporto();
                dati.DaCliente(a.LeggiCliente(k.Id));
                Ok(dati.Indirizzo == "Via Roma 12, Sant'Antonio Abate" && dati.Dettagli.Contains("citofono"), "dati dell'ordine presi dalla scheda");

                // 🧪 AZZERA DATI DI PROVA: copia prima, poi tutto vuoto e numerazione da 1
                string copia = Path.Combine(dir, "copia");
                a.AzzeraDatiProva(copia);
                Ok(File.Exists(Path.Combine(copia, "tavoli.db")), "azzera: copia salvata prima");
                Ok(!a.Aperti().Any() && !a.OrdiniDaEvadere().Any() && a.SospesiAperti().Count == 0 && !a.CercaClienti("ROSSI").Any(), "azzera: tavoli, asporto, sospesi e clienti vuoti");
                Uguale(1, a.ProssimoNumeroAsporto(), "azzera: l'asporto riparte da 1");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
