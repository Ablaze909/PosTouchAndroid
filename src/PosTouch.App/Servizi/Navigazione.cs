namespace PosTouch.App.Servizi
{
    /// <summary>
    /// Apertura/chiusura delle schermate con protezione dal doppio tocco:
    /// un tocco ripetuto mentre una schermata si sta aprendo non ne apre una seconda.
    /// </summary>
    public static class Navigazione
    {
        private static bool _occupato;

        /// <summary>Restituisce false se la navigazione non è avvenuta (un'altra era in corso o errore).</summary>
        public static Task<bool> Apri(Page da, Func<Page> crea) => Esegui(async () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var pagina = crea();
            long creata = sw.ElapsedMilliseconds;
            (pagina as Controlli.PaginaPos)?.Prepara();   // tema pronto prima di andare a schermo: un solo disegno
            long tema = sw.ElapsedMilliseconds - creata;
            if (pagina is ContentPage cp) Controlli.Comparsa.Entra(cp.Content);
            await da.Navigation.PushAsync(pagina, animated: false);
            (pagina as Controlli.PaginaPos)?.BloccaTocchi();   // il 2° tocco (es. sul tavolo) non batte un articolo sulla pagina nuova
            // tempi di apertura nel log (IMPOSTAZIONI → CONDIVIDI LOG): per trovare le schermate lente sul dispositivo vero
            PosTouch.Core.Diagnostica.LogManager.Info($"⏱ APRI {pagina.GetType().Name}: {sw.ElapsedMilliseconds} ms (costruzione {creata}, tema {tema}, a schermo {sw.ElapsedMilliseconds - creata - tema})");
        });

        /// <summary>Restituisce false se la pagina non è stata chiusa (un'altra navigazione era in corso o errore).</summary>
        public static Task<bool> Chiudi(Page pagina) => Esegui(async () =>
        {
            var nav = pagina.Navigation;
            // la pagina sotto ricompare morbida
            var stack = nav.NavigationStack;
            if (stack.Count >= 2 && stack[stack.Count - 2] is ContentPage sotto) Controlli.Comparsa.Entra(sotto.Content);
            await nav.PopAsync(animated: false);
            (nav.NavigationStack.LastOrDefault() as Controlli.PaginaPos)?.BloccaTocchi();
        });

        /// <summary>Torna alla schermata iniziale (launcher), chiudendo tutte le pagine aperte.</summary>
        public static Task<bool> TornaAllInizio(Page pagina) => Esegui(() => pagina.Navigation.PopToRootAsync(animated: false));

        private static async Task<bool> Esegui(Func<Task> azione)
        {
            if (_occupato) return false;
            _occupato = true;
            try { await azione(); return true; }
            catch (Exception ex)
            {
                // prima solo nel log: toccavi il tasto e non succedeva nulla, senza capire perché
                PosTouch.Core.Diagnostica.LogManager.Error($"Navigazione: {ex}");
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try { await PosTouch.App.Dialoghi.MessaggioBox.Errore("PAGINA NON APERTA", $"La schermata non si è aperta:\n{ex.Message}\n\nRiprova; se si ripete riavvia l'app."); }
                    catch { }
                });
                return false;
            }
            finally { _occupato = false; }
        }
    }
}
