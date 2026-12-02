using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Modelli;

namespace PosTouch.App.Pagine
{
    /// <summary>Copia di ProdottoDialogTouch del PC (campi della fase 1).</summary>
    public partial class ProdottoPage : PaginaPos
    {
        /// <summary>Campi da scrivere anche in basso: la pagina si accorcia sopra la tastiera.</summary>
        protected override bool AccorciaConTastiera => true;

        private readonly Prodotto _p;
        private readonly List<Categoria> _categorie;

        /// <param name="esistente">null = nuovo prodotto</param>
        /// <param name="categoriaId">categoria proposta per un nuovo prodotto</param>
        private List<PosTouch.Core.Configurazione.Uscita> _centri = new();

        // un valore diverso (dal PC: 7-8 gusti, "KG", "hg") si aggiunge all'elenco: salvando non deve cambiare da solo
        private readonly List<string> Unita = new() { "Kg", "Etto", "g" };
        private readonly List<int> Gusti = new() { 2, 3, 4, 5, 6, 7, 8 };
        private static readonly List<string> Politiche = new() { "Prezzo del gusto più caro", "Media dei gusti", "Prezzo fisso dell'articolo" };

        private bool _breveAccorciata;   // nome vecchio oltre 21 caratteri accorciato all'apertura

        public ProdottoPage(Prodotto esistente, int categoriaId)
        {
            InitializeComponent();
            _categorie = ContestoCassa.Catalogo.TutteCategorie.ToList();
            var catProposta = _categorie.FirstOrDefault(c => c.Id == categoriaId);

            _p = esistente == null
                ? new Prodotto { CategoriaId = categoriaId, Colore = catProposta?.Colore ?? "#4CAF50", ColoreTesto = "#FFFFFF", DimensioneFontTasto = 12 }
                : new Prodotto
                {
                    Id = esistente.Id, Codice = esistente.Codice, Barcode = esistente.Barcode, Descrizione = esistente.Descrizione, DescrizioneLunga = esistente.DescrizioneLunga,
                    PrezzoCentesimi = esistente.PrezzoCentesimi, CostoCentesimi = esistente.CostoCentesimi, CategoriaId = esistente.CategoriaId,
                    Colore = esistente.Colore, ColoreTesto = esistente.ColoreTesto, DimensioneFontTasto = esistente.DimensioneFontTasto,
                    IsPreferito = esistente.IsPreferito, Attivo = esistente.Attivo, CentroProduzioneId = esistente.CentroProduzioneId,
                    VenditaAPeso = esistente.VenditaAPeso, UnitaPeso = esistente.UnitaPeso, IsCodiceBilancia = esistente.IsCodiceBilancia,
                    IsCombinazione = esistente.IsCombinazione, NumeroGusti = esistente.NumeroGusti, PoliticaPrezzo = esistente.PoliticaPrezzo,
                    VariantiProporzionali = esistente.VariantiProporzionali, IsCoperto = esistente.IsCoperto,
                    Prezzo2Centesimi = esistente.Prezzo2Centesimi, Prezzo3Centesimi = esistente.Prezzo3Centesimi, Prezzo4Centesimi = esistente.Prezzo4Centesimi,
                    // copia: le modifiche nella pagina non toccano il catalogo finché non si salva
                    BarcodeAggiuntivi = esistente.BarcodeAggiuntivi.Select(b => new BarcodeConfezione { Barcode = b.Barcode, Pezzi = b.Pezzi }).ToList()
                };

            Titolo.Text = esistente == null ? "➕ NUOVO PRODOTTO" : "✏️ MODIFICA PRODOTTO";
            PannelloAttivo.IsVisible = BtnElimina.IsVisible = esistente != null;
            SwAttivo.IsToggled = _p.Attivo;

            // tipo articolo
            ImpostaTipo(_p.IsCombinazione ? TipoArticolo.Combinazione : _p.VenditaAPeso ? TipoArticolo.Peso : _p.IsCoperto ? TipoArticolo.Coperto : TipoArticolo.Standard);
            SceltaUnita.Voci = Unita;
            int iu = Unita.FindIndex(u => string.Equals(u, _p.UnitaPeso, StringComparison.OrdinalIgnoreCase));
            if (iu < 0 && !string.IsNullOrWhiteSpace(_p.UnitaPeso)) { Unita.Add(_p.UnitaPeso); iu = Unita.Count - 1; SceltaUnita.Voci = Unita; }
            SceltaUnita.Indice = Math.Max(0, iu);
            ChkBilancia.IsChecked = _p.IsCodiceBilancia;
            SceltaGusti.Voci = Gusti.Select(g => $"{g} gusti").ToList();
            if (_p.IsCombinazione && _p.NumeroGusti > 0 && !Gusti.Contains(_p.NumeroGusti)) { Gusti.Add(_p.NumeroGusti); Gusti.Sort(); SceltaGusti.Voci = Gusti.Select(g => $"{g} gusti").ToList(); }
            SceltaGusti.Indice = Math.Max(0, Gusti.IndexOf(_p.NumeroGusti));
            SceltaPolitica.Voci = Politiche;
            SceltaPolitica.Indice = Math.Clamp(_p.PoliticaPrezzo, 0, 2);
            ChkProporzionali.IsChecked = _p.VariantiProporzionali;
            AggiornaRiepilogoTipo();

            // centro comande: come la categoria / nessuna stampa / centro specifico
            _centri = CategoriaPage.UsciteConAttuale(_p.CentroProduzioneId);
            SceltaCentro.Voci = new[] { "📂 Come la categoria", "🚫 Nessuna stampa" }.Concat(_centri.Select(c => c.Nome)).ToList();
            int ic = _centri.FindIndex(c => c.Numero == _p.CentroProduzioneId);
            SceltaCentro.Indice = _p.CentroProduzioneId < 0 ? 1 : ic >= 0 ? ic + 2 : 0;
            SceltaCategoria.Voci = _categorie.Select(c => c.Nome).ToList();
            SceltaCategoria.Indice = _categorie.FindIndex(c => c.Id == _p.CategoriaId);
            // lunga uguale alla breve: campo vuoto (si ricompila da sola al salvataggio)
            string lunga = string.Equals(_p.DescrizioneLunga, _p.Descrizione, StringComparison.OrdinalIgnoreCase) ? "" : _p.DescrizioneLunga;
            string breve = _p.Descrizione ?? "";
            if (breve.Length > Prodotto.MaxBreve && string.IsNullOrWhiteSpace(lunga))
            {
                // articolo vecchio (es. dal PC) col nome più lungo di 21: il campo lo taglierebbe senza dirlo e il nome
                // completo andrebbe perso al primo salvataggio. Il nome intero passa nella descrizione lunga.
                lunga = PosTouch.Core.Vendita.ServizioVendita.TagliaAParola(breve, Prodotto.MaxLunga);
            }
            CampoDescrizioneLunga.Text = lunga;
            // nome vecchio più lungo di 21: accorciato a parola intera, e lo si dice sopra il campo (si controlla prima di salvare)
            bool accorciata = breve.Length > Prodotto.MaxBreve;
            CampoDescrizione.Text = accorciata ? PosTouch.Core.Vendita.ServizioVendita.TagliaAParola(breve, Prodotto.MaxBreve) : breve;
            _breveAccorciata = accorciata;   // dopo aver scritto il campo: la sua modifica non deve togliere l'avviso
            CampoBarcode.Text = _p.Barcode;
            DisegnaBarcode();
            ChkPreferito.IsChecked = _p.IsPreferito;
            Aggiorna();
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            if (string.IsNullOrEmpty(_p.Descrizione)) CampoDescrizione.Focus();
        }

