using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using PosTouch.Core.Configurazione;

namespace PosTouch.Core.Sale
{
    /// <summary>Ordine da asporto nel registro della giornata (anche dopo il pagamento: conta nelle fasce e si vede in elenco).</summary>
    public class OrdineAsporto
    {
        public long TavoloId { get; set; }
        public int Numero { get; set; }
        public bool Consegna { get; set; }
        public DateTime Orario { get; set; }
        public string Nome { get; set; } = "";
        public string Indirizzo { get; set; } = "";
        public string Telefono { get; set; } = "";
        public bool Pagato { get; set; }
        public int TotaleCent { get; set; }
        public string Riepilogo { get; set; } = "";
        /// <summary>Pagato senza orario (cliente a fine ordine e incasso diretto): non occupa la fascia.</summary>
        public bool SenzaOrario { get; set; }
        /// <summary>Pagato e GIÀ USCITO (ritirato / consegnato / partito col fattorino). Pagato e non evaso = da preparare o far partire.</summary>
        public bool Evaso { get; set; } = true;
        /// <summary>Fattorino che l'ha portata (0 = nessuno).</summary>
        public int FattorinoId { get; set; }
        public string Fattorino { get; set; } = "";
        /// <summary>I soldi li porta il fattorino (sospeso); false = pagato in cassa.</summary>
        public bool DaFattorino { get; set; }
        /// <summary>Pagato in cassa PRIMA di uscire (pagamento in anticipo): consegna "PAGATA IN ANTICIPO" anche se poi affidata.</summary>
        public bool Anticipo { get; set; }
        /// <summary>Aggiunte incassate DOPO (dal fattorino o al rientro) su un ordine pagato in anticipo: "ANTICIPO + € x".</summary>
        public int AggiuntaDopoCent { get; set; }
        /// <summary>Pagato ma non ancora uscito.</summary>
        public bool DaEvadere => Pagato && !Evaso;
    }

    /// <summary>tavoli.db — asporto: dati dell'ordine sul tavolo, registro della giornata, numeratore e archivio clienti.</summary>
    public partial class ArchivioTavoli
    {
        private const string FormatoData = "yyyy-MM-dd HH:mm:ss";

