using System;
using System.IO;
using Microsoft.Data.Sqlite;
using PosTouch.Core.Diagnostica;

namespace PosTouch.Core.Dati
{
    /// <summary>
    /// 🧪 Azzeramento dei dati di prova (solo fase di test): prima una copia completa del file (VACUUM INTO),
    /// poi tutte le cancellazioni in UNA transazione (o tutto o niente). Catalogo, operatori e impostazioni non si toccano.
    /// </summary>
    public static class AzzeraDati
    {
        public static void Esegui(SqliteConnection c, string copia, string nomeArchivio, params string[] comandi)
        {
            if (!string.IsNullOrEmpty(copia))
            {
                Directory.CreateDirectory(copia);
                string dest = Path.Combine(copia, nomeArchivio);
                if (File.Exists(dest)) File.Delete(dest);
                using var v = c.CreateCommand();
                v.CommandText = "VACUUM INTO $f";
                v.Parameters.AddWithValue("$f", dest);
                v.ExecuteNonQuery();
            }
            using var tx = c.BeginTransaction();
            foreach (var sql in comandi)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
            // contatori AUTOINCREMENT (gli Id ripartono da 1): la tabella esiste solo se serve
            using (var s = c.CreateCommand())
            {
                s.Transaction = tx;
                s.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name='sqlite_sequence'";
                if (Convert.ToInt32(s.ExecuteScalar()) > 0) { s.CommandText = "DELETE FROM sqlite_sequence"; s.ExecuteNonQuery(); }
            }
            tx.Commit();
            LogManager.Warning($"🧪 AZZERA DATI DI PROVA: {nomeArchivio} svuotato" + (string.IsNullOrEmpty(copia) ? "" : $" (copia in {copia})"));
        }
    }

    public partial class ArchivioVendite
    {
        /// <summary>🧪 Svuota vendite, righe, conti e progressivo dei conti.</summary>
        public void AzzeraDatiProva(string copia)
        {
            lock (_lock)
            {
                using var c = Apri();
                AzzeraDati.Esegui(c, copia, "vendite.db",
                    "DELETE FROM RigheVendita", "DELETE FROM Vendite", "DELETE FROM ContiRighe", "DELETE FROM Conti",
                    "UPDATE Progressivi SET ProgressivoConto = 0, UltimoAggiornamento = NULL");
            }
        }
    }

    public partial class ArchivioOperatori
    {
        /// <summary>🧪 Svuota turni e movimenti di cassa (incassi operatori). Gli operatori restano.</summary>
        public void AzzeraDatiProva(string copia)
        {
            lock (_lock)
            {
                using var c = Apri();
                AzzeraDati.Esegui(c, copia, "operatori.db", "DELETE FROM MovimentiCassa", "DELETE FROM Turni");
            }
        }
    }
}

namespace PosTouch.Core.Sale
{
    public partial class ArchivioTavoli
    {
        /// <summary>🧪 Svuota tavoli, coda stampe, storni, asporto, clienti, sospesi e azzera i progressivi (comanda, eliminacode, asporto).</summary>
        public void AzzeraDatiProva(string copia)
        {
            lock (_lock)
            {
                using var c = Apri();
                PosTouch.Core.Dati.AzzeraDati.Esegui(c, copia, "tavoli.db",
                    "DELETE FROM RigheTavolo", "DELETE FROM TavoliAperti", "DELETE FROM CodaStampa", "DELETE FROM Storni",
                    "DELETE FROM AsportoOrdini", "DELETE FROM Clienti", "DELETE FROM SospesiFattorini",
                    "UPDATE ProgressivoComanda SET Numero = 0, Data = ''", "UPDATE EliminacodeProgressivo SET Numero = 0, Data = ''",
                    "UPDATE AsportoProgressivo SET Numero = 0, Data = ''");
            }
        }
    }
}