        private void OnAnteprima(object sender, EventArgs e)
        {
            // nome accorciato all'apertura e poi corretto a mano: via l'avviso
            if (_breveAccorciata && sender == CampoDescrizione) _breveAccorciata = false;
            Aggiorna();
        }

        private void Aggiorna()
        {
            AggiornaListini();
            bool haPrezzo = _p.PrezzoCentesimi > 0 || _p.Id > 0;
            TestoPrezzo.Text = haPrezzo ? $"{_p.PrezzoEuro:N2}" : "Tocca per digitare";
            TestoPrezzo.TextColor = StilePagine.TestoValore(haPrezzo);
            TestoCosto.Text = _p.CostoCentesimi > 0 ? $"{_p.CostoEuro:N2}" : "Per margini";
            TestoCosto.TextColor = StilePagine.TestoValore(_p.CostoCentesimi > 0);
            TestoMargine.Text = _p.CostoCentesimi > 0
                ? $"💎 Margine: € {_p.MargineEuro:N2}  ({(_p.PrezzoCentesimi > 0 ? _p.MargineEuro / _p.PrezzoEuro * 100 : 0):0}%)"
                : "💎 Margine: -- €";

            TestoColore.Text = _p.Colore;
            AnteprimaColore.BackgroundColor = Ui.ColoreSicuro(_p.Colore, "#4CAF50");

            Evidenzia(BtnBianco, _p.ColoreTesto == "#FFFFFF");
            Evidenzia(BtnNero, _p.ColoreTesto == "#000000");
            Evidenzia(BtnGiallo, _p.ColoreTesto == "#FFFF00");
            Evidenzia(BtnAltro, _p.ColoreTesto is not ("#FFFFFF" or "#000000" or "#FFFF00"));
            Evidenzia(BtnFont10, _p.DimensioneFontTasto == 10);
            Evidenzia(BtnFont12, _p.DimensioneFontTasto == 12);
            Evidenzia(BtnFont14, _p.DimensioneFontTasto == 14);
            Evidenzia(BtnFont16, _p.DimensioneFontTasto == 16);

            var testo = Ui.ColoreSicuro(_p.ColoreTesto, "#FFFFFF");
            Anteprima.BackgroundColor = Ui.ColoreSicuro(_p.Colore, "#4CAF50");
            AnteprimaNome.TextColor = AnteprimaPrezzo.TextColor = testo;
            AnteprimaNome.FontSize = _p.DimensioneFontTasto;
            AnteprimaNome.Text = string.IsNullOrWhiteSpace(CampoDescrizione.Text) ? "PRODOTTO" : CampoDescrizione.Text.ToUpperInvariant();
            EtichettaBreve.Text = $"Descrizione breve * ({(CampoDescrizione.Text ?? "").Length}/{Prodotto.MaxBreve})" + (_breveAccorciata ? "  ⚠️ accorciata: controlla" : "");
            AnteprimaPrezzo.Text = $"€ {_p.PrezzoEuro:F2}".Replace('.', ',');
        }

