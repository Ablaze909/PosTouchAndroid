using PosTouch.App.Controlli;

namespace PosTouch.App.Dialoghi
{
    /// <summary>
    /// Dialogo come le finestre ShowDialog() del PC: sfondo scuro semitrasparente sopra la schermata,
    /// riquadro al centro, risultato restituito con <see cref="Risultato"/>.
    /// Viene mostrato come livello dentro la pagina (non come finestra Android separata),
    /// così lo schermo intero resta attivo.
    /// </summary>
    /// <summary>Segna le finestre (il tema delle pagine non le tocca: hanno il loro).</summary>
    public interface IFinestra { }

    public abstract class DialogoBase<T> : ContentView, IFinestra
    {
        private readonly TaskCompletionSource<T> _tcs = new TaskCompletionSource<T>();
        private bool _chiuso;
        internal PaginaPos Pagina { get; set; }
        internal Action AllaChiusura { get; set; }

        protected DialogoBase()
        {
            BackgroundColor = Color.FromArgb("#99000000");
            HorizontalOptions = LayoutOptions.Fill;
            VerticalOptions = LayoutOptions.Fill;
            // i tocchi sullo sfondo scuro non devono arrivare alla schermata sotto
            GestureRecognizers.Add(new TapGestureRecognizer());
            // stile comune anche per le finestre costruite alla vecchia maniera (colori del tema)
            DescendantAdded += (s, e) => { try { StileFinestre.Adatta(e.Element); } catch { } };
        }

        public Task<T> Risultato => _tcs.Task;

        /// <summary>Valore restituito se il dialogo non si apre (già aperto, nessuna pagina): "annullato", non una scelta.</summary>
        protected internal virtual T ValoreAnnullato => default;

        /// <summary>Quanto aspettare che ci sia una pagina su cui mostrarsi (cambio pagina in corso).</summary>
        protected internal virtual int AttesaPaginaMs => 2000;

        /// <summary>Chiusura come ANNULLA decisa da fuori (pagina sotto sparita).</summary>
        internal void AnnullaDaFuori() => Chiudi(ValoreAnnullato);

        protected void Chiudi(T valore)
        {
            if (_chiuso) return;
            _chiuso = true;
            AllaChiusura?.Invoke();
            _tcs.TrySetResult(valore);
        }

        /// <summary>Tasto indietro di Android = ANNULLA.</summary>
        public virtual void Indietro() => Chiudi(default);

        /// <summary>
        /// true (default): un secondo dialogo dello stesso tipo mentre questo è aperto viene ignorato (doppio tocco).
        /// I messaggi (MessaggioBox) mettono false: non vanno MAI persi, si sovrappongono.
        /// </summary>
        public virtual bool UnicoPerTipo => true;

        private View _riquadro;
        private double _larghezza, _altezza;

        /// <summary>
        /// Misure di progetto del riquadro (quelle del PC). Se lo schermo è più piccolo
        /// il riquadro si restringe per restare sempre tutto visibile.
        /// </summary>
        protected void Dimensiona(View riquadro, double larghezza, double altezza = -1)
        {
            _riquadro = riquadro;
            _larghezza = larghezza;
            _altezza = altezza;
            if (riquadro is Border scheda) StileFinestre.StileScheda(scheda);   // scheda del tema (anche per le finestre vecchie)
            // misura giusta già al primo disegno (prima: grande come sul PC e poi ristretto → "si ingrandiva e si riduceva")
            var (w, h) = SpazioDisponibile();
            riquadro.WidthRequest = w > 0 ? Math.Min(larghezza, w - 24) : larghezza;
            if (altezza > 0) riquadro.HeightRequest = h > 0 ? Math.Min(altezza, h - 24) : altezza;
            else if (h > 0) riquadro.MaximumHeightRequest = h - 24;
        }

