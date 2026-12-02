using PosTouch.Core.Configurazione;
using PosTouch.Core.Dati;
using PosTouch.Core.Diagnostica;

namespace PosTouch.App.Servizi
{
    /// <summary>
    /// Operazioni sui dati del tablet usate dalle Impostazioni: import del pos.db del PC, dati di prova,
    /// controllo delle uscite mancanti, log da condividere. Nessuna grafica: la pagina chiede conferme e mostra esiti.
    /// </summary>
    public static class ManutenzioneDati
    {
        /// <summary>Importa un pos.db (catalogo): restituisce il numero di articoli.</summary>
        public static Task<int> ImportaCatalogoAsync(Stream sorgente, bool conservaModalita = true) => Task.Run(() => ContestoCassa.Catalogo.Importa(sorgente, conservaModalita));

        /// <summary>Motivo per cui ora non si possono caricare i dati di prova (null = si può).</summary>
        /// <summary>
        /// Articoli usati come COPERTO da una sala: non si eliminano (i tavoli resterebbero senza coperto, in silenzio).
        /// null = si può; altrimenti il motivo.
        /// </summary>
        public static string BloccoEliminaCoperto(IEnumerable<int> ids)
        {
            var set = new HashSet<int>(ids);
            var sale = ContestoCassa.Impostazioni.Sale?.Sale?.Where(s => s.CopertoProdottoId > 0 && set.Contains(s.CopertoProdottoId)).Select(s => s.Nome).ToList();
            if (sale == null || sale.Count == 0) return null;
            return $"L'articolo è il COPERTO di: {string.Join(", ", sale)}.\n\nIn 🍽️ SALE E STAMPE scegli un altro coperto (o nessuno) prima di eliminarlo, oppure nascondilo.";
        }

        public static string BloccoDatiProva()
        {
            if (ContestoCassa.Tavoli.Aperti().Any(t => t.Occupato)) return "Ci sono tavoli o conti aperti: incassali prima di caricare i dati di prova.";
            if (!ContestoCassa.Carrello.Vuoto) return "Al banco c'è uno scontrino aperto: chiudilo prima di caricare i dati di prova.";
            return null;
        }