        private static void Evidenzia(Button b, bool attivo) => StilePagine.Evidenzia(b, attivo);   // colori del tema

        private void OnAttivoCambiato(object sender, ToggledEventArgs e)
        {
            TestoAttivo.Text = e.Value ? "ATTIVO" : "NASCOSTO";
            TestoAttivo.TextColor = Ui.C(e.Value ? "#4CAF50" : "#F44336");
        }

        private async void OnPrezzo(object sender, TappedEventArgs e)
        {
            var v = await TastierinoPrezzo.ChiediEuro("💶 PREZZO VENDITA", _p.PrezzoCentesimi > 0 ? _p.PrezzoEuro : null);
            if (v == null) return;
            _p.PrezzoCentesimi = (int)Math.Round(v.Value * 100, MidpointRounding.AwayFromZero);
            Aggiorna();
        }

        private async void OnCosto(object sender, TappedEventArgs e)
        {
            var v = await TastierinoPrezzo.ChiediEuro("💰 COSTO ACQUISTO", _p.CostoCentesimi > 0 ? _p.CostoEuro : null);
            if (v == null) return;
            _p.CostoCentesimi = (int)Math.Round(v.Value * 100, MidpointRounding.AwayFromZero);
            Aggiorna();
        }

        private async void OnTastieraBarcode(object sender, EventArgs e)
        {
            await Ui.ChiudiTastieraAsync(this);
            string b = await TastierinoPrezzo.ChiediCodice("📦 BARCODE / EAN", CampoBarcode.Text);
            if (b != null) CampoBarcode.Text = b;
        }

        private async void OnColore(object sender, TappedEventArgs e)
        {
            int i = await SceltaBox.Colori("Colore bottone", SceltaBox.Tavolozza);
            if (i < 0) return;
            _p.Colore = SceltaBox.Tavolozza[i];
            Aggiorna();
        }

        private void OnColoreTestoBianco(object sender, EventArgs e) { _p.ColoreTesto = "#FFFFFF"; Aggiorna(); }
        private void OnColoreTestoNero(object sender, EventArgs e) { _p.ColoreTesto = "#000000"; Aggiorna(); }
        private void OnColoreTestoGiallo(object sender, EventArgs e) { _p.ColoreTesto = "#FFFF00"; Aggiorna(); }

        private async void OnColoreTestoAltro(object sender, EventArgs e)
        {
            int i = await SceltaBox.Colori("Colore testo tasto", SceltaBox.Tavolozza);
            if (i < 0) return;
            _p.ColoreTesto = SceltaBox.Tavolozza[i];
            Aggiorna();
        }

        private void OnFont10(object sender, EventArgs e) { _p.DimensioneFontTasto = 10; Aggiorna(); }
        private void OnFont12(object sender, EventArgs e) { _p.DimensioneFontTasto = 12; Aggiorna(); }
        private void OnFont14(object sender, EventArgs e) { _p.DimensioneFontTasto = 14; Aggiorna(); }
        private void OnFont16(object sender, EventArgs e) { _p.DimensioneFontTasto = 16; Aggiorna(); }

        private bool _salvataggio;

        /// <summary>SALVA protetto dal doppio tocco (un secondo INSERT creerebbe un duplicato).</summary>
        private async void OnSalva(object sender, EventArgs e)
        {
            if (_salvataggio) return;
            _salvataggio = true;
            try
            {
                await Ui.ChiudiTastieraAsync(this);   // a tastiera aperta l'ultima parola scritta poteva non arrivare (es. barcode)
                await SalvaAsync();
            }
            finally { _salvataggio = false; }
        }

