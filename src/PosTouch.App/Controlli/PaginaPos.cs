namespace PosTouch.App.Controlli
{
    /// <summary>
    /// Pagina base di tutte le schermate. Il contenuto viene messo dentro una griglia "ospite"
    /// su cui i dialoghi (messaggi, tastierini, calcolo resto…) si aprono come livelli sovrapposti,
    /// come le finestre del PC. Niente finestre Android separate → lo schermo intero non si perde.
    /// </summary>
    public class PaginaPos : ContentPage
    {
        private Grid _ospite;
        private bool _incarto;
        private readonly List<View> _livelli = new List<View>();

        /// <summary>Gestore del tasto indietro del dialogo in cima (impostato dal dialogo stesso).</summary>
        internal Func<bool> IndietroDialogo { get; set; }

        public PaginaPos()
        {
            NavigationPage.SetHasNavigationBar(this, false);
        }

        protected override void OnPropertyChanged(string propertyName = null)
        {
            base.OnPropertyChanged(propertyName);
            if (propertyName != nameof(Content) || _incarto) return;
            if (Content == null || ReferenceEquals(Content, _ospite)) return;

            // Avvolge il contenuto definito nello XAML nella griglia ospite (una sola volta, prima del disegno)
            _incarto = true;
            var originale = Content;
            _ospite = new Grid();
            Content = _ospite;
            _ospite.Add(originale);
            _incarto = false;
        }

        private bool _spunteFatte;

        /// <summary>false per le pagine con un tema proprio (la vendita).</summary>
        protected virtual bool TemaPagina => true;
        private bool _temaApplicato;

        /// <summary>
        /// Colori del tema e spunte toccabili, PRIMA che la pagina vada a schermo (Navigazione.Apri).
        /// Prima si faceva quando la pagina era già visibile: si vedeva disegnata due volte (colori di base, poi del
        /// tema) e il passaggio tra le schermate risultava scattoso.
        /// </summary>
        internal void Prepara()
        {
            if (TemaPagina && !_temaApplicato)
            {
                _temaApplicato = true;
                try { StilePagine.Applica(this); } catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Tema pagina: {ex.Message}"); }
                // contenuto creato dopo (tavoli ridisegnati, elenchi…): stesso tema; le finestre hanno il loro
                DescendantAdded += (s, e) =>
                {
                    try { if (!DentroFinestra(e.Element)) StilePagine.Adatta(e.Element); } catch { }
                };
            }
            if (!_spunteFatte)
            {
                _spunteFatte = true;
                RendiSpunteToccabili(Content);
            }
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            Prepara();   // pagine aperte senza Navigazione.Apri (la prima): come prima
            if (ControllaModifiche && _impronta == null) Dispatcher.Dispatch(SegnaPulito);   // a pagina composta
            Servizi.TastieraSchermo.Cambiata += OnTastiera;
            OnTastiera();
        }

        protected override void OnDisappearing()
        {
            Servizi.TastieraSchermo.Cambiata -= OnTastiera;
            base.OnDisappearing();
        }

        /// <summary>Spazio occupato in basso dalla tastiera a schermo (dp): il contenuto e i dialoghi stanno sopra.</summary>
        protected double SpazioTastiera { get; private set; }

        /// <summary>
        /// true solo per le pagine con campi da scrivere in basso (scheda articolo/categoria, impostazioni…):
        /// la pagina intera si accorcia sopra la tastiera. Le altre (vendita, back office con la ricerca in alto)
        /// non si ridisegnano: ridisegnare liste lunghe a ogni apertura/chiusura della tastiera rallentava.
        /// I dialoghi (nome operatore, IP…) si spostano sempre sopra la tastiera, da soli.
        /// </summary>
        protected virtual bool AccorciaConTastiera => false;

        private void OnTastiera()
        {
            double h = Servizi.TastieraSchermo.Altezza;
            // dialoghi aperti: solo loro salgono sopra la tastiera (la pagina sotto non si ridisegna)
            foreach (var l in _livelli)
                if (Math.Abs(l.Margin.Bottom - h) >= 1) l.Margin = new Thickness(0, 0, 0, h);
            double spazio = AccorciaConTastiera ? h : 0;
            if (Math.Abs(spazio - SpazioTastiera) < 1 || _ospite == null) return;
            SpazioTastiera = spazio;
            _ospite.Margin = new Thickness(0, 0, 0, spazio);   // le ScrollView si accorciano e tengono in vista il campo attivo
            TastieraCambiata();
        }

        /// <summary>Per le pagine con riquadri a misura fissa: ricalcolare l'altezza con <see cref="SpazioTastiera"/>.</summary>
        protected virtual void TastieraCambiata() { }

        /// <summary>
        /// Come le CheckBox del PC (testo dentro la spunta): toccare la scritta accanto a una casella la accende/spegne.
        /// Vale per ogni riga "casella + scritta" (HorizontalStackLayout) della pagina.
        /// </summary>
        internal static void RendiSpunteToccabili(IVisualTreeElement radice)
        {
            if (radice == null) return;
            foreach (var riga in radice.GetVisualTreeDescendants().OfType<HorizontalStackLayout>())
            {
                var casella = riga.Children.OfType<CheckBox>().FirstOrDefault();
                if (casella == null) continue;
                foreach (var scritta in riga.Children.OfType<Label>())
                {
                    if (scritta.GestureRecognizers.OfType<TapGestureRecognizer>().Any()) continue;
                    var tap = new TapGestureRecognizer();
                    tap.Tapped += (s, e) => { if (casella.IsEnabled && casella.IsVisible) casella.IsChecked = !casella.IsChecked; };
                    scritta.GestureRecognizers.Add(tap);
                }
            }
        }

        private static bool DentroFinestra(Element e)
        {
            for (var p = e; p != null; p = p.Parent) if (p is Dialoghi.IFinestra) return true;
            return false;
        }

        internal void AggiungiLivello(View livello)
        {
            if (_ospite == null) return;
            _livelli.Add(livello);
            double h = Servizi.TastieraSchermo.Altezza;
            if (h > 0) livello.Margin = new Thickness(0, 0, 0, h);
            _ospite.Add(livello);
        }

        internal void RimuoviLivello(View livello)
        {
            _livelli.Remove(livello);
            _ospite?.Remove(livello);
        }

        internal bool HaLivelli => _livelli.Count > 0;

        /// <summary>
        /// Velo invisibile per qualche istante: il secondo tocco di un doppio tocco (su OK di un dialogo appena chiuso
        /// o su un tavolo appena aperto) non arriva a quello che c'è sotto (prima poteva battere un articolo).
        /// </summary>
        internal void BloccaTocchi(int millisecondi = 350)
        {
            if (_ospite == null) return;
            try
            {
                var velo = new BoxView { Color = Colors.Transparent };
                velo.GestureRecognizers.Add(new TapGestureRecognizer());
                // prima si programma la rimozione, poi si mette: se la programmazione fallisse il velo non resterebbe per sempre
                Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(millisecondi), () => { try { _ospite.Remove(velo); } catch { } });
                _ospite.Add(velo);
                // rete di sicurezza: un velo rimasto per qualsiasi motivo sparisce comunque
                Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => { try { if (_ospite.Contains(velo)) _ospite.Remove(velo); } catch { } });
            }
            catch { }
        }

        /// <summary>Tasto indietro: prima chiude il dialogo aperto, poi chiede alla pagina (<see cref="Indietro"/>).</summary>
        protected sealed override bool OnBackButtonPressed()
        {
            if (_livelli.Count > 0)
            {
                IndietroDialogo?.Invoke();
                return true;
            }
            return Indietro();
        }

        /// <summary>Comportamento del tasto indietro della pagina (predefinito: torna alla schermata precedente).</summary>
        protected virtual bool Indietro() => base.OnBackButtonPressed();

        // ══════════════ MODIFICHE NON SALVATE ══════════════
        // Le schede (prodotto, categoria, varianti) si fotografano all'apertura: uscendo con qualcosa di cambiato
        // si chiede conferma (prima un ANNULLA o il tasto indietro perdevano tutto senza dire niente).

        private string _impronta;

        /// <summary>true nelle schede che chiedono conferma se si esce con modifiche non salvate.</summary>
        protected virtual bool ControllaModifiche => false;

        /// <summary>Fotografa lo stato attuale come "salvato" (all'apertura e dopo ogni salvataggio).</summary>
        protected void SegnaPulito() => _impronta = Impronta();

        protected virtual bool HaModifiche => _impronta != null && Impronta() != _impronta;

        /// <summary>Chiude la pagina; con modifiche non salvate chiede prima.</summary>
        protected async Task ChiudiControllandoAsync()
        {
            if (HaModifiche && !await Dialoghi.MessaggioBox.Conferma("MODIFICHE NON SALVATE", "Hai fatto delle modifiche che non sono state salvate.\n\nUscire senza salvare?")) return;
            _impronta = null;
            await Servizi.Navigazione.Chiudi(this);
        }

        // testi dei campi, delle etichette e delle spunte della pagina (non dei dialoghi aperti sopra)
        private string Impronta()
        {
            var sb = new System.Text.StringBuilder();
            void Visita(IVisualTreeElement e)
            {
                switch (e)
                {
                    case Entry x: sb.Append('E').Append(x.Text).Append('\u0001'); break;
                    case Editor x: sb.Append('D').Append(x.Text).Append('\u0001'); break;
                    case CheckBox x: sb.Append(x.IsChecked ? '1' : '0'); break;
                    case Switch x: sb.Append(x.IsToggled ? '1' : '0'); break;
                    case Label x: sb.Append('L').Append(x.Text).Append('\u0001'); break;
                    case Button x: sb.Append('B').Append(x.Text).Append('\u0001'); break;
                }
                foreach (var f in e.GetVisualChildren()) Visita(f);
            }
            try
            {
                var radice = _ospite != null && _ospite.Children.Count > 0 ? _ospite.Children[0] as IVisualTreeElement : Content;
                if (radice != null) Visita(radice);
            }
            catch { }
            return sb.ToString();
        }
    }
}
