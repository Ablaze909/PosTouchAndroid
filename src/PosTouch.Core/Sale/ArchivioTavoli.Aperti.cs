using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Modelli;

namespace PosTouch.Core.Sale
{
    public partial class ArchivioTavoli
    {
        /// <summary>
        /// Tavoli aperti con totali e segni per la mappa. Una sola lettura delle righe raggruppate per tavolo
        /// (prima: 5 sottoquery per ogni tavolo, lenta con 50–100 asporto aperti).
        /// </summary>
        public List<TavoloAperto> Aperti() => LeggiAperti(@"
                    WITH agg AS (
                        SELECT TavoloId,
                               SUM(CASE WHEN Tipo IN (0, 1) AND InStorno = 0 THEN CAST(ROUND(Quantita * PrezzoCentesimi) AS INTEGER) + SovrapprezzoCent ELSE 0 END) AS Tot,
                               SUM(CASE WHEN Tipo = 0 AND InStorno = 0 THEN 1 ELSE 0 END) AS Art,
                               MAX(CASE WHEN Tipo = 0 AND Comandata = 0 AND CentroProduzioneId > 0 AND InStorno = 0 THEN 1 ELSE 0 END) AS DaCom,
                               MAX(CASE WHEN InStorno = 1 THEN 1 ELSE 0 END) AS Storni
                        FROM RigheTavolo GROUP BY TavoloId),
                    pm AS (
                        SELECT r.TavoloId, MAX(r.Portata) AS Pm FROM RigheTavolo r
                        WHERE r.Tipo = 4 AND EXISTS (SELECT 1 FROM RigheTavolo p WHERE p.TavoloId = r.TavoloId AND p.Tipo = 0 AND p.InStorno = 0 AND p.Portata = r.Portata)
                        GROUP BY r.TavoloId)
                    SELECT t.Id, t.SalaId, t.Numero, t.DataApertura, t.Preconto, t.PortataCorrente,
                           IFNULL(a.Tot, 0), IFNULL(a.Art, 0), IFNULL(a.DaCom, 0), IFNULL(pm.Pm, 0),
                           IFNULL(t.NomeCliente, ''), IFNULL(a.Storni, 0),
                           IFNULL(t.UltimoOrdine, ''), IFNULL(t.UltimoVai, ''), IFNULL(t.FinePasto, 0),
                           " + ColonneAsporto("t") + @"
                    FROM TavoliAperti t LEFT JOIN agg a ON a.TavoloId = t.Id LEFT JOIN pm ON pm.TavoloId = t.Id");

        /// <summary>Solo per i test: la lettura di prima (sottoquery per tavolo), per confrontare i risultati.</summary>
        public List<TavoloAperto> ApertiPerConfronto() => LeggiAperti(@"
                    SELECT t.Id, t.SalaId, t.Numero, t.DataApertura, t.Preconto, t.PortataCorrente,
                           IFNULL((SELECT SUM(CAST(ROUND(r.Quantita * r.PrezzoCentesimi) AS INTEGER) + r.SovrapprezzoCent) FROM RigheTavolo r
                                   WHERE r.TavoloId = t.Id AND r.Tipo IN (0, 1) AND r.InStorno = 0), 0),
                           (SELECT COUNT(*) FROM RigheTavolo r WHERE r.TavoloId = t.Id AND r.Tipo = 0 AND r.InStorno = 0),
                           EXISTS (SELECT 1 FROM RigheTavolo r WHERE r.TavoloId = t.Id AND r.Tipo = 0 AND r.Comandata = 0 AND r.CentroProduzioneId > 0 AND r.InStorno = 0),
                           IFNULL((SELECT MAX(r.Portata) FROM RigheTavolo r WHERE r.TavoloId = t.Id AND r.Tipo = 4
                                   AND EXISTS (SELECT 1 FROM RigheTavolo p WHERE p.TavoloId = t.Id AND p.Tipo = 0 AND p.InStorno = 0 AND p.Portata = r.Portata)), 0),
                           IFNULL(t.NomeCliente, ''),
                           EXISTS (SELECT 1 FROM RigheTavolo r WHERE r.TavoloId = t.Id AND r.InStorno = 1),
                           IFNULL(t.UltimoOrdine, ''), IFNULL(t.UltimoVai, ''), IFNULL(t.FinePasto, 0),
                           " + ColonneAsporto("t") + @"
                    FROM TavoliAperti t");

        private List<TavoloAperto> LeggiAperti(string sql)
        {
            lock (_lock)
            {
                using var c = Apri();
                using var cmd = c.CreateCommand();
                cmd.CommandText = sql;
                var lista = new List<TavoloAperto>();
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    lista.Add(new TavoloAperto
                    {
                        Id = r.GetInt64(0), SalaId = r.GetInt32(1), Numero = r.GetInt32(2),
                        Apertura = DateTime.TryParse(r.GetString(3), out var d) ? d : DateTime.Now,
                        Preconto = r.GetInt32(4) == 1, PortataCorrente = r.GetInt32(5),
                        TotaleCent = Convert.ToInt32(r.GetInt64(6)), Articoli = r.GetInt32(7), DaComandare = r.GetInt32(8) == 1,
                        PortataMassima = r.GetInt32(9), NomeCliente = r.GetString(10),
                        StorniDaInviare = r.GetInt32(11) == 1,
                        UltimoOrdine = TavoloAperto.LeggiData(r.GetString(12)), UltimoVai = TavoloAperto.LeggiData(r.GetString(13)),
                        FinePasto = r.GetInt32(14) == 1,
                        Asporto = r.GetInt32(1) == Configurazione.ConfigSale.SalaAsporto ? LeggiAsporto(r, 15) : null
                    });
                return lista;
            }
        }

        /// <summary>
        /// All'avvio: tavoli, conti e ordini da asporto rimasti aperti SENZA righe (app chiusa da Android dopo averli aperti).
        /// Restavano "fantasma": il cliente dopo ereditava portata, preconto e tempi; l'asporto occupava fascia e numero.
        /// </summary>
        public int PulisciTavoliVuoti()
        {
            lock (_lock)
            {
                using var c = Apri();
                using var tx = c.BeginTransaction();
                // vuoto = nessun articolo (solo un'intestazione di portata rimasta non conta) e nessuno storno da inviare
                const string vuoti = "SELECT Id FROM TavoliAperti t WHERE NOT EXISTS (SELECT 1 FROM RigheTavolo r WHERE r.TavoloId = t.Id AND (r.Tipo = 0 OR r.InStorno = 1))";
                Esegui(c, tx, $"DELETE FROM AsportoOrdini WHERE Pagato = 0 AND TavoloId IN ({vuoti})");
                int n;
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = $"DELETE FROM TavoliAperti WHERE Id IN ({vuoti})";
                    n = cmd.ExecuteNonQuery();
                }
                tx.Commit();
                if (n > 0) LogManager.Info($"Avvio: tolti {n} tavoli/ordini aperti senza righe");
                return n;
            }
        }
    }
}
