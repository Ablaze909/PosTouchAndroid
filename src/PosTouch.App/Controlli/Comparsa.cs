namespace PosTouch.App.Controlli
{
    /// <summary>
    /// Comparsa morbida (0,12 s) di pagine e finestre: su processori base il disegno di una schermata si vedeva a pezzi;
    /// con la dissolvenza si percepisce come un passaggio unico. Non rallenta: parte mentre la schermata si disegna.
    /// Con le animazioni di Android spente o interrotte resta comunque visibile entro 0,4 s.
    /// </summary>
    public static class Comparsa
    {
        public const uint Durata = 120;

        /// <summary>Da chiamare PRIMA di mettere a video l'elemento: parte trasparente e sale al primo disegno.</summary>
        public static void Entra(VisualElement v)
        {
            if (v == null) return;
            try
            {
                v.Opacity = 0;
                var d = v.Dispatcher ?? Application.Current?.Dispatcher;
                if (d == null) { v.Opacity = 1; return; }
                d.Dispatch(() => { try { _ = v.FadeTo(1, Durata, Easing.CubicOut); } catch { v.Opacity = 1; } });
                d.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => v.Opacity = 1);
            }
            catch { v.Opacity = 1; }
        }
    }
}
