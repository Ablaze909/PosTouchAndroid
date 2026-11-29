using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PosTouch.Core.Dati;
using PosTouch.Core.Modelli;
using PosTouch.Core.Stampa;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>Correzioni della revisione del 28/11/2026 (conto accorpato, fattorini senza PIN).</summary>
    public static class TestCorrezioni
    {
        public static void Esegui()
        {
            // conto accorpato: due mezze porzioni non diventano una riga da 1 con un totale diverso dal prezzo
            RigaScontrino M(decimal q) => new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = 7, Descrizione = "MOZZARELLA", Quantita = q, PrezzoCentesimi = 799 };
            var mezze = new List<RigaScontrino> { M(0.5m), M(0.5m) };
            string conto = System.Text.Encoding.Latin1.GetString(LayoutConto.Crea(mezze, 1, "PROVA", "", "", true, DateTime.Now));
            Ok(conto.Split('\n').Count(r => r.Contains("MOZZARELLA")) == 2, "quantità decimali non accorpate sul conto");
            var intere = new List<RigaScontrino> { M(1), M(2) };
            string conto2 = System.Text.Encoding.Latin1.GetString(LayoutConto.Crea(intere, 1, "PROVA", "", "", true, DateTime.Now));
            Ok(conto2.Split('\n').Count(r => r.Contains("MOZZARELLA")) == 1, "quantità intere accorpate come prima");

            // stampe per sala: una sala aggiunta dopo (senza pagina) usa la pagina del banco, non la vecchia "Base"
            var cs = new PosTouch.Core.Configurazione.ConfigStampe { ImpostazioniPerSala = true };
            var banco = cs.PaginaDi(PosTouch.Core.Configurazione.ConfigStampe.SalaBanco);
            Ok(ReferenceEquals(cs.Di(5), banco), "sala senza pagina: stampe del banco");
            Ok(ReferenceEquals(cs.Di(PosTouch.Core.Configurazione.ConfigStampe.SalaBanco), banco), "banco: la sua pagina");

            // variazione asporto: con i dati del cliente fuori dalla comanda, un nuovo nome non è una variazione
            var a1 = new PosTouch.Core.Sale.DatiAsporto { Nome = "ROSSI", Orario = new DateTime(2026, 11, 29, 20, 0, 0) };
            var a2 = new PosTouch.Core.Sale.DatiAsporto { Nome = "BIANCHI", Orario = a1.Orario };
            Ok(PosTouch.Core.Sale.SessioneTavolo.Differenze(a1, a2, conCliente: false).Count == 0, "cliente fuori comanda: nessuna VARIAZIONE");
            Ok(PosTouch.Core.Sale.SessioneTavolo.Differenze(a1, a2).Contains("NUOVO CLIENTE"), "cliente in comanda: NUOVO CLIENTE");

            // reparti per modalità: di default ovunque, spunte indipendenti
            var cat = new Categoria();
            Ok(cat.VisibileIn(ModoVendita.Banco) && cat.VisibileIn(ModoVendita.Tavoli) && cat.VisibileIn(ModoVendita.Asporto), "categoria nuova: visibile ovunque");
            cat.UsaBanco = false;
            Ok(!cat.VisibileIn(ModoVendita.Banco) && cat.VisibileIn(ModoVendita.Asporto), "tolta dal banco: resta all'asporto");
        }

        public static void EseguiDb()
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_corr_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var arch = new ArchivioOperatori(dir);
                bool Rifiuta(Action a) { try { a(); return false; } catch (ArgumentException) { return true; } }
                var f = new Operatore { Nome = "GINO", Permessi = new HashSet<Permesso> { Permesso.Fattorino } };
                Ok(Rifiuta(() => arch.Salva(f, null)), "con i turni accesi il PIN resta obbligatorio");
                arch.Salva(f, null, senzaTurni: true);
                Ok(f.Id > 0, "turni spenti: fattorino senza PIN e senza amministratore");
                Ok(arch.TrovaPerPin("") == null && arch.TrovaPerPin("0000") == null, "un operatore senza PIN non entra con nessun PIN");
                f.Amministratore = true;
                Ok(Rifiuta(() => arch.Salva(f, null, senzaTurni: true)), "amministratore senza PIN rifiutato");
                Ok(Rifiuta(() => arch.Salva(new Operatore { Nome = "CAPO", Amministratore = true }, null, senzaTurni: true)), "nuovo amministratore senza PIN rifiutato");

                // import dal PC: le spunte "usa in" della categoria (che il PC non ha) restano
                string dirCat = Path.Combine(dir, "cat"); Directory.CreateDirectory(dirCat);
                var catalogo = new Catalogo(dirCat);
                var gestione = new GestioneCatalogo(catalogo);
                gestione.SalvaCategoria(new Categoria { Nome = "BAR", RepartoFiscale = 1, AliquotaIVA = 22, Colore = "#2196F3", UsaTavoli = false, UsaAsporto = false });
                int idBar = catalogo.TutteCategorie.First().Id;
                gestione.SalvaProdotto(new Prodotto { Descrizione = "CAFFE", PrezzoCentesimi = 100, CategoriaId = idBar });
                Ok(!catalogo.TutteCategorie.First().UsaTavoli && catalogo.TutteCategorie.First().UsaBanco, "spunte salvate e rilette");
                string pc = Path.Combine(dir, "pc.db");
                using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={pc};Pooling=False"))
                {
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $@"CREATE TABLE Categorie (Id INTEGER PRIMARY KEY, Nome TEXT, RepartoFiscale INTEGER, AliquotaIVA INTEGER, Colore TEXT, Ordine INTEGER, Attiva INTEGER);
                                         CREATE TABLE Prodotti (Id INTEGER PRIMARY KEY, Descrizione TEXT, PrezzoCentesimi INTEGER, CategoriaId INTEGER);
                                         INSERT INTO Categorie VALUES ({idBar}, 'BAR', 1, 22, '#2196F3', 1, 1), ({idBar + 1}, 'PIZZE', 1, 10, '#FF0000', 2, 1);
                                         INSERT INTO Prodotti VALUES (1, 'CAFFE', 100, {idBar}), (2, 'MARGHERITA', 600, {idBar + 1});";
                    cmd.ExecuteNonQuery();
                }
                using (var filePc = File.OpenRead(pc)) catalogo.Importa(filePc);
                var barDopo = catalogo.TutteCategorie.First(c => c.Id == idBar);
                var pizze = catalogo.TutteCategorie.First(c => c.Id == idBar + 1);
                Ok(barDopo.UsaBanco && !barDopo.UsaTavoli && !barDopo.UsaAsporto, "import dal PC: le spunte del BAR restano");
                Ok(pizze.UsaBanco && pizze.UsaTavoli && pizze.UsaAsporto, "categoria nuova dal PC: visibile ovunque");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }
}
