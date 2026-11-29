using System.IO.Compression;
using Microsoft.Data.Sqlite;

namespace PosTouch.App.Servizi
{
    /// <summary>
    /// Pagina "POS TOUCH NON PUÒ AVVIARSI": prima l'unica via era cancellare i dati dell'app (e perdere tutto).
    /// Qui si manda una copia dei dati all'assistenza, oppure si mettono da parte (rinominati, NON cancellati) solo i file rovinati.
    /// </summary>
    public static class RecuperoAvvio
    {
        private static string Cartella => FileSystem.AppDataDirectory;

        private static Page Pagina => Application.Current?.Windows.Count > 0 ? Application.Current.Windows[0].Page : null;

        /// <summary>Zip di database, impostazioni e log, condiviso con il menu di Android (mail, WhatsApp, Drive…).</summary>
        public static async Task CondividiCopiaAsync()
        {
            string zip = Path.Combine(FileSystem.CacheDirectory, $"postouch-dati-{DateTime.Now:yyyyMMdd-HHmm}.zip");
            await Task.Run(() =>
            {
                if (File.Exists(zip)) File.Delete(zip);
                using var z = ZipFile.Open(zip, ZipArchiveMode.Create);
                foreach (var f in Directory.EnumerateFiles(Cartella, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        // copia prima: un file aperto (wal) non si legge direttamente
                        string tmp = Path.Combine(FileSystem.CacheDirectory, "copia.tmp");
                        File.Copy(f, tmp, overwrite: true);
                        z.CreateEntryFromFile(tmp, Path.GetRelativePath(Cartella, f));
                        File.Delete(tmp);
                    }
                    catch { }
                }
            });
            await Share.Default.RequestAsync(new ShareFileRequest { Title = "Dati POS Touch", File = new ShareFile(zip) });
        }

        /// <summary>Controlla ogni archivio .db; quelli rovinati vengono rinominati ".rotto-data" (recuperabili dall'assistenza).</summary>
        public static async Task MettiDaParteAsync()
        {
            var p = Pagina;
            if (p == null) return;
            var rotti = await Task.Run(TrovaRotti);
            if (rotti.Count == 0)
            {
                await p.DisplayAlert("NESSUN FILE ROVINATO", "Gli archivi risultano integri: il problema è un altro (es. memoria piena).\nInvia una copia dei dati all'assistenza.", "OK");
                return;
            }
            string elenco = string.Join("\n", rotti.Select(Path.GetFileName));
            if (!await p.DisplayAlert("METTI DA PARTE", $"Archivi rovinati:\n{elenco}\n\nVerranno messi da parte (NON cancellati) e la cassa ripartirà con questi archivi VUOTI " +
                                                         "(es. vendite.db = storico vendite, tavoli.db = tavoli aperti e coda stampe).\n\nPrima conviene inviare una copia all'assistenza.\n\nProcedere?", "PROCEDI", "ANNULLA"))
                return;
            if (!await p.DisplayAlert("CONFERMA", "Sicuro? Lo scontrino fiscale resta sul registratore; qui si perde solo la vista di quei dati.", "SÌ, PROCEDI", "NO")) return;
            SqliteConnection.ClearAllPools();
            string suff = $".rotto-{DateTime.Now:yyyyMMdd-HHmmss}";
            foreach (var db in rotti)
                foreach (var f in new[] { db, db + "-wal", db + "-shm" })
                    try { if (File.Exists(f)) File.Move(f, f + suff, overwrite: true); } catch { }
            try { PosTouch.Core.Diagnostica.LogManager.Error($"AVVIO: messi da parte {elenco.Replace('\n', ' ')}"); PosTouch.Core.Diagnostica.LogManager.Svuota(); } catch { }
            await p.DisplayAlert("FATTO", "Chiudi l'app (anche dalle app recenti) e riaprila.", "OK");
        }

        private static List<string> TrovaRotti()
        {
            var r = new List<string>();
            foreach (var db in Directory.EnumerateFiles(Cartella, "*.db"))
            {
                try
                {
                    using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
                    c.Open();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "PRAGMA quick_check";
                    if (!string.Equals(cmd.ExecuteScalar() as string, "ok", StringComparison.OrdinalIgnoreCase)) r.Add(db);
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 11 || ex.SqliteErrorCode == 26) { r.Add(db); }
                catch { }   // altri errori (file occupato): il file non si tocca
            }
            return r;
        }
    }
}