        private static void CreaSchemaAsporto(SqliteConnection c)
        {
            foreach (var (col, tipo) in new[] {
                ("AspConsegna", "INTEGER NOT NULL DEFAULT 0"), ("AspOrario", "TEXT DEFAULT ''"), ("AspClienteId", "INTEGER NOT NULL DEFAULT 0"),
                ("AspTelefono", "TEXT DEFAULT ''"), ("AspIndirizzo", "TEXT DEFAULT ''"), ("AspDettagli", "TEXT DEFAULT ''"),
                ("AspNotaCliente", "TEXT DEFAULT ''"), ("AspNota", "TEXT DEFAULT ''"), ("AspCompleto", "INTEGER NOT NULL DEFAULT 0"),
                ("AspAffidatoId", "INTEGER NOT NULL DEFAULT 0"), ("AspAffidatoNome", "TEXT DEFAULT ''"), ("AspAggiuntaDi", "INTEGER NOT NULL DEFAULT 0") })
                AggiungiColonna(c, "TavoliAperti", col, tipo);
            Esegui(c, null, @"CREATE TABLE IF NOT EXISTS AsportoOrdini (
                                TavoloId INTEGER PRIMARY KEY, Numero INTEGER NOT NULL, Consegna INTEGER NOT NULL,
                                Orario TEXT NOT NULL, Nome TEXT NOT NULL DEFAULT '', Indirizzo TEXT NOT NULL DEFAULT '',
                                Telefono TEXT NOT NULL DEFAULT '', Pagato INTEGER NOT NULL DEFAULT 0,
                                TotaleCent INTEGER NOT NULL DEFAULT 0, Riepilogo TEXT NOT NULL DEFAULT '')");
            Esegui(c, null, "CREATE INDEX IF NOT EXISTS IX_AsportoOrdini_Orario ON AsportoOrdini(Orario)");
            AggiungiColonna(c, "AsportoOrdini", "SenzaOrario", "INTEGER NOT NULL DEFAULT 0");
            // ordini pagati ma non ancora usciti (pagati in anticipo): i vecchi già pagati risultano usciti (DEFAULT 1)
            AggiungiColonna(c, "AsportoOrdini", "Evaso", "INTEGER NOT NULL DEFAULT 1");
            AggiungiColonna(c, "AsportoOrdini", "FattorinoId", "INTEGER NOT NULL DEFAULT 0");
            AggiungiColonna(c, "AsportoOrdini", "Fattorino", "TEXT NOT NULL DEFAULT ''");
            AggiungiColonna(c, "AsportoOrdini", "DaFattorino", "INTEGER NOT NULL DEFAULT 0");
            AggiungiColonna(c, "AsportoOrdini", "Anticipo", "INTEGER NOT NULL DEFAULT 0");
            AggiungiColonna(c, "AsportoOrdini", "AggiuntaDopoCent", "INTEGER NOT NULL DEFAULT 0");
            Esegui(c, null, @"CREATE TABLE IF NOT EXISTS AsportoProgressivo (Id INTEGER PRIMARY KEY CHECK (Id = 1), Numero INTEGER NOT NULL DEFAULT 0, Data TEXT NOT NULL DEFAULT '');
                              INSERT OR IGNORE INTO AsportoProgressivo (Id, Numero, Data) VALUES (1, 0, '')");
            Esegui(c, null, @"CREATE TABLE IF NOT EXISTS Clienti (
                                Id INTEGER PRIMARY KEY AUTOINCREMENT, Nome TEXT NOT NULL, Telefono TEXT NOT NULL DEFAULT '',
                                Telefono2 TEXT NOT NULL DEFAULT '', Email TEXT NOT NULL DEFAULT '', Via TEXT NOT NULL DEFAULT '',
                                Comune TEXT NOT NULL DEFAULT '', Citofono TEXT NOT NULL DEFAULT '', Scala TEXT NOT NULL DEFAULT '',
                                Piano TEXT NOT NULL DEFAULT '', Interno TEXT NOT NULL DEFAULT '', Note TEXT NOT NULL DEFAULT '',
                                Ordini INTEGER NOT NULL DEFAULT 0, UltimoOrdine TEXT NOT NULL DEFAULT '')");
        }

        /// <summary>Colonne dell'asporto nelle SELECT dei tavoli (lette da <see cref="LeggiAsporto"/>).</summary>
        private static string ColonneAsporto(string t) =>
            $"IFNULL({t}.AspConsegna,0), IFNULL({t}.AspOrario,''), IFNULL({t}.AspClienteId,0), IFNULL({t}.NomeCliente,''), IFNULL({t}.AspTelefono,''), " +
            $"IFNULL({t}.AspIndirizzo,''), IFNULL({t}.AspDettagli,''), IFNULL({t}.AspNotaCliente,''), IFNULL({t}.AspNota,''), IFNULL({t}.AspCompleto,0), " +
            $"IFNULL({t}.AspAffidatoId,0), IFNULL({t}.AspAffidatoNome,''), IFNULL({t}.AspAggiuntaDi,0)";

        private static DatiAsporto LeggiAsporto(SqliteDataReader r, int i) => new DatiAsporto
        {
            Consegna = r.GetInt32(i) == 1, Orario = TavoloAperto.LeggiData(r.GetString(i + 1)), ClienteId = r.GetInt64(i + 2),
            Nome = r.GetString(i + 3), Telefono = r.GetString(i + 4), Indirizzo = r.GetString(i + 5), Dettagli = r.GetString(i + 6),
            NotaCliente = r.GetString(i + 7), NotaOrdine = r.GetString(i + 8), Completo = r.GetInt32(i + 9) == 1,
            AffidatoId = r.GetInt32(i + 10), AffidatoNome = r.GetString(i + 11), AggiuntaDi = r.GetInt64(i + 12)
        };

        private static void ScriviAsporto(SqliteConnection c, SqliteTransaction tx, TavoloAperto t)
        {
            var a = t.Asporto;
            t.NomeCliente = a.Nome ?? "";
            Esegui(c, tx, @"UPDATE TavoliAperti SET NomeCliente=$nome, AspConsegna=$cons, AspOrario=$ora, AspClienteId=$cli, AspTelefono=$tel,
                                   AspIndirizzo=$ind, AspDettagli=$det, AspNotaCliente=$nc, AspNota=$no, AspCompleto=$comp, AspAggiuntaDi=$agg WHERE Id=$t",
                   ("$agg", a.AggiuntaDi),
                   ("$nome", a.Nome ?? ""), ("$cons", a.Consegna ? 1 : 0), ("$ora", TavoloAperto.ScriviData(a.Orario)), ("$cli", a.ClienteId),
                   ("$tel", a.Telefono ?? ""), ("$ind", a.Indirizzo ?? ""), ("$det", a.Dettagli ?? ""), ("$nc", a.NotaCliente ?? ""),
                   ("$no", a.NotaOrdine ?? ""), ("$comp", a.Completo ? 1 : 0), ("$t", t.Id));
            // diventato RITIRO: nessun fattorino (prima l'affido restava e il ritiro finiva tra i "da incassare" del fattorino)
            // (anche se in memoria non c'è: l'affido può essere stato scritto dopo che il tavolo è stato aperto)
            if (!a.Consegna)
            {
                Esegui(c, tx, "UPDATE TavoliAperti SET AspAffidatoId=0, AspAffidatoNome='' WHERE Id=$t AND AspAffidatoId<>0", ("$t", t.Id));
                a.AffidatoId = 0; a.AffidatoNome = "";
            }
            // un'aggiunta non è un ordine nuovo: niente seconda riga nel registro (né un posto in più nella fascia)
            if (a.AggiuntaDi > 0) return;
            if (a.Orario.HasValue)
                Esegui(c, tx, @"INSERT INTO AsportoOrdini (TavoloId, Numero, Consegna, Orario, Nome, Indirizzo, Telefono)
                                VALUES ($t, $n, $cons, $ora, $nome, $ind, $tel)
                                ON CONFLICT(TavoloId) DO UPDATE SET Numero=$n, Consegna=$cons, Orario=$ora, Nome=$nome, Indirizzo=$ind, Telefono=$tel",
                       ("$t", t.Id), ("$n", t.Numero), ("$cons", a.Consegna ? 1 : 0), ("$ora", a.Orario.Value.ToString(FormatoData)),
                       ("$nome", a.Nome ?? ""), ("$ind", a.Indirizzo ?? ""), ("$tel", a.Telefono ?? ""));
            else Esegui(c, tx, "DELETE FROM AsportoOrdini WHERE TavoloId=$t", ("$t", t.Id));
        }

        /// <summary>Ordine chiuso: se pagato resta nel registro (con il riepilogo), se annullato sparisce.</summary>
        private static void ChiudiRegistroAsporto(SqliteConnection c, SqliteTransaction tx, TavoloAperto t)
        {
            if (t.Asporto?.AggiuntaDi > 0) { ChiudiAggiunta(c, tx, t); return; }
            if (t.PagatoOra)
            {
                // pagato prima di dare l'orario (cliente a fine ordine e incasso diretto): resta con l'ora del pagamento
                if (!t.Asporto.Orario.HasValue)
                {
                    t.Asporto.Orario = DateTime.Now;
                    ScriviAsportoRegistro(c, tx, t);
                    // l'ora del pagamento non è un orario promesso: non deve togliere posti nella fascia
                    Esegui(c, tx, "UPDATE AsportoOrdini SET SenzaOrario = 1 WHERE TavoloId = $t", ("$t", t.Id));
                }
                // chi l'ha portata: il fattorino dei soldi (sospeso) o quello a cui era affidata (scontrino al rientro)
                bool daFattorino = t.FattorinoId > 0 && t.Asporto?.Consegna == true;
                int fid = daFattorino ? t.FattorinoId : t.Asporto?.AffidatoId ?? 0;
                string fnome = daFattorino ? t.FattorinoNome : t.Asporto?.AffidatoNome ?? "";
                Esegui(c, tx, @"UPDATE AsportoOrdini SET Pagato=1, TotaleCent=$tot, Riepilogo=$rie, Evaso=$ev, FattorinoId=$f, Fattorino=$fn, DaFattorino=$df, Anticipo=$an
                                WHERE TavoloId=$t",
                       ("$tot", t.TotaleCent), ("$rie", t.RiepilogoPagato ?? ""), ("$t", t.Id), ("$ev", t.EvasoOra || daFattorino ? 1 : 0),
                       ("$f", fid), ("$fn", fnome ?? ""), ("$df", daFattorino ? 1 : 0), ("$an", !t.EvasoOra && !daFattorino ? 1 : 0));
                RegistraSospeso(c, tx, t, OperatoreAdesso());
            }
            else Esegui(c, tx, "DELETE FROM AsportoOrdini WHERE TavoloId=$t", ("$t", t.Id));
        }

        /// <summary>
        /// Aggiunta pagata: confluisce nell'ordine originale (totale, riepilogo, uscita e fattorino). Il sospeso, se il fattorino
        /// la porta adesso, è solo della differenza (sul suo Id: il barcode del foglio dell'aggiunta lo salda). Annullata: sparisce.
        /// </summary>
        private static void ChiudiAggiunta(SqliteConnection c, SqliteTransaction tx, TavoloAperto t)
        {
            if (!t.PagatoOra) return;
            bool daFattorino = t.FattorinoId > 0 && t.Asporto.Consegna;
            // chi la porta: il fattorino dei soldi della differenza, o quello a cui l'aggiunta era affidata (incassata al rientro);
            // un ritiro non ha fattorino
            int fid = !t.Asporto.Consegna ? 0 : daFattorino ? t.FattorinoId : t.Asporto.AffidatoId;
            string fnome = fid == 0 ? "" : daFattorino ? t.FattorinoNome : t.Asporto.AffidatoNome;
            // il cliente ha richiamato e ha cambiato orario, indirizzo o tipo: valgono per tutto l'ordine
            // (foglio GIÀ PAGATO, scheda e fasce prendono l'ordine originale)
            var a = t.Asporto;
            // tipo (consegna/ritiro) e fattorino solo se l'ordine non è ancora uscito: già partito con un fattorino resta suo
            Esegui(c, tx, @"UPDATE AsportoOrdini SET Nome=$nome, Indirizzo=$ind, Telefono=$tel,
                                   Orario = CASE WHEN $ora <> '' THEN $ora ELSE Orario END,
                                   SenzaOrario = CASE WHEN $ora <> '' THEN 0 ELSE SenzaOrario END,
                                   FattorinoId = CASE WHEN Evaso = 0 AND $cons = 0 THEN 0 ELSE FattorinoId END,
                                   Fattorino = CASE WHEN Evaso = 0 AND $cons = 0 THEN '' ELSE Fattorino END,
                                   Consegna = CASE WHEN Evaso = 0 THEN $cons ELSE Consegna END
                            WHERE TavoloId = $o",
                   ("$cons", a.Consegna ? 1 : 0), ("$nome", a.Nome ?? ""), ("$ind", a.Indirizzo ?? ""), ("$tel", a.Telefono ?? ""),
                   ("$ora", a.Orario.HasValue ? a.Orario.Value.ToString(FormatoData) : ""), ("$o", a.AggiuntaDi));
            // pagata in negozio prima che l'ordine esca = anticipo anche lei; altrimenti è la parte incassata dopo
            bool anticipo = !t.EvasoOra && !daFattorino;
            Esegui(c, tx, @"UPDATE AsportoOrdini SET TotaleCent = TotaleCent + $tot,
                                   AggiuntaDopoCent = AggiuntaDopoCent + $dopo,
                                   Riepilogo = CASE WHEN Riepilogo = '' THEN $rie ELSE Riepilogo || char(10) || $rie END,
                                   Evaso = $ev,
                                   FattorinoId = CASE WHEN $f > 0 THEN $f ELSE FattorinoId END,
                                   Fattorino = CASE WHEN $f > 0 THEN $fn ELSE Fattorino END,
                                   DaFattorino = CASE WHEN $df = 1 THEN 1 ELSE DaFattorino END
                            WHERE TavoloId = $o",
                   ("$tot", t.TotaleCent), ("$rie", "+ " + (t.RiepilogoPagato ?? "").Replace("\n", "\n+ ")), ("$ev", t.EvasoOra || daFattorino ? 1 : 0),
                   ("$f", fid), ("$fn", fnome ?? ""), ("$df", daFattorino ? 1 : 0), ("$o", t.Asporto.AggiuntaDi),
                   ("$dopo", anticipo ? 0 : t.TotaleCent));
            RegistraSospeso(c, tx, t, OperatoreAdesso());
        }

        private static void ScriviAsportoRegistro(SqliteConnection c, SqliteTransaction tx, TavoloAperto t)
        {
            var a = t.Asporto;
            Esegui(c, tx, @"INSERT OR REPLACE INTO AsportoOrdini (TavoloId, Numero, Consegna, Orario, Nome, Indirizzo, Telefono)
                            VALUES ($t, $n, $cons, $ora, $nome, $ind, $tel)",
                   ("$t", t.Id), ("$n", t.Numero), ("$cons", a.Consegna ? 1 : 0), ("$ora", a.Orario.Value.ToString(FormatoData)),
                   ("$nome", a.Nome ?? ""), ("$ind", a.Indirizzo ?? ""), ("$tel", a.Telefono ?? ""));
        }

        /// <summary>Salva subito i dati dell'ordine (dopo la maschera cliente), senza toccare le righe.</summary>
        public void SalvaAsporto(TavoloAperto t)
        {
            if (t?.Asporto == null) return;
            lock (_lock)
            {
                using var c = Apri();
                using var tx = c.BeginTransaction();
                ScriviAsporto(c, tx, t);
                tx.Commit();
            }
        }

        /// <summary>
        /// Numero del prossimo ordine da asporto: riparte da 1 a ogni giornata lavorativa (e alla chiusura fiscale),
        /// saltando i numeri ancora aperti (un ordine di ieri non ancora chiuso tiene il suo).
        /// </summary>
        public int ProssimoNumeroAsporto()
        {
            lock (_lock)
            {
                using var c = Apri();
                using var tx = c.BeginTransaction();
                int n;
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"UPDATE AsportoProgressivo SET Numero = CASE WHEN Data = $oggi THEN Numero + 1 ELSE 1 END, Data = $oggi WHERE Id = 1;
                                        SELECT Numero FROM AsportoProgressivo WHERE Id = 1;";
                    cmd.Parameters.AddWithValue("$oggi", GiornataLavorativa());
                    n = Convert.ToInt32(cmd.ExecuteScalar());
                }
                var occupati = new HashSet<int>();
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT Numero FROM TavoliAperti WHERE SalaId = $s";
                    cmd.Parameters.AddWithValue("$s", ConfigSale.SalaAsporto);
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) occupati.Add(r.GetInt32(0));
                }
                // anche i numeri già usati oggi (pagati) e negli ordini dei giorni dopo: dopo una Z il contatore riparte
                // e il N° 1 del pranzo, già pagato, tornava fuori la sera (due "1" nella stessa giornata)
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT Numero FROM AsportoOrdini WHERE Orario >= $da";
                    var inizio = DateTime.ParseExact(GiornataLavorativa(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).AddMinutes(MinutiFineGiornata);
                    cmd.Parameters.AddWithValue("$da", inizio.ToString(FormatoData));
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) occupati.Add(r.GetInt32(0));
                }
                while (occupati.Contains(n)) n++;
                Esegui(c, tx, "UPDATE AsportoProgressivo SET Numero = $n WHERE Id = 1", ("$n", n));
                tx.Commit();
                return n;
            }
        }

        /// <summary>Ordini del registro tra due orari (aperti e pagati).</summary>
        public List<OrdineAsporto> OrdiniAsporto(DateTime da, DateTime a)
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = $@"SELECT {ColonneOrdine} FROM AsportoOrdini WHERE Orario >= $da AND Orario < $a ORDER BY Orario, Numero";
                cmd.Parameters.AddWithValue("$da", da.ToString(FormatoData));
                cmd.Parameters.AddWithValue("$a", a.ToString(FormatoData));
                var l = new List<OrdineAsporto>();
                using var r = cmd.ExecuteReader();
                while (r.Read()) l.Add(LeggiOrdine(r, da));
                return l;
            }
        }

        private const string ColonneOrdine = "TavoloId, Numero, Consegna, Orario, Nome, Indirizzo, Telefono, Pagato, TotaleCent, Riepilogo, SenzaOrario, Evaso, FattorinoId, Fattorino, DaFattorino, Anticipo, AggiuntaDopoCent";

        private static OrdineAsporto LeggiOrdine(SqliteDataReader r, DateTime riserva) => new OrdineAsporto
        {
            TavoloId = r.GetInt64(0), Numero = r.GetInt32(1), Consegna = r.GetInt32(2) == 1,
            Orario = TavoloAperto.LeggiData(r.GetString(3)) ?? riserva, Nome = r.GetString(4), Indirizzo = r.GetString(5),
            Telefono = r.GetString(6), Pagato = r.GetInt32(7) == 1, TotaleCent = r.GetInt32(8), Riepilogo = r.GetString(9),
            SenzaOrario = r.GetInt32(10) == 1, Evaso = r.GetInt32(11) == 1, FattorinoId = r.GetInt32(12), Fattorino = r.GetString(13),
            DaFattorino = r.GetInt32(14) == 1, Anticipo = r.GetInt32(15) == 1, AggiuntaDopoCent = r.GetInt32(16)
        };

        /// <summary>Pagati ma non ancora usciti, anche dei giorni prima (rimasti indietro: vanno visti e chiusi).</summary>
        public List<OrdineAsporto> OrdiniDaEvadere()
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT {ColonneOrdine} FROM AsportoOrdini WHERE Pagato = 1 AND Evaso = 0 ORDER BY Orario, Numero";
                var l = new List<OrdineAsporto>();
                using var r = cmd.ExecuteReader();
                while (r.Read()) l.Add(LeggiOrdine(r, DateTime.Now));
                return l;
            }
        }

        public OrdineAsporto OrdineRegistro(long tavoloId)
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT {ColonneOrdine} FROM AsportoOrdini WHERE TavoloId = $t";
                cmd.Parameters.AddWithValue("$t", tavoloId);
                using var r = cmd.ExecuteReader();
                return r.Read() ? LeggiOrdine(r, DateTime.Now) : null;
            }
        }

        /// <summary>
        /// 🛵 AFFIDA: la consegna parte con un fattorino. Ordine aperto (da incassare al rientro) → resta aperto, segnato col fattorino;
        /// ordine già pagato in cassa → nel registro (nessun sospeso: i soldi sono già in cassa). id 0 = togli l'affido.
        /// </summary>
        public void AffidaOrdine(long tavoloId, int fattorinoId, string nome)
        {
            lock (_lock)
            {
                using var c = Apri(sicuro: true);
                using var tx = c.BeginTransaction();
                Esegui(c, tx, "UPDATE TavoliAperti SET AspAffidatoId=$f, AspAffidatoNome=$n WHERE Id=$t", ("$f", fattorinoId), ("$n", nome ?? ""), ("$t", tavoloId));
                Esegui(c, tx, "UPDATE AsportoOrdini SET FattorinoId=$f, Fattorino=$n WHERE TavoloId=$t AND Pagato=1 AND DaFattorino=0", ("$f", fattorinoId), ("$n", nome ?? ""), ("$t", tavoloId));
                tx.Commit();
            }
        }

        /// <summary>Consegna già pagata affidata a un fattorino: affido e "uscita" in un solo salvataggio (mai uno senza l'altro).</summary>
        public void AffidaPagatoEUscito(long tavoloId, int fattorinoId, string nome)
        {
            lock (_lock)
            {
                using var c = Apri(sicuro: true);
                using var tx = c.BeginTransaction();
                Esegui(c, tx, "UPDATE TavoliAperti SET AspAffidatoId=$f, AspAffidatoNome=$n WHERE Id=$t", ("$f", fattorinoId), ("$n", nome ?? ""), ("$t", tavoloId));
                Esegui(c, tx, "UPDATE AsportoOrdini SET FattorinoId=$f, Fattorino=$n, Evaso=1 WHERE TavoloId=$t AND Pagato=1 AND DaFattorino=0", ("$f", fattorinoId), ("$n", nome ?? ""), ("$t", tavoloId));
                tx.Commit();
            }
        }

        /// <summary>Ordine pagato ora uscito (✅ RITIRATO / CONSEGNATA, AFFIDA di una già pagata); false = ↩ NON RITIRATO / NON CONSEGNATA.</summary>
        public void SegnaEvaso(long tavoloId, bool evaso = true)
        {
            lock (_lock)
            {
                using var c = Apri(sicuro: true);
                // ↩ torna da fare: anche il fattorino a cui era affidata (già pagata) si toglie, altrimenti resterebbe
                // "fuori con lui" in SOSPESI e un'aggiunta lo erediterebbe (niente sospeso, soldi mancanti a fine turno).
                // Con i soldi in mano al fattorino (DaFattorino) il fattorino resta: si gestisce in SOSPESI.
                Esegui(c, null, evaso
                        ? "UPDATE AsportoOrdini SET Evaso=1 WHERE TavoloId=$t AND Pagato=1"
                        : "UPDATE AsportoOrdini SET Evaso=0, FattorinoId=CASE WHEN DaFattorino=1 THEN FattorinoId ELSE 0 END, Fattorino=CASE WHEN DaFattorino=1 THEN Fattorino ELSE '' END WHERE TavoloId=$t AND Pagato=1",
                       ("$t", tavoloId));
            }
        }

        /// <summary>Ordini già presi per fascia (inizio fascia → numero), escluso l'ordine che si sta modificando.</summary>
        public Dictionary<DateTime, int> ConteggiFasce(ConfigSale cfg, DateTime da, DateTime a, long escludiTavoloId = 0)
        {
            return OrdiniAsporto(da, a).Where(o => o.TavoloId != escludiTavoloId && !o.SenzaOrario)
                .GroupBy(o => FasceAsporto.InizioFascia(cfg, o.Orario)).ToDictionary(g => g.Key, g => g.Count());
        }
    }
}