        /// <summary>Spazio della finestra (dp) meno la tastiera a schermo, se aperta; (0,0) se non si sa ancora.</summary>
        private static (double w, double h) SpazioDisponibile()
        {
            try
            {
                var f = Application.Current?.Windows.FirstOrDefault();
                if (f == null || f.Width <= 0 || f.Height <= 0) return (0, 0);
                return (f.Width, f.Height - Servizi.TastieraSchermo.Altezza);
            }
            catch { return (0, 0); }
        }

        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);
            if (_riquadro == null || width <= 0 || height <= 0) return;
            // si riassegna solo se cambia davvero: niente ridisegni inutili
            double w = Math.Min(_larghezza, width - 24);
            if (Math.Abs(_riquadro.WidthRequest - w) > 0.5) _riquadro.WidthRequest = w;
            if (_altezza > 0)
            {
                double h = Math.Min(_altezza, height - 24);
                if (Math.Abs(_riquadro.HeightRequest - h) > 0.5) _riquadro.HeightRequest = h;
            }
            else if (Math.Abs(_riquadro.MaximumHeightRequest - (height - 24)) > 0.5) _riquadro.MaximumHeightRequest = height - 24;
        }
    }

    public static class Dialogo
    {
        private static readonly List<Type> _aperti = new List<Type>();

        /// <summary>Quante finestre sono state aperte finora (per i tempi dei tocchi: quelli con una finestra in mezzo non contano).</summary>
        public static int Mostrati { get; private set; }

        /// <summary>Pagina attualmente in primo piano (dove aprire il dialogo).</summary>
        private static PaginaPos PaginaAttiva()
        {
            var finestra = Application.Current?.Windows.FirstOrDefault()?.Page;
            if (finestra == null) return null;
            var nav = finestra.Navigation;
            Page cima = nav.ModalStack.LastOrDefault() ?? nav.NavigationStack.LastOrDefault() ?? finestra;
            if (cima is NavigationPage np) cima = np.CurrentPage;
            return cima as PaginaPos;
        }

        /// <summary>
        /// Mostra il dialogo e attende la risposta. Un secondo dialogo dello stesso tipo chiesto
        /// mentre uno è già aperto (es. doppio tocco su TOTALE) viene ignorato.
        /// </summary>
        public static async Task<T> Mostra<T>(DialogoBase<T> dialogo)
        {
            Mostrati++;
            var pagina = PaginaAttiva();
            // nel mezzo di un cambio pagina può non esserci ancora una pagina: si aspetta un poco (prima la risposta era "NO")
            for (long i = 0; pagina == null && i < dialogo.AttesaPaginaMs / 100; i++) { await Task.Delay(100); pagina = PaginaAttiva(); }
            var tipo = dialogo.GetType();
            if (pagina == null) { PosTouch.Core.Diagnostica.LogManager.Error($"Dialogo {tipo.Name} non mostrato: nessuna pagina"); dialogo.AnnullaDaFuori(); return dialogo.ValoreAnnullato; }
            // doppio tocco: il secondo dialogo uguale è "annullato" (prima per le scelte valeva la PRIMA voce, es. il primo fattorino)
            if (dialogo.UnicoPerTipo && _aperti.Contains(tipo)) { dialogo.AnnullaDaFuori(); return dialogo.ValoreAnnullato; }   // chiuso subito: i suoi timer si fermano

            _aperti.Add(tipo);
            var indietroPrecedente = pagina.IndietroDialogo;
            dialogo.Pagina = pagina;
            Func<bool> indietroQuesto = null;
            indietroQuesto = () => { dialogo.Indietro(); return true; };
            pagina.IndietroDialogo = indietroQuesto;
            dialogo.AllaChiusura = () =>
            {
                pagina.RimuoviLivello(dialogo);
                pagina.BloccaTocchi(300);   // il 2° tocco di un doppio tocco su OK non cade sulla pagina sotto
                // ripristina il tasto indietro solo se questo era il dialogo in cima
                if (pagina.IndietroDialogo == indietroQuesto) pagina.IndietroDialogo = indietroPrecedente;
            };
            // pagina chiusa sotto il dialogo (es. avviso arrivato mentre si apriva un tavolo): il dialogo non si vedrebbe
            // più e non finirebbe mai (e quell'avviso non tornava fino al riavvio) → si chiude come "annullato"
            EventHandler sparita = null;
            sparita = (s, e) => pagina.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(600), () =>
            {
                try
                {
                    if (dialogo.Risultato.IsCompleted) return;
                    var stack = pagina.Navigation?.NavigationStack;
                    bool ancoraLi = stack != null && stack.Contains(pagina) || pagina.Navigation?.ModalStack?.Contains(pagina) == true;
                    if (!ancoraLi || pagina.Parent == null)
                    {
                        PosTouch.Core.Diagnostica.LogManager.Warning($"Dialogo {tipo.Name}: pagina chiusa, dialogo annullato");
                        dialogo.AnnullaDaFuori();
                    }
                }
                catch { }
            });
            // tastiera aperta su un campo della pagina (es. barcode in SOSPESI): la finestra finiva schiacciata sopra la tastiera
            // e il primo tocco andava perso a chiuderla → prima si chiude la tastiera e si toglie il campo attivo
            try
            {
                foreach (var campo in pagina.GetVisualTreeDescendants().OfType<InputView>().Where(x => x.IsFocused).ToList())
                {
                    campo.Unfocus();
                    _ = campo.HideSoftInputAsync(System.Threading.CancellationToken.None);
                }
            }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Chiusura tastiera: {ex.Message}"); }
            try
            {
                pagina.Disappearing += sparita;
                Comparsa.Entra(dialogo);   // dissolvenza breve: il disegno della finestra non si vede a pezzi
                pagina.AggiungiLivello(dialogo);
                return await dialogo.Risultato;
            }
            catch (Exception ex)
            {
                // il dialogo non si è potuto mostrare: niente tipo "bloccato" per tutta la sessione né attesa infinita
                PosTouch.Core.Diagnostica.LogManager.Error($"Dialogo {tipo.Name}: {ex}");
                if (pagina.IndietroDialogo == indietroQuesto) pagina.IndietroDialogo = indietroPrecedente;
                try { pagina.RimuoviLivello(dialogo); } catch { }
                return dialogo.ValoreAnnullato;
            }
            finally
            {
                pagina.Disappearing -= sparita;
                _aperti.Remove(tipo);
            }
        }
    }
}
