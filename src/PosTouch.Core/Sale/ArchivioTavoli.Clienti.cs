using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using PosTouch.Core.Configurazione;

namespace PosTouch.Core.Sale
{
    public partial class ArchivioTavoli
    {
        // ══════════════ archivio clienti ══════════════

        private const string ColonneCliente = "Id, Nome, Telefono, Telefono2, Email, Via, Comune, Citofono, Scala, Piano, Interno, Note, Ordini, UltimoOrdine";

        private static Cliente LeggiCliente(SqliteDataReader r) => new Cliente
        {
            Id = r.GetInt64(0), Nome = r.GetString(1), Telefono = r.GetString(2), Telefono2 = r.GetString(3), Email = r.GetString(4),
            Via = r.GetString(5), Comune = r.GetString(6), Citofono = r.GetString(7), Scala = r.GetString(8), Piano = r.GetString(9),
            Interno = r.GetString(10), Note = r.GetString(11), Ordini = r.GetInt32(12), UltimoOrdine = TavoloAperto.LeggiData(r.GetString(13))
        };

        /// <summary>Clienti per nome o telefono (vuoto = i più recenti).</summary>
        public List<Cliente> CercaClienti(string testo, int massimo = 50)
        {
            testo = (testo ?? "").Trim();
            string cifre = new string(testo.Where(char.IsDigit).ToArray());
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                if (testo.Length == 0)
                    cmd.CommandText = $"SELECT {ColonneCliente} FROM Clienti ORDER BY UltimoOrdine DESC, Nome LIMIT $max";
                else
                {
                    cmd.CommandText = $@"SELECT {ColonneCliente} FROM Clienti
                                         WHERE Nome LIKE $t ESCAPE '\' OR (length($c) >= 3 AND (REPLACE(REPLACE(REPLACE(REPLACE(Telefono,' ',''),'/',''),'-',''),'.','') LIKE $cc OR REPLACE(REPLACE(REPLACE(REPLACE(Telefono2,' ',''),'/',''),'-',''),'.','') LIKE $cc))
                                         ORDER BY CASE WHEN Nome LIKE $inizio ESCAPE '\' THEN 0 ELSE 1 END, Nome COLLATE NOCASE LIMIT $max";
                    string esc = testo.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                    cmd.Parameters.AddWithValue("$t", $"%{esc}%");
                    cmd.Parameters.AddWithValue("$inizio", $"{esc}%");
                    cmd.Parameters.AddWithValue("$c", cifre);
                    cmd.Parameters.AddWithValue("$cc", $"%{cifre}%");
                }
                cmd.Parameters.AddWithValue("$max", massimo);
                var l = new List<Cliente>();
                using var r = cmd.ExecuteReader();
                while (r.Read()) l.Add(LeggiCliente(r));
                return l;
            }
        }

        public Cliente LeggiCliente(long id)
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT {ColonneCliente} FROM Clienti WHERE Id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                using var r = cmd.ExecuteReader();
                return r.Read() ? LeggiCliente(r) : null;
            }
        }

        /// <summary>Crea o aggiorna la scheda (Id 0 = nuovo): restituisce l'Id.</summary>
        public long SalvaCliente(Cliente k)
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = k.Id > 0
                    ? @"UPDATE Clienti SET Nome=$nome, Telefono=$tel, Telefono2=$tel2, Email=$mail, Via=$via, Comune=$com, Citofono=$cit,
                               Scala=$sca, Piano=$pia, Interno=$int, Note=$note WHERE Id=$id; SELECT $id;"
                    : @"INSERT INTO Clienti (Nome, Telefono, Telefono2, Email, Via, Comune, Citofono, Scala, Piano, Interno, Note)
                        VALUES ($nome, $tel, $tel2, $mail, $via, $com, $cit, $sca, $pia, $int, $note); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$id", k.Id);
                cmd.Parameters.AddWithValue("$nome", (k.Nome ?? "").Trim());
                cmd.Parameters.AddWithValue("$tel", k.Telefono ?? "");
                cmd.Parameters.AddWithValue("$tel2", k.Telefono2 ?? "");
                cmd.Parameters.AddWithValue("$mail", k.Email ?? "");
                cmd.Parameters.AddWithValue("$via", k.Via ?? "");
                cmd.Parameters.AddWithValue("$com", k.Comune ?? "");
                cmd.Parameters.AddWithValue("$cit", k.Citofono ?? "");
                cmd.Parameters.AddWithValue("$sca", k.Scala ?? "");
                cmd.Parameters.AddWithValue("$pia", k.Piano ?? "");
                cmd.Parameters.AddWithValue("$int", k.Interno ?? "");
                cmd.Parameters.AddWithValue("$note", k.Note ?? "");
                k.Id = Convert.ToInt64(cmd.ExecuteScalar());
                return k.Id;
            }
        }

        public int ContaClienti()
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM Clienti";
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        public void EliminaCliente(long id)
        {
            lock (_lock)
            {
                using var c = Apri();
                Esegui(c, null, "DELETE FROM Clienti WHERE Id=$id", ("$id", id));
            }
        }

        /// <summary>Storico: un ordine in più per il cliente (chiamato quando l'ordine viene confermato la prima volta).</summary>
        public void RegistraOrdineCliente(long id)
        {
            if (id <= 0) return;
            lock (_lock)
            {
                using var c = Apri();
                Esegui(c, null, "UPDATE Clienti SET Ordini = Ordini + 1, UltimoOrdine = $d WHERE Id = $id",
                       ("$d", DateTime.Now.ToString(FormatoData)), ("$id", id));
            }
        }
    }
}