        /// <summary>
        /// 🧪 AZZERA DATI DI PROVA: tavoli, conti, asporto, clienti, sospesi, vendite, turni e movimenti, progressivi.
        /// Prima una copia dei tre archivi in "copie_azzera/&lt;data ora&gt;". Restano catalogo, operatori, impostazioni, stampanti.
        /// Restituisce la cartella della copia.
        /// </summary>
        public static Task<string> AzzeraDatiProvaAsync() => Task.Run(() =>
        {
            string cartella = Path.Combine(ContestoCassa.CartellaDati, "copie_azzera");
            string copia = Path.Combine(cartella, DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            LogManager.Warning("🧪 AZZERA DATI DI PROVA richiesto");
            // si tengono solo le ultime 3 copie (ognuna è una copia completa: prima riempivano la memoria del tablet)
            try
            {
                if (Directory.Exists(cartella))
                    foreach (var vecchia in Directory.GetDirectories(cartella).OrderByDescending(d => d).Skip(2))
                    {
                        Directory.Delete(vecchia, true);
                        LogManager.Info($"Copia AZZERA vecchia eliminata: {Path.GetFileName(vecchia)}");
                    }
            }
            catch (Exception ex) { LogManager.Warning($"Pulizia copie AZZERA: {ex.Message}"); }
            ContestoCassa.Tavoli.AzzeraDatiProva(copia);
            ContestoCassa.Vendite.AzzeraDatiProva(copia);
            ContestoCassa.Operatori.Archivio.AzzeraDatiProva(copia);
            return copia;
        });

        /// <summary>
        /// 🧪 Dati di prova: catalogo d'esempio dentro l'app (catalogo_prova.db) e sale, coperti, portate e uscite adatti.
        /// Stampanti e impostazioni fiscali restano quelle impostate. Restituisce il numero di articoli.
        /// </summary>
        public static async Task<int> CaricaDatiProvaAsync()
        {
            int n;
            using (var s = await FileSystem.OpenAppPackageFileAsync("catalogo_prova.db"))
            using (var copia = new MemoryStream())
            {
                await s.CopyToAsync(copia);
                copia.Position = 0;
                n = await ImportaCatalogoAsync(copia, false);
            }
            var imp = ContestoCassa.Impostazioni.Copia();
            ConfiguraProva(imp, ContestoCassa.Catalogo);
            ContestoCassa.SalvaImpostazioni(imp);
            LogManager.Info($"Dati di prova caricati: {n} articoli");
            return n;
        }

        /// <summary>Sale, coperti, portate e uscite adatti al catalogo di prova (le stampanti restano quelle impostate).</summary>
        internal static void ConfiguraProva(Impostazioni imp, Catalogo cat)
        {
            int coperto = cat.TuttiProdotti.FirstOrDefault(p => p.Descrizione == "COPERTO")?.Id ?? 0;
            int copertoTerrazza = cat.TuttiProdotti.FirstOrDefault(p => p.Descrizione == "COPERTO TERRAZZA")?.Id ?? coperto;
            var s = imp.Sale;
            s.AbilitaSale = true;
            s.AbilitaContiClienti = true;
            s.NumeroSlotContiClienti = 10;
            s.AbilitaComande = true;
            s.AbilitaPortate = true;
            if (s.SeparatoriPortate.Count == 0) s.SeparatoriPortate = new List<string> { "SEGUE", "SEGUE 2", "SEGUE 3" };
            s.Sale = new List<Sala>
            {
                new Sala { Id = 1, Nome = "SALA 1", NumeroTavoli = 10, NumeroIniziale = 1, CopertoProdottoId = coperto },
                new Sala { Id = 2, Nome = "TERRAZZA", NumeroTavoli = 10, NumeroIniziale = 101, CopertoProdottoId = copertoTerrazza }
            };
            imp.PreparaStampe();
            var st = imp.Stampe;
            foreach (var (num, nome) in new[] { (1, "CUCINA"), (2, "BAR"), (3, "PIZZERIA") })
            {
                var u = st.UscitaDa(num);
                if (u == null) st.Uscite.Add(new Uscita { Numero = num, Nome = nome }); else u.Nome = nome;
            }
            st.Normalizza();
        }

        /// <summary>Uscite (centri) usate da categorie e articoli ma non impostate sul tablet: quegli articoli non andrebbero in comanda.</summary>
        public static List<int> UsciteMancanti()
        {
            var imp = ContestoCassa.Impostazioni;
            if (!imp.Sale.AbilitaSale && imp.Stampe?.ComandeDaBanco != true) return new List<int>();
            var noti = (imp.Stampe?.Uscite ?? new()).Select(u => u.Numero).ToHashSet();
            return ContestoCassa.Catalogo.TutteCategorie.Select(c => c.CentroProduzioneId)
                   .Concat(ContestoCassa.Catalogo.TuttiProdotti.Select(p => p.CentroProduzioneId))
                   .Where(id => id > 0 && !noti.Contains(id)).Distinct().OrderBy(id => id).ToList();
        }

        /// <summary>Copia del log pronta da condividere (null = nessun log).</summary>
        public static string CopiaLog()
        {
            LogManager.Svuota();   // le ultime righe in coda finiscono nel file prima di condividerlo
            string percorso = LogManager.Percorso;
            if (percorso == null || !File.Exists(percorso)) return null;
            string copia = Path.Combine(FileSystem.CacheDirectory, $"postouch_log_{DateTime.Now:yyyyMMdd_HHmm}.txt");
            // anche i file ruotati (.3 … .1, dal più vecchio): il problema di ieri spesso è già lì, non nel file corrente
            using (var dest = new FileStream(copia, FileMode.Create, FileAccess.Write))
            {
                foreach (var f in new[] { percorso + ".3", percorso + ".2", percorso + ".1", percorso })
                {
                    if (!File.Exists(f)) continue;
                    try
                    {
                        var intestazione = System.Text.Encoding.UTF8.GetBytes($"\n===== {Path.GetFileName(f)} =====\n");
                        dest.Write(intestazione, 0, intestazione.Length);
                        using var src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        src.CopyTo(dest);
                    }
                    catch (Exception ex) { LogManager.Warning($"Log {f} non copiato: {ex.Message}"); }
                }
            }
            return copia;
        }

        /// <summary>
        /// 💾 Copia del log nella cartella Download del dispositivo (si prende col cavo USB o col file manager).
        /// Restituisce il nome del file salvato.
        /// </summary>
        public static string SalvaLogInDownload()
        {
            var copia = CopiaLog();
            if (copia == null) return null;
            string nome = Path.GetFileName(copia);
#if ANDROID
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                var resolver = Android.App.Application.Context.ContentResolver;
                var valori = new Android.Content.ContentValues();
                valori.Put(Android.Provider.MediaStore.IMediaColumns.DisplayName, nome);
                valori.Put(Android.Provider.MediaStore.IMediaColumns.MimeType, "text/plain");
                valori.Put(Android.Provider.MediaStore.IMediaColumns.RelativePath, Android.OS.Environment.DirectoryDownloads);
                var uri = resolver.Insert(Android.Provider.MediaStore.Downloads.ExternalContentUri, valori)
                          ?? throw new IOException("La cartella Download non è disponibile.");
                using var dest = resolver.OpenOutputStream(uri) ?? throw new IOException("Impossibile scrivere nella cartella Download.");
                using var src = File.OpenRead(copia);
                src.CopyTo(dest);
                return nome;
            }
#pragma warning disable CS0618
            string cartella = Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDownloads)?.AbsolutePath
                              ?? throw new IOException("La cartella Download non è disponibile.");
#pragma warning restore CS0618
            File.Copy(copia, Path.Combine(cartella, nome), true);
            return nome;
#else
            return nome;
#endif
        }

        /// <summary>⏱ Ultime righe dei tempi (sale, asporto, aperture pagine) per vederle a schermo e fotografarle.</summary>
        public static List<string> RigheTempi(int max = 30)
        {
            LogManager.Svuota();
            string percorso = LogManager.Percorso;
            var righe = new List<string>();
            if (percorso == null) return righe;
            foreach (var f in new[] { percorso + ".1", percorso })
            {
                if (!File.Exists(f)) continue;
                try
                {
                    using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var r = new StreamReader(fs);
                    string l;
                    while ((l = r.ReadLine()) != null) if (l.Contains("⏱")) righe.Add(l);
                }
                catch { }
            }
            return righe.Skip(Math.Max(0, righe.Count - max)).ToList();
        }
    }
}
