using PosTouch.App.Controlli;
using PosTouch.App.Servizi;
using PosTouch.Core.Modelli;

namespace PosTouch.App.Pagine
{
    /// <summary>
    /// ⚡ Griglia articoli veloce: una CollectionView a griglia costruisce solo i tasti che si vedono (una trentina)
    /// e li riusa scorrendo. Con categorie grandi la prima apertura non costruisce più 50–200 tasti e la memoria non cresce.
    /// Spenta (Impostazioni) = griglia classica con tutti i tasti (VenditaPage.Catalogo.cs).
    /// </summary>
    public partial class VenditaPage
    {
        private bool GrigliaVeloceAttiva => Cfg.GrigliaArticoliVeloce;

        private int _perRiga = 4;                       // tasti per riga (calcolato in OnSizeAllocated)
        private (double lato, int perRiga) _misuraVeloce = (-1, -1);
        private GridItemsLayout _layoutVeloce;
        private bool _scorriVeloceInCima;
        /// <summary>Sempre la STESSA lista: cambiando categoria se ne cambia il contenuto e Android riusa i tasti già costruiti
        /// (con una lista nuova li buttava e li rifaceva: 1,3–1,9 s a ogni categoria nella 0.39.0).</summary>
        private readonly Controlli.ListaRicaricabile<TastoVeloce> _articoliVeloci = new();

        /// <summary>
        /// Cartellino del tasto: articolo e prezzo già calcolato per il listino in uso. Ogni ricarica ne crea di nuovi, così
        /// il tasto riusato si riscrive SEMPRE (con l'articolo nudo, cambiando solo il listino restava il prezzo vecchio).
        /// </summary>
        private sealed class TastoVeloce
        {
            public TastoVeloce(Prodotto p, int listino) { Articolo = p; Prezzo = p.PrezzoDisplayListino(listino); }
            public Prodotto Articolo { get; }
            public string Prezzo { get; }
        }
        private int[] _idMostrati = Array.Empty<int>();
        private (int catalogo, int impostazioni, int listino) _versioneMostrataVeloce = (-1, -1, -1);

        private void MostraArticoliVeloce(List<Prodotto> articoli)
        {
            // la griglia classica si svuota: i suoi tasti non restano in memoria
            if (ScrollArticoli.IsVisible) ScrollArticoli.IsVisible = false;
            if (GrigliaArticoli.Children.Count > 0) GrigliaArticoli.Children.Clear();
            if (_cacheTasti.Count > 0) _cacheTasti.Clear();

            PreparaGrigliaVeloce();
            if (!ListaArticoli.IsVisible) ListaArticoli.IsVisible = true;
            if (!ReferenceEquals(ListaArticoli.ItemsSource, _articoliVeloci)) ListaArticoli.ItemsSource = _articoliVeloci;

            // stessi articoli, stesso listino e catalogo (es. rientro in vendita sulla stessa categoria): niente da rifare
            var versione = (ContestoCassa.Catalogo.Versione, ContestoCassa.VersioneImpostazioni, Carrello.Listino);
            var id = articoli.Select(a => a.Id).ToArray();
            if (versione == _versioneMostrataVeloce && id.AsSpan().SequenceEqual(_idMostrati)) { _scorriVeloceInCima = false; return; }
            int listino = Carrello.Listino;
            _articoliVeloci.Ricarica(articoli.Select(a => new TastoVeloce(a, listino)));   // i tasti già costruiti si ricollegano ai cartellini nuovi
            // segnati DOPO la ricarica: se fallisce, al prossimo giro si riprova (prima la griglia restava vecchia)
            _versioneMostrataVeloce = versione;
            _idMostrati = id;
            if (_scorriVeloceInCima && articoli.Count > 0)
            {
                _scorriVeloceInCima = false;
                try { ListaArticoli.ScrollTo(0, position: ScrollToPosition.Start, animate: false); } catch { }
            }
        }

        /// <summary>Categoria cambiata: la griglia riparte dall'alto (dopo aver messo i tasti nuovi).</summary>
        private void ScorriVeloceInCima() => _scorriVeloceInCima = true;

