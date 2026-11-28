using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace PosTouch.Core.Sale
{
    /// <summary>Consegna affidata a un fattorino: importo che il fattorino deve saldare al rientro.</summary>
    public class SospesoFattorino
    {
        public long Id { get; set; }
        public long TavoloId { get; set; }
        public int Numero { get; set; }
        public DateTime Data { get; set; }
        public int FattorinoId { get; set; }
        public string Fattorino { get; set; } = "";
        public string Cliente { get; set; } = "";
        public string Indirizzo { get; set; } = "";
        /// <summary>Da versare in contanti (scontrino in contanti o conto).</summary>
        public int ContantiCent { get; set; }
        /// <summary>Pagato con carta: da confermare soltanto.</summary>
        public int CartaCent { get; set; }
        public int TotaleCent => ContantiCent + CartaCent;
        public bool Saldato { get; set; }
        public DateTime? DataSaldo { get; set; }
        /// <summary>Codice del barcode del foglio consegna ("A" + id dell'ordine).</summary>
        public string Codice => CodiceConsegna(TavoloId);

        public static string CodiceConsegna(long tavoloId) => $"A{tavoloId}";

        /// <summary>Id dell'ordine da un codice letto ("A123"), 0 se non è un codice di consegna.</summary>
        public static long IdDaCodice(string codice)
        {
            codice = (codice ?? "").Trim().ToUpperInvariant();
            return codice.Length > 1 && codice[0] == 'A' && long.TryParse(codice.Substring(1), out var id) && id > 0 ? id : 0;
        }
    }

    /// <summary>tavoli.db — sospesi dei fattorini (consegne pagate ma con i soldi ancora in mano al fattorino).</summary>
    public partial class ArchivioTavoli
    {
        private static void CreaSchemaSospesi(SqliteConnection c)
        {
            Esegui(c, null, @"CREATE TABLE IF NOT EXISTS SospesiFattorini (
                                Id INTEGER PRIMARY KEY AUTOINCREMENT, TavoloId INTEGER NOT NULL, Numero INTEGER NOT NULL, Data TEXT NOT NULL,
                                FattorinoId INTEGER NOT NULL, Fattorino TEXT NOT NULL DEFAULT '', Cliente TEXT NOT NULL DEFAULT '',
                                Indirizzo TEXT NOT NULL DEFAULT '', ContantiCent INTEGER NOT NULL DEFAULT 0, CartaCent INTEGER NOT NULL DEFAULT 0,
                                Saldato INTEGER NOT NULL DEFAULT 0, DataSaldo TEXT NOT NULL DEFAULT '')");
            Esegui(c, null, "CREATE INDEX IF NOT EXISTS IX_Sospesi_Saldato ON SospesiFattorini(Saldato)");
        }

        /// <summary>Consegna pagata e affidata a un fattorino: nella stessa transazione della chiusura dell'ordine.</summary>
        private static void RegistraSospeso(SqliteConnection c, SqliteTransaction tx, TavoloAperto t)
        {
            if (t.FattorinoId <= 0 || t.Asporto?.Consegna != true) return;   // solo le consegne: un ritiro non ha fattorino
            Esegui(c, tx, @"INSERT INTO SospesiFattorini (TavoloId, Numero, Data, FattorinoId, Fattorino, Cliente, Indirizzo, ContantiCent, CartaCent)
                            VALUES ($t, $n, $d, $f, $fn, $cli, $ind, $con, $car)",
                   ("$t", t.Id), ("$n", t.Numero), ("$d", DateTime.Now.ToString(FormatoData)), ("$f", t.FattorinoId), ("$fn", t.FattorinoNome ?? ""),
                   ("$cli", t.Asporto?.Nome ?? ""), ("$ind", t.Asporto?.Indirizzo ?? ""), ("$con", t.SospesoContantiCent), ("$car", t.SospesoCartaCent));
        }

        /// <summary>Sospesi non ancora saldati (i più vecchi prima).</summary>
        public List<SospesoFattorino> SospesiAperti() => LeggiSospesi("WHERE Saldato = 0 ORDER BY FattorinoId, Data");

        public SospesoFattorino SospesoDiOrdine(long tavoloId)
        {
            var l = LeggiSospesi("WHERE TavoloId = $t ORDER BY Id DESC LIMIT 1", ("$t", tavoloId));
            return l.FirstOrDefault();
        }

        private List<SospesoFattorino> LeggiSospesi(string filtro, params (string, object)[] parametri)
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT Id, TavoloId, Numero, Data, FattorinoId, Fattorino, Cliente, Indirizzo, ContantiCent, CartaCent, Saldato, DataSaldo FROM SospesiFattorini " + filtro;
                foreach (var (n, v) in parametri) cmd.Parameters.AddWithValue(n, v);
                var l = new List<SospesoFattorino>();
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    l.Add(new SospesoFattorino
                    {
                        Id = r.GetInt64(0), TavoloId = r.GetInt64(1), Numero = r.GetInt32(2), Data = TavoloAperto.LeggiData(r.GetString(3)) ?? DateTime.Now,
                        FattorinoId = r.GetInt32(4), Fattorino = r.GetString(5), Cliente = r.GetString(6), Indirizzo = r.GetString(7),
                        ContantiCent = r.GetInt32(8), CartaCent = r.GetInt32(9), Saldato = r.GetInt32(10) == 1, DataSaldo = TavoloAperto.LeggiData(r.GetString(11))
                    });
                return l;
            }
        }

        /// <summary>Salda i sospesi indicati (il fattorino ha consegnato i soldi): restituisce quanti ne ha saldati.</summary>
        public int SaldaSospesi(IEnumerable<long> ids)
        {
            lock (_lock)
            {
                using var c = Apri();
                using var tx = c.BeginTransaction();
                int n = 0;
                foreach (var id in ids.Distinct())
                {
                    using var cmd = c.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "UPDATE SospesiFattorini SET Saldato = 1, DataSaldo = $d WHERE Id = $id AND Saldato = 0";
                    cmd.Parameters.AddWithValue("$d", DateTime.Now.ToString(FormatoData));
                    cmd.Parameters.AddWithValue("$id", id);
                    n += cmd.ExecuteNonQuery();
                }
                tx.Commit();
                return n;
            }
        }

        /// <summary>
        /// Rettifica dei contanti attesi di un turno (da..a): + contanti delle consegne incassate nel turno e non saldate entro la fine,
        /// − contanti di consegne di prima saldate nel turno.
        /// </summary>
        public int RettificaSospesi(DateTime da, DateTime a)
        {
            string sda = da.ToString(FormatoData), sa = a.ToString(FormatoData);
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = @"SELECT
                    IFNULL((SELECT SUM(ContantiCent) FROM SospesiFattorini WHERE Data >= $da AND Data <= $a AND (Saldato = 0 OR DataSaldo > $a)), 0)
                  - IFNULL((SELECT SUM(ContantiCent) FROM SospesiFattorini WHERE Saldato = 1 AND DataSaldo >= $da AND DataSaldo <= $a AND Data < $da), 0)";
                cmd.Parameters.AddWithValue("$da", sda);
                cmd.Parameters.AddWithValue("$a", sa);
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        /// <summary>Totale dei sospesi aperti per fattorino (per il riepilogo): nome, contanti, carta. Raggruppati per Id del fattorino.</summary>
        public List<(string fattorino, int contantiCent, int cartaCent, int consegne)> TotaliSospesi() =>
            SospesiAperti().GroupBy(s => s.FattorinoId).Select(g => (g.First().Fattorino, g.Sum(s => s.ContantiCent), g.Sum(s => s.CartaCent), g.Count())).ToList();

        /// <summary>Sospesi saldati dopo una certa ora (per poterli riaprire se saldati per sbaglio), i più recenti prima.</summary>
        public List<SospesoFattorino> SospesiSaldatiDa(DateTime da) =>
            LeggiSospesi("WHERE Saldato = 1 AND DataSaldo >= $da ORDER BY DataSaldo DESC", ("$da", da.ToString(FormatoData)));

        /// <summary>Annulla il saldo (saldato per sbaglio): la consegna torna tra i sospesi.</summary>
        public void RiapriSospeso(long id)
        {
            lock (_lock)
            {
                using var c = Apri();
                Esegui(c, null, "UPDATE SospesiFattorini SET Saldato = 0, DataSaldo = '' WHERE Id = $id", ("$id", id));
            }
        }
    }
}
