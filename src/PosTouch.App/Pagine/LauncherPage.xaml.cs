using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;

namespace PosTouch.App.Pagine
{
    /// <summary>Schermata iniziale, come LauncherDialog del PC.</summary>
    public partial class LauncherPage : PaginaPos
    {
        private readonly IDispatcherTimer _orologio;

        public LauncherPage()
        {
            InitializeComponent();
            Versione.Text = $"POS Touch Android v{AppInfo.Current.VersionString} (build {AppInfo.Current.BuildString})";
            _orologio = Dispatcher.CreateTimer();
            _orologio.Interval = TimeSpan.FromSeconds(1);
            _orologio.Tick += (s, e) => AggiornaOra();
        }

        /// <summary>Le carte si ridimensionano con lo schermo (riferimento 1280×800 come il PC).</summary>
        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);
            if (width <= 0 || height <= 0) return;
            double scala = Math.Clamp(Math.Min(width / 1280, height / 800), 0.7, 1.4);
            foreach (var carta in GrigliaTasti.Children.OfType<Border>())
            {
                carta.WidthRequest = 210 * scala;
                carta.HeightRequest = 150 * scala;
                carta.Margin = new Thickness(10 * scala);
            }
            GrigliaTasti.Margin = new Thickness(0, 0, 60 * scala, 0);
            Titolo.Margin = new Thickness(80 * scala, 0, 0, 0);
            NomePuntoVendita.FontSize = 52 * scala;
            SottotitoloPuntoVendita.FontSize = 22 * scala;
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            var cfg = ContestoCassa.Impostazioni;
            NomePuntoVendita.Text = string.IsNullOrWhiteSpace(cfg.NomePuntoVendita) ? "POS Touch" : cfg.NomePuntoVendita;
            SottotitoloPuntoVendita.Text = cfg.SottotitoloPuntoVendita ?? "";
            AggiornaOra();
            _orologio.Start();
            if (!_deviazioniControllate) { _deviazioniControllate = true; Dispatcher.Dispatch(async () => await ControllaDeviazioniAsync()); }
            if (!_venditaPreparata) { _venditaPreparata = true; Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(800), PreparaVendita); }
            if (ContestoCassa.AvvisiAvvio.Count > 0)
            {
                var avvisi = ContestoCassa.AvvisiAvvio.ToList();
                ContestoCassa.AvvisiAvvio.Clear();
                Dispatcher.Dispatch(async () => { foreach (var a in avvisi) await PosTouch.App.Dialoghi.MessaggioBox.Avviso("⚠️ ATTENZIONE", a); });
            }
        }

        private static bool _deviazioniControllate;
        private static bool _venditaPreparata;

        /// <summary>
        /// Schermata di vendita costruita (anche le viste Android) mentre si guarda la pagina iniziale:
        /// il primo VENDITA non aspetta più ~2,5 s. Se non riesce, si costruisce come prima al primo tocco.
        /// </summary>
        private void PreparaVendita()
        {
            try
            {
                if (Navigation.NavigationStack.LastOrDefault() != this || Handler?.MauiContext == null) return;   // si è già andati altrove
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var v = ContestoCassa.PaginaVendita;
                v.Prepara();
                if (v.Handler == null) Microsoft.Maui.Platform.ElementExtensions.ToPlatform(v, Handler.MauiContext);
                PosTouch.Core.Diagnostica.LogManager.Info($"⏱ VENDITA preparata all'avvio: {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Vendita non preparata all'avvio: {ex.Message}"); }
        }

        /// <summary>ControllaDeviazioniSalvate del PC: all'avvio chiede se le stampanti deviate funzionano di nuovo.</summary>
        private static async Task ControllaDeviazioniAsync()
        {
            try
            {
                var dev = ContestoCassa.Spooler.Deviazioni();
                if (dev.Count == 0) return;
                string lista = string.Join("\n", dev.Select(d => $"• {d.NomeOrigine} → {d.NomeDestinazione} (dal {d.Attivata:dd/MM HH:mm})"));
                bool ok = await MessaggioBox.Domanda("🔀 DEVIAZIONI STAMPANTI — CONTROLLO AVVIO",
                    $"Nella sessione precedente erano attive queste deviazioni:\n\n{lista}\n\nLe stampanti funzionano correttamente?\n\n" +
                    "• SÌ → tolgo le deviazioni (stampa normale)\n• NO → le lascio attive");
                if (ok) ContestoCassa.Spooler.RimuoviDeviazioni();
            }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Error($"Controllo deviazioni: {ex.Message}"); }
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            _orologio.Stop();
        }

        private void AggiornaOra() => OraData.Text = DateTime.Now.ToString("dddd dd/MM/yyyy  HH:mm");

        private async void OnVendita(object sender, TappedEventArgs e)
        {
            // gestione operatori: PIN all'apertura del turno (una volta), poi si vende
            if (!await Turni.AssicuraTurnoAsync()) return;
            await Navigazione.Apri(this, () => ContestoCassa.PaginaVendita);
        }

        private async void OnBackOffice(object sender, TappedEventArgs e)
        {
            if (await Accesso.VerificaPinAsync("BACK OFFICE", PosTouch.Core.Modelli.Permesso.BackOffice)) await Navigazione.Apri(this, () => new BackOfficePage());
        }

        private async void OnStatistiche(object sender, TappedEventArgs e)
            => await MessaggioBox.Info("📊 STATISTICHE", "Le statistiche arriveranno nella prossima versione.\n\nGli incassi del giorno sono in Funzioni Cassa → INCASSI DI OGGI IN CASSA (in vendita: 💰 FUNZIONI).");

        private async void OnDocumenti(object sender, TappedEventArgs e)
            => await MessaggioBox.Info("📄 DOCUMENTI", "L'elenco documenti (ristampe, annulli, resi) arriverà nella prossima versione.");

        private async void OnFunzioniCassa(object sender, TappedEventArgs e) => await FunzioniCassaBox.Mostra();

        private async void OnImpostazioni(object sender, TappedEventArgs e)
        {
            if (await Accesso.VerificaPinAsync("IMPOSTAZIONI")) await Navigazione.Apri(this, () => new ImpostazioniPage());
        }

        protected override bool Indietro()
        {
            OnEsci(this, null);
            return true;
        }

        private async void OnEsci(object sender, TappedEventArgs e)
        {
            if (!await MessaggioBox.Domanda("ESCI", "Chiudere POS Touch?")) return;
            // uscita dalla porta: si riordinano gli archivi (niente viene cancellato), di solito pochi secondi (al massimo circa un minuto).
            // Se l'app si chiude in un altro modo questa volta si salta, e si rifà alla prossima uscita.
            try
            {
                await AttesaBox.Durante("OTTIMIZZAZIONE ARCHIVI", "Un momento, l'app si chiude da sola…", async () =>
                {
                    // prima le stampe in invio: chiusa a metà, una comanda già uscita ripartirebbe alla riapertura
                    ContestoCassa.Spooler?.Pausa();   // nessun giro nuovo mentre si riordinano gli archivi
                    // un invio può durare fino a circa 30 s (attesa della stampante, collegamento, stato): si aspetta fino a 40 s
                    for (int i = 0; i < 200 && ContestoCassa.Spooler?.InVolo == true; i++) await Task.Delay(200);
                    var lavoro = Task.Run(() =>
                    {
                        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();   // rilascia i collegamenti rimasti aperti
                        PosTouch.Core.Dati.Compattazione.Esegui(ContestoCassa.CartellaDati);
                    });
                    await Task.WhenAny(lavoro, Task.Delay(TimeSpan.FromSeconds(60)));   // mai bloccati sull'uscita
                });
            }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Error($"Ottimizzazione all'uscita: {ex.Message}"); }
            PosTouch.Core.Diagnostica.LogManager.Svuota();
#if ANDROID
            // chiusura vera: con il solo Quit Android tiene vivo il processo e alla riapertura lo spooler restava in pausa
            // (comande in coda senza uscire e senza avvisi)
            Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
#else
            Application.Current?.Quit();
#endif
        }
    }
}