        /// <summary>Colonne e modello dei tasti: si rifanno solo se cambiano misura dei tasti o colonne.</summary>
        private void PreparaGrigliaVeloce()
        {
            if (_layoutVeloce == null)
            {
                _layoutVeloce = new GridItemsLayout(_perRiga, ItemsLayoutOrientation.Vertical) { HorizontalItemSpacing = 0, VerticalItemSpacing = 0 };
                ListaArticoli.ItemsLayout = _layoutVeloce;
                ListaArticoli.HandlerChanged += (s, e) => ConfiguraRiciclo();
                ConfiguraRiciclo();
            }
            if (_misuraVeloce == (_latoTasto, _perRiga) && ListaArticoli.ItemTemplate != null) return;
            _misuraVeloce = (_latoTasto, _perRiga);
            _versioneMostrataVeloce = (-1, -1, -1);   // tasti di misura nuova: tutti da ricollegare
            if (_layoutVeloce.Span != _perRiga) _layoutVeloce.Span = _perRiga;
            double lato = _latoTasto;
            ListaArticoli.ItemTemplate = new DataTemplate(() => CreaCellaVeloce(lato));
        }

        /// <summary>
        /// Android tiene da parte al massimo 5 tasti per tipo quando la lista cambia: gli altri li butta e poi li ricostruisce.
        /// Se ne tengono fino a 120 (una schermata piena), senza animazioni di cambio (dissolvenze inutili e lente).
        /// </summary>
        private void ConfiguraRiciclo()
        {
#if ANDROID
            try
            {
                if (ListaArticoli.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
                {
                    var pool = rv.GetRecycledViewPool();
                    for (int tipo = 0; tipo < 128; tipo++) pool.SetMaxRecycledViews(tipo, 120);
                    rv.SetItemAnimator(null);
                }
            }
            catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Griglia veloce: riciclo tasti non impostato ({ex.Message})"); }
#endif
        }

        /// <summary>Stesso aspetto del tasto classico (CreaTastoArticolo): i dati si mettono quando il tasto viene collegato.</summary>
        private View CreaCellaVeloce(double lato)
        {
            var descrizione = new Label
            {
                FontAttributes = FontAttributes.Bold,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.WordWrap,
                MaxLines = 3,
                Margin = new Thickness(4)
            };
            var prezzo = new Label
            {
                FontSize = 14, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center,
                BackgroundColor = Ui.C("#40000000"), Padding = new Thickness(4, 2)
            };
            var griglia = new Grid { RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) } };
            griglia.Add(descrizione, 0, 0);
            griglia.Add(prezzo, 0, 1);

            var tasto = new Border
            {
                WidthRequest = lato,
                HeightRequest = lato,
                Margin = new Thickness(3),
                StrokeThickness = 0,
                HorizontalOptions = LayoutOptions.Center,
                Content = griglia
            };
            tasto.BindingContextChanged += (s, e) =>
            {
                if (tasto.BindingContext is not TastoVeloce t) return;
                var p = t.Articolo;
                var testo = Ui.ColoreSicuro(p.ColoreTesto, "#FFFFFF");
                descrizione.Text = p.Descrizione;
                descrizione.TextColor = testo;
                descrizione.FontSize = Math.Clamp(p.DimensioneFontTasto, 8, 20) * Math.Clamp(lato / 100, 0.9, 1.3);
                prezzo.Text = t.Prezzo;
                prezzo.TextColor = testo;
                tasto.BackgroundColor = Ui.ColoreSicuro(p.Colore, "#4CAF50");
            };
            Tocco(tasto, async () =>
            {
                // il tasto viene riusato scorrendo: vale l'articolo collegato ADESSO
                if (tasto.BindingContext is not TastoVeloce t) return;
                var p = t.Articolo;
                if (_modalitaModifica) await Navigazione.Apri(this, () => new ProdottoPage(p, p.CategoriaId));
                else await AggiungiProdottoAsync(p);
            });
            return tasto;
        }
    }
}
