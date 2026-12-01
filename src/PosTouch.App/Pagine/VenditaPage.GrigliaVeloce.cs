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

        private void MostraArticoliVeloce(List<Prodotto> articoli)
        {
            // la griglia classica si svuota: i suoi tasti non restano in memoria
            if (ScrollArticoli.IsVisible) ScrollArticoli.IsVisible = false;
            if (GrigliaArticoli.Children.Count > 0) GrigliaArticoli.Children.Clear();
            if (_cacheTasti.Count > 0) _cacheTasti.Clear();

            PreparaGrigliaVeloce();
            if (!ListaArticoli.IsVisible) ListaArticoli.IsVisible = true;
            ListaArticoli.ItemsSource = articoli;   // lista nuova: si ricollegano solo i tasti visibili (prezzi del listino attuale)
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
            }
            if (_misuraVeloce == (_latoTasto, _perRiga) && ListaArticoli.ItemTemplate != null) return;
            _misuraVeloce = (_latoTasto, _perRiga);
            if (_layoutVeloce.Span != _perRiga) _layoutVeloce.Span = _perRiga;
            double lato = _latoTasto;
            ListaArticoli.ItemTemplate = new DataTemplate(() => CreaCellaVeloce(lato));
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
                if (tasto.BindingContext is not Prodotto p) return;
                var testo = Ui.ColoreSicuro(p.ColoreTesto, "#FFFFFF");
                descrizione.Text = p.Descrizione;
                descrizione.TextColor = testo;
                descrizione.FontSize = Math.Clamp(p.DimensioneFontTasto, 8, 20) * Math.Clamp(lato / 100, 0.9, 1.3);
                prezzo.Text = p.PrezzoDisplayListino(Carrello.Listino);
                prezzo.TextColor = testo;
                tasto.BackgroundColor = Ui.ColoreSicuro(p.Colore, "#4CAF50");
            };
            Tocco(tasto, async () =>
            {
                // il tasto viene riusato scorrendo: vale l'articolo collegato ADESSO
                if (tasto.BindingContext is not Prodotto p) return;
                if (_modalitaModifica) await Navigazione.Apri(this, () => new ProdottoPage(p, p.CategoriaId));
                else await AggiungiProdottoAsync(p);
            });
            return tasto;
        }
    }
}
