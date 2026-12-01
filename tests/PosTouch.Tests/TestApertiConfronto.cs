using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>
    /// Lettura dei tavoli aperti (mappa): la query nuova (righe raggruppate) deve dare ESATTAMENTE gli stessi valori
    /// della lettura di prima (sottoquery per tavolo) su tavoli, conti e asporto con righe di ogni tipo.
    /// </summary>
    public static class TestApertiConfronto
    {
        public static void Esegui()
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var a = new ArchivioTavoli(dir);
                var rnd = new Random(42);
                var tipi = new[] { TipoRiga.Prodotto, TipoRiga.Prodotto, TipoRiga.Prodotto, TipoRiga.Sconto, TipoRiga.Portata, TipoRiga.Variante, TipoRiga.Separatore };
                for (int n = 1; n <= 60; n++)
                {
                    int sala = n <= 30 ? 1 : n <= 40 ? ConfigSale.SalaConti : ConfigSale.SalaAsporto;
                    var t = a.ApriTavolo(sala, n, sala == 1 ? null : $"CLIENTE {n}");
                    t.PortataCorrente = rnd.Next(0, 3);
                    t.Preconto = rnd.Next(4) == 0;
                    if (sala == ConfigSale.SalaAsporto)
                        t.Asporto = new DatiAsporto { Consegna = n % 2 == 0, Orario = DateTime.Today.AddHours(19).AddMinutes(15 * (n % 8)), Nome = $"CLIENTE {n}", Completo = true };
                    if (n % 10 == 0) { a.Salva(t, new List<RigaScontrino>()); continue; }   // tavolo aperto vuoto
                    var righe = new List<RigaScontrino>();
                    int quante = rnd.Next(1, 25);
                    for (int i = 0; i < quante; i++)
                    {
                        var tipo = tipi[rnd.Next(tipi.Length)];
                        righe.Add(new RigaScontrino
                        {
                            Tipo = tipo, ProdottoId = tipo == TipoRiga.Prodotto ? rnd.Next(1, 50) : null,
                            Descrizione = $"R{i}", Quantita = tipo == TipoRiga.Portata ? 0 : rnd.Next(1, 4) + (rnd.Next(5) == 0 ? 0.5m : 0m),
                            PrezzoCentesimi = tipo == TipoRiga.Sconto ? -rnd.Next(50, 300) : rnd.Next(0, 2000),
                            SovrapprezzoCent = rnd.Next(4) == 0 ? rnd.Next(0, 150) : 0,
                            CentroProduzioneId = rnd.Next(0, 3), Portata = rnd.Next(0, 3), Comandata = rnd.Next(2) == 0
                        });
                    }
                    var storni = rnd.Next(3) == 0
                        ? new[] { new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = 1, Descrizione = "STORNATO", Quantita = 1, PrezzoCentesimi = 500, CentroProduzioneId = 1 } }
                        : null;
                    a.Salva(t, righe, storniPendenti: storni);
                    if (t.Asporto != null) a.SalvaAsporto(t);
                }

                var nuova = a.Aperti().OrderBy(x => x.Id).ToList();
                var vecchia = a.ApertiPerConfronto().OrderBy(x => x.Id).ToList();
                Uguale(vecchia.Count, nuova.Count, "stessi tavoli aperti");
                int diversi = 0;
                string primo = null;
                for (int i = 0; i < Math.Min(nuova.Count, vecchia.Count); i++)
                {
                    var x = nuova[i]; var y = vecchia[i];
                    string f(TavoloAperto z) => $"{z.Id}|{z.SalaId}|{z.Numero}|{z.Preconto}|{z.PortataCorrente}|{z.TotaleCent}|{z.Articoli}|{z.DaComandare}|" +
                                                $"{z.PortataMassima}|{z.NomeCliente}|{z.StorniDaInviare}|{z.UltimoOrdine}|{z.UltimoVai}|{z.FinePasto}|" +
                                                $"{z.Asporto?.Consegna}|{z.Asporto?.Orario}|{z.Asporto?.Nome}|{z.Asporto?.Completo}";
                    if (f(x) != f(y)) { diversi++; primo ??= $"nuova {f(x)} / prima {f(y)}"; }
                }
                Ok(diversi == 0, $"lettura nuova identica alla vecchia su {nuova.Count} tavoli" + (primo != null ? $" — diverso: {primo}" : ""));
                Ok(nuova.Any(x => x.StorniDaInviare) && nuova.Any(x => x.DaComandare) && nuova.Any(x => x.PortataMassima > 0) && nuova.Any(x => x.Articoli == 0),
                   "il confronto copre storni, da comandare, portate e tavoli vuoti");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