        private async Task SalvaAsync()
        {
            if (string.IsNullOrWhiteSpace(CampoDescrizione.Text))
            {
                await MessaggioBox.Avviso("CAMPO OBBLIGATORIO", "Inserire la descrizione.");
                return;
            }
            var cat = SceltaCategoria.Indice >= 0 ? _categorie[SceltaCategoria.Indice] : null;
            if (cat == null)
            {
                await MessaggioBox.Avviso("CAMPO OBBLIGATORIO", "Scegliere la categoria.");
                return;
            }
            if (_p.PrezzoCentesimi == 0 && !await MessaggioBox.Domanda("PREZZO ZERO",
                    "Il prezzo è € 0,00.\n\nIn vendita verrà chiesto il prezzo ad ogni battitura. Continuare?"))
                return;

            // articolo usato come COPERTO da una sala: togliendogli il tipo, ai tavoli si aggiungerebbe un articolo qualunque
            if (_p.IsCoperto && _tipo != TipoArticolo.Coperto && _p.Id > 0)
            {
                var sale = (ContestoCassa.Impostazioni.Sale?.Sale ?? new List<PosTouch.Core.Configurazione.Sala>()).Where(x => x.CopertoProdottoId == _p.Id).Select(x => x.Nome).ToList();
                if (sale.Count > 0)
                {
                    await MessaggioBox.Avviso("COPERTO IN USO", $"Questo articolo è il COPERTO di: {string.Join(", ", sale)}.\n\nScegli prima un altro coperto per quelle sale (SALE E TAVOLI), poi cambia il tipo.");
                    return;
                }
            }
            _p.VenditaAPeso = _tipo == TipoArticolo.Peso;
            _p.IsCoperto = _tipo == TipoArticolo.Coperto;
            _p.UnitaPeso = Unita[Math.Max(0, SceltaUnita.Indice)];
            _p.IsCodiceBilancia = ChkBilancia.IsChecked;
            _p.IsCombinazione = _tipo == TipoArticolo.Combinazione;
            _p.NumeroGusti = Gusti[Math.Max(0, SceltaGusti.Indice)];
            _p.PoliticaPrezzo = Math.Max(0, SceltaPolitica.Indice);
            _p.VariantiProporzionali = ChkProporzionali.IsChecked;
            _p.CentroProduzioneId = SceltaCentro.Indice == 1 ? -1 : SceltaCentro.Indice >= 2 ? _centri[SceltaCentro.Indice - 2].Numero : 0;
            _p.Descrizione = CampoDescrizione.Text.Trim().ToUpperInvariant();
            _p.DescrizioneLunga = (CampoDescrizioneLunga.Text ?? "").Trim().ToUpperInvariant();   // vuota: il salvataggio mette la breve
            _p.CategoriaId = cat.Id;
            _p.Barcode = (CampoBarcode.Text ?? "").Trim();
            _p.IsPreferito = ChkPreferito.IsChecked;
            _p.Attivo = SwAttivo.IsToggled || _p.Id == 0;
            try
            {
                await Task.Run(() => ContestoCassa.GestioneCatalogo.SalvaProdotto(_p));
                await Navigazione.Chiudi(this);
            }
            catch (Exception ex)
            {
                await MessaggioBox.Errore("ERRORE", ex.Message);
            }
        }

        private async void OnAnnulla(object sender, EventArgs e) => await ChiudiControllandoAsync();
        protected override bool ControllaModifiche => true;
        protected override bool Indietro() { _ = ChiudiControllandoAsync(); return true; }

        private async void OnElimina(object sender, EventArgs e)
        {
            // dalla vendita (✏️) basta "Modalità modifica": per ELIMINARE serve anche il Back office
            if (!await Accesso.VerificaAsync(PosTouch.Core.Modelli.Permesso.BackOffice, "ELIMINA PRODOTTO")) return;
            var copertoInUso = ManutenzioneDati.BloccoEliminaCoperto(new[] { _p.Id });
            if (copertoInUso != null) { await MessaggioBox.Avviso("NON ELIMINABILE", copertoInUso); return; }
            if (!await MessaggioBox.Conferma("🗑️ ELIMINA PRODOTTO", $"Eliminare definitivamente {_p.Descrizione}?\n\nQuesta operazione non può essere annullata.")) return;
            try
            {
                await Task.Run(() => ContestoCassa.GestioneCatalogo.EliminaProdotto(_p.Id));
                await Navigazione.Chiudi(this);
            }
            catch (Exception ex)
            {
                await MessaggioBox.Errore("ERRORE", ex.Message);
            }
        }

        private void OnContaLunga(object sender, TextChangedEventArgs e)
            => EtichettaLunga.Text = $"Descrizione lunga ({(CampoDescrizioneLunga.Text ?? "").Length}/{Prodotto.MaxLunga}, vuota = come la breve)";
    }
}
