using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace PosTouch.Core.Sale
{
    public partial class ArchivioTavoli
    {
        /// <summary>
        /// Controllo veloce di tutto il file (PRAGMA quick_check): null = a posto. Senza il blocco dell'archivio
        /// (in WAL la lettura non ferma le scritture): si fa dietro le quinte dopo l'avvio.
        /// </summary>
        public string Problema()
        {
            using var c = Apri();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check";
            string r = cmd.ExecuteScalar() as string;
            return string.Equals(r, "ok", StringComparison.OrdinalIgnoreCase) ? null : (r ?? "risposta vuota");
        }

        // ══════════════ documento (scontrino o conto) in corso sul tavolo ══════════════
        // Scrittura veloce (NORMAL): non rallenta il pagamento e resiste all'app chiusa da Android;
        // la chiusura del tavolo pagato, subito dopo, è un salvataggio sicuro che porta su memoria anche questo.

        public void SegnaDocumentoInCorso(long tavoloId, DocumentoInCorso d)
        {
            lock (_lock)
            {
                using var c = Apri();
                Esegui(c, null, "UPDATE TavoliAperti SET DocumentoInCorso = $d WHERE Id = $t", ("$d", d?.Scrivi() ?? ""), ("$t", tavoloId));
            }
        }

        public void TogliDocumentoInCorso(long tavoloId) => SegnaDocumentoInCorso(tavoloId, null);

        public DocumentoInCorso LeggiDocumentoInCorso(long tavoloId)
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT DocumentoInCorso FROM TavoliAperti WHERE Id = $t";
                cmd.Parameters.AddWithValue("$t", tavoloId);
                return DocumentoInCorso.Leggi(cmd.ExecuteScalar() as string);
            }
        }

        /// <summary>UNISCI: errore se uno dei tavoli ha un documento uscito o in corso (controllo PRIMA di toccare qualcosa).</summary>
        public void ControllaUnibili(IEnumerable<long> tavoli)
        {
            lock (_lock)
            {
                using var c = Apri();
                foreach (long id in tavoli)
                    if (NomeConDocumento(c, null, id) is string n)
                        throw new InvalidOperationException($"Il tavolo {n} ha già uno scontrino o un conto USCITO (o forse uscito) ma non è chiuso.\n\nAprilo e chiudilo prima di unirlo.");
            }
        }

        /// <summary>
        /// Tavolo con un documento uscito (o forse uscito) ma non chiuso: UNISCI lo cancellerebbe insieme al suo avviso,
        /// e al tavolo di arrivo si rifarebbe lo scontrino degli stessi articoli.
        /// </summary>
        private static string NomeConDocumento(SqliteConnection c, SqliteTransaction tx, long tavoloId)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT Numero FROM TavoliAperti WHERE Id = $t AND (IFNULL(DocumentoEmesso,'') <> '' OR IFNULL(DocumentoInCorso,'') <> '')";
            cmd.Parameters.AddWithValue("$t", tavoloId);
            var n = cmd.ExecuteScalar();
            return n == null || n is DBNull ? null : Convert.ToString(n);
        }
    }
}
