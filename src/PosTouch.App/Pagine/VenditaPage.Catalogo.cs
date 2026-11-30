using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Vendita;

namespace PosTouch.App.Pagine
{
    /// <summary>VenditaPage — Categorie (colonna sinistra), tasti articolo (centro) e lettore barcode.</summary>
    public partial class VenditaPage
    {
        // ══════════════ COLONNA SINISTRA: CATEGORIE ══════════════

        // ══════════════ REPARTI PER MODALITÀ (banco / tavoli e conti / asporto) ══════════════

        /// <summary>Dove si sta vendendo adesso: decide quali reparti (e preferiti) si vedono.</summary>
        private ModoVendita ModoAttuale => _sessione == null ? ModoVendita.Banco : _sessione.IsAsporto ? ModoVendita.Asporto : ModoVendita.Tavoli;
        private ModoVendita? _modoCategorie;   // modalità per cui è costruita la colonna dei reparti

        private List<Categoria> CategorieVisibili() =>
            ContestoCassa.Catalogo.Categorie.Where(c => c.VisibileIn(ModoAttuale)).ToList();

        /// <summary>Preferiti dei soli reparti visibili in questa modalità.</summary>
        private List<Prodotto> PreferitiVisibili()
        {
            var visibili = new HashSet<int>(CategorieVisibili().Select(c => c.Id));
            return ContestoCassa.Catalogo.Preferiti().Where(p => visibili.Contains(p.CategoriaId)).ToList();
        }

        private void CaricaCategorie()
        {
            var categorie = CategorieVisibili();
            _modoCategorie = ModoAttuale;
            if (_categoriaCorrente != IdPreferiti && !categorie.Any(c => c.Id == _categoriaCorrente))
                _categoriaCorrente = IdPreferiti;
            if (_categoriaCorrente == IdPreferiti && !PreferitiVisibili().Any() && categorie.Count > 0)
                _categoriaCorrente = categorie[0].Id;

            ListaCategorie.BatchBegin();
            try
            {
                ListaCategorie.Children.Clear();
                _tastiCategoria.Clear();
                _tastoEvidenziato = null;
                foreach (var c in categorie)
                    ListaCategorie.Children.Add(CreaTastoCategoria(c));
            }
            finally { ListaCategorie.BatchCommit(); }
            MostraArticoli();
        }

        /// <summary>
        /// Pagina iniziale degli articoli: PREFERITI, o la prima categoria se non ci sono preferiti.
        /// Si torna qui aprendo un tavolo/conto, tornando al banco e a fine scontrino/conto (o ANNULLA).
        /// </summary>
        private void TornaAllaHome()
        {
            if (_combinazione != null) return;   // durante una combinazione restano i gusti
            var categorie = CategorieVisibili();
            int home = PreferitiVisibili().Any() || categorie.Count == 0 ? IdPreferiti : categorie[0].Id;
            // reparti in cima a ogni ripartenza (prima la colonna restava scorsa in giù da banco a tavoli/asporto)
            try { _ = ScrollCategorie.ScrollToAsync(0, 0, false); } catch { }
            if (_modoCategorie != ModoAttuale)
            {
                _categoriaCorrente = home;
                CaricaCategorie();   // un'altra modalità: altri reparti
                return;
            }
            if (_categoriaCorrente == home) return;
            _categoriaCorrente = home;
            MostraArticoli();
        }

        private readonly Dictionary<int, Border> _tastiCategoria = new();
        private int _categoriaMostrata = int.MinValue;

        /// <summary>Categoria attiva con bordo scuro; al cambio di categoria la griglia articoli riparte dall'alto.</summary>
        private static readonly SolidColorBrush BordoAttivo = new SolidColorBrush(Colors.White);
        private static readonly SolidColorBrush BordoSpento = new SolidColorBrush(Colors.Transparent);
        private static readonly Shadow OmbraAttiva = new Shadow { Brush = new SolidColorBrush(Colors.Black), Offset = new Point(0, 0), Radius = 6, Opacity = 0.8f };
        private Border _tastoEvidenziato;

        /// <summary>Barra sottile sopra gli articoli: nome e colore della categoria mostrata.</summary>
        private void AggiornaBarraCategoria()
        {
            if (BarraCategoria == null) return;
            string testo, sfondo = "#607D8B", colTesto = "#FFFFFF";
            if (_categoriaCorrente == IdPreferiti) { testo = "⭐ PREFERITI"; sfondo = "#FFC107"; colTesto = "#111111"; }
            else
            {
                var c = ContestoCassa.Catalogo.Categorie.FirstOrDefault(x => x.Id == _categoriaCorrente);
                // icona della categoria se c'è, altrimenti solo il nome
                testo = c == null ? "" : (string.IsNullOrWhiteSpace(c.Icona) ? "" : c.Icona.Trim() + "  ") + (c.Nome ?? "").ToUpperInvariant();
                if (c != null) { sfondo = c.Colore; colTesto = c.ColoreTesto; }
            }
            if (BarraCategoria.Text != testo) BarraCategoria.Text = testo;
            BarraCategoria.BackgroundColor = Ui.ColoreSicuro(sfondo, "#607D8B");
            BarraCategoria.TextColor = Ui.ColoreSicuro(colTesto, "#FFFFFF");
        }

        private void EvidenziaCategoria()
        {
            // si toccano solo il tasto attivo prima e quello attivo adesso (prima: tutti, con pennelli nuovi ogni volta)
            _tastiCategoria.TryGetValue(_categoriaCorrente, out var nuovo);
            if (!ReferenceEquals(nuovo, _tastoEvidenziato))
            {
                if (_tastoEvidenziato != null) { _tastoEvidenziato.Stroke = BordoSpento; _tastoEvidenziato.Shadow = null; }
                // spessore fisso (il testo non si ridispone); bordo bianco con ombra scura: si vede su ogni colore
                if (nuovo != null) { nuovo.StrokeThickness = 4; nuovo.Stroke = BordoAttivo; nuovo.Shadow = OmbraAttiva; }
                _tastoEvidenziato = nuovo;
            }
            AggiornaBarraCategoria();
            if (_categoriaMostrata != _categoriaCorrente)
            {
                _categoriaMostrata = _categoriaCorrente;
                if (ScrollArticoli.ScrollY > 0) _ = ScrollArticoli.ScrollToAsync(0, 0, false);
            }
        }

        private View CreaTastoCategoria(Categoria c)
        {
            var tasto = new Border
            {
                HeightRequest = Cfg.AltezzaCategoria,
                StrokeThickness = 0,
                BackgroundColor = Ui.ColoreSicuro(c.Colore, "#2196F3"),
                Padding = new Thickness(4),
                Content = new Label
                {
                    Text = c.TestoTasto,
                    FontSize = Math.Clamp(Cfg.FontSizeCategorie, 8, 20) + 2,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = Ui.ColoreSicuro(c.ColoreTesto, "#000000"),
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalTextAlignment = TextAlignment.Center,
                    LineBreakMode = LineBreakMode.WordWrap,
                    MaxLines = 3
                }
            };
            tasto.StrokeThickness = 4;   // spessore fisso: evidenziare cambia solo il colore, il testo non si sposta
            tasto.Stroke = BordoSpento;
            _tastiCategoria[c.Id] = tasto;
            Tocco(tasto, () =>
            {
                if (CombinazioneAperta()) return Task.CompletedTask;
                _categoriaCorrente = c.Id;
                MostraArticoli();
                return Task.CompletedTask;
            });
            return tasto;
        }

        private void OnPreferiti(object sender, EventArgs e)
        {
            if (CombinazioneAperta()) return;
            _categoriaCorrente = IdPreferiti;
            MostraArticoli();
        }

        // ══════════════ COLONNA CENTRO: ARTICOLI ══════════════

        private void MostraArticoli()
        {
            EvidenziaCategoria();
            var catalogo = ContestoCassa.Catalogo;
            var articoli = _combinazione != null ? _combinazione.Gusti.ToList()     // durante la combinazione: solo i gusti
                : _categoriaCorrente == IdPreferiti
                ? PreferitiVisibili()
                : catalogo.ProdottiDi(_categoriaCorrente).ToList();

            // tasti già pronti per questa categoria (prestazioni): si ricreano solo se cambiano catalogo,
            // impostazioni o misura dei tasti; durante la combinazione i gusti si creano al momento
            List<View> tasti;
            var chiave = (ContestoCassa.Catalogo.Versione, ContestoCassa.VersioneImpostazioni, _latoTasto);
            if (chiave != _chiaveCacheTasti) { _cacheTasti.Clear(); SvuotaGriglieCategoria(); _chiaveCacheTasti = chiave; }
            // prezzi sui tasti del listino del conto: una cache per listino; i preferiti cambiano anche con la modalità
            var chiaveCategoria = (_categoriaCorrente == IdPreferiti ? IdPreferiti - 100 * ((int)ModoAttuale + 1) : _categoriaCorrente, Carrello.Listino);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (_combinazione != null)
            {
                // gusti della combinazione: creati al momento nella griglia di servizio
                tasti = articoli.Select(CreaTastoArticolo).ToList();
                GrigliaArticoli.BatchBegin();   // un solo ricalcolo della griglia invece di uno per tasto
                try
                {
                    GrigliaArticoli.Children.Clear();
                    foreach (var t in tasti) GrigliaArticoli.Children.Add(t);
                }
                finally { GrigliaArticoli.BatchCommit(); }
                MostraGriglia(GrigliaArticoli);
            }
            else
            {
                // una griglia GIÀ PRONTA per categoria (e listino): cambiare categoria = mostrarne un'altra,
                // senza staccare e rimisurare tutti i tasti ogni volta
                if (!_griglieCategoria.TryGetValue(chiaveCategoria, out var griglia))
                {
                    if (!_cacheTasti.TryGetValue(chiaveCategoria, out tasti))
                        _cacheTasti[chiaveCategoria] = tasti = articoli.Select(CreaTastoArticolo).ToList();
                    griglia = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, AlignContent = Microsoft.Maui.Layouts.FlexAlignContent.Start, AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Start };
                    foreach (var t in tasti) griglia.Children.Add(t);
                    _griglieCategoria[chiaveCategoria] = griglia;
                }
                MostraGriglia(griglia);
            }
            Dispatcher.Dispatch(() =>
            {
                if (sw.ElapsedMilliseconds > 100) PosTouch.Core.Diagnostica.LogManager.Info($"⏱ CATEGORIA: {sw.ElapsedMilliseconds} ms ({articoli.Count} articoli)");
            });

            MessaggioVuoto.IsVisible = articoli.Count == 0;
            MessaggioVuoto.Text = catalogo.Categorie.Count == 0
                ? "Nessuna categoria.\n\nCrea categorie e articoli da 🔧 → BACK OFFICE,\noppure importa il pos.db del PC da 🔧 → IMPOSTAZIONI → AVANZATE."
                : CategorieVisibili().Count == 0
                ? "Nessun reparto è attivo qui.\n\nIn 🔧 → BACK OFFICE → categorie scegli dove usarli (banco, tavoli, asporto)."
                : _categoriaCorrente == IdPreferiti ? "Nessun preferito.\nScegli una categoria a sinistra."
                : "Nessun articolo in questa categoria.";
        }

        private readonly Dictionary<(int categoria, int listino), List<View>> _cacheTasti = new();
        private readonly Dictionary<(int categoria, int listino), FlexLayout> _griglieCategoria = new();

        // Tutte le griglie già mostrate restano DENTRO la pagina (una sopra l'altra) e se ne accende una sola:
        // cambiare categoria non stacca/riattacca più le viste (nella 0.38.0 si sostituiva il contenuto dello
        // scorrimento: più lento di prima, 0,1–0,8 s).
        private Grid _contenitoreArticoli;
        private View _grigliaAccesa;

        private void MostraGriglia(View g)
        {
            if (_contenitoreArticoli == null)
            {
                _contenitoreArticoli = new Grid();
                ScrollArticoli.Content = null;
                _contenitoreArticoli.Add(GrigliaArticoli);
                ScrollArticoli.Content = _contenitoreArticoli;
                _grigliaAccesa = GrigliaArticoli;
            }
            if (ReferenceEquals(g, _grigliaAccesa) && g.IsVisible) return;
            if (!_contenitoreArticoli.Contains(g)) { g.IsVisible = false; _contenitoreArticoli.Add(g); }
            if (_grigliaAccesa != null && !ReferenceEquals(_grigliaAccesa, g)) _grigliaAccesa.IsVisible = false;
            g.IsVisible = true;
            _grigliaAccesa = g;
        }

        private void SvuotaGriglieCategoria()
        {
            if (_contenitoreArticoli != null)
                foreach (var g in _griglieCategoria.Values) _contenitoreArticoli.Remove(g);
            _griglieCategoria.Clear();
            if (_grigliaAccesa != null && !ReferenceEquals(_grigliaAccesa, GrigliaArticoli)) _grigliaAccesa = null;
        }
        private (int, int, double) _chiaveCacheTasti = (-1, -1, -1);

        private View CreaTastoArticolo(Prodotto p)
        {
            var testo = Ui.ColoreSicuro(p.ColoreTesto, "#FFFFFF");
            var griglia = new Grid { RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) } };
            griglia.Add(new Label
            {
                Text = p.Descrizione,
                FontSize = Math.Clamp(p.DimensioneFontTasto, 8, 20) * Math.Clamp(_latoTasto / 100, 0.9, 1.3),
                FontAttributes = FontAttributes.Bold,
                TextColor = testo,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.WordWrap,
                MaxLines = 3,   // descrizioni lunghe: al massimo 3 righe, non tagliate sopra e sotto
                Margin = new Thickness(4)
            }, 0, 0);
            griglia.Add(new Label   // prezzo su fascia scura: una sola scritta invece di griglia + scritta
            {
                Text = p.PrezzoDisplayListino(Carrello.Listino), FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = testo,
                HorizontalTextAlignment = TextAlignment.Center, BackgroundColor = Ui.C("#40000000"), Padding = new Thickness(4, 2)
            }, 0, 1);

            var tasto = new Border
            {
                WidthRequest = _latoTasto,
                HeightRequest = _latoTasto,
                Margin = new Thickness(3),
                StrokeThickness = 0,
                BackgroundColor = Ui.ColoreSicuro(p.Colore, "#4CAF50"),
                Content = griglia
            };
            Tocco(tasto, async () =>
            {
                if (_modalitaModifica) await Navigazione.Apri(this, () => new ProdottoPage(p, p.CategoriaId));
                else await AggiungiProdottoAsync(p);
            });
            return tasto;
        }

        /// <summary>AggiungiProdotto del PC: quantità e prezzo € dalla tastiera, richiesta prezzo per articoli a 0.</summary>
        /// <param name="pezziConfezione">Barcode di confezione (es. cassa da 6): la quantità battuta si moltiplica.</param>
        /// <param name="barcodeLetto">Codice letto, salvato nella riga (storico, come il PC).</param>
        private async Task AggiungiProdottoAsync(Prodotto p, int pezziConfezione = 1, string barcodeLetto = null)
        {
            if (Occupata) return;
            // l'autorizzazione del tasto € vale solo per il prezzo che è ancora sul tastierino, e per un solo articolo
            bool prezzoGiaAutorizzato = _prezzoAutorizzato && _tastierino.PrezzoPersonalizzato.HasValue;
            _prezzoAutorizzato = false;
            NascondiResto();
            if (_combinazione != null) { await AggiungiGustoAsync(p); return; }   // combinazione aperta: il tasto è un gusto
            if (Cfg.BloccoRigaSingola && Carrello.HaArticoli)
            {
                _tastierino.Azzera();
                await MessaggioBox.Avviso("RIGA SINGOLA",
                    "È consentito un solo prodotto per scontrino.\n\nChiudi lo scontrino corrente prima di aggiungere un altro articolo.");
                return;
            }
            if (p.IsCombinazione) { await AvviaCombinazioneAsync(p); return; }
            bool quantitaEsplicita = _tastierino.QuantitaBloccata;   // "150 X": nessun dubbio pezzi/prezzo
            var (quantita, prezzoCent) = _tastierino.PrendiPerArticolo();
            if (prezzoCent.HasValue && !Cfg.AbilitaCambioPrezzo)
            {
                // il prezzo battuto ("3 X 1,50") è un cambio prezzo: se disabilitato vale il prezzo di listino
                prezzoCent = null;
                await MessaggioBox.Avviso("CAMBIO PREZZO DISABILITATO", $"Il prezzo digitato è stato ignorato: {p.Descrizione} va al prezzo di listino.");
            }
            else if (prezzoCent.HasValue && !prezzoGiaAutorizzato && !await Accesso.VerificaAsync(Permesso.ModificaPrezzi, "CAMBIO PREZZO"))
            {
                prezzoCent = null;   // operatore senza permesso e nessuna autorizzazione: prezzo di listino
                await MessaggioBox.Avviso("CAMBIO PREZZO", $"Il prezzo digitato è stato ignorato: {p.Descrizione} va al prezzo di listino.");
            }
            if (Cfg.VirgolaImplicita && !quantitaEsplicita && prezzoCent == null && quantita > 99 && quantita == Math.Floor(quantita) && !p.VenditaAPeso)
            {
                // virgola implicita: "150" + articolo è quasi sempre un prezzo dimenticato senza €
                int scelta = await SceltaBox.Testi($"{quantita:0} — {p.Descrizione}",
                    new[] { $"{quantita:0} PEZZI", $"PREZZO € {quantita / 100m:0.00}" }, colonne: 2);
                if (scelta < 0) return;
                if (scelta == 1)
                {
                    if (!Cfg.AbilitaCambioPrezzo) { await MessaggioBox.Avviso("FUNZIONE DISABILITATA", "Cambio prezzo disabilitato dall'amministratore."); return; }
                    if (!await Accesso.VerificaAsync(Permesso.ModificaPrezzi, "CAMBIO PREZZO")) return;
                    prezzoCent = (int)quantita; quantita = 1;
                }
            }
            if (pezziConfezione > 1 && !p.VenditaAPeso) quantita *= pezziConfezione;   // dopo la domanda pezzi/prezzo della virgola implicita
            if (p.VenditaAPeso) { await AggiungiAPesoAsync(p, prezzoCent); return; }
            int prezzo = prezzoCent ?? p.PrezzoListino(Carrello.Listino);

            if (prezzo == 0)
            {
                if (!Cfg.RichiestaPrezzoArticoliZero)
                {
                    await MessaggioBox.Avviso("PREZZO ZERO", $"L'articolo {p.Descrizione} ha prezzo € 0,00.\n\nDigita il prezzo, premi € e poi l'articolo.");
                    return;
                }
                var v = await TastierinoPrezzo.ChiediEuro($"💶 PREZZO — {p.Descrizione}");
                if (v == null || v <= 0) return;
                prezzo = (int)Math.Round(v.Value * 100, MidpointRounding.AwayFromZero);
            }

            bool accorpa = Cfg.AccorpaRigheVideo && !Cfg.BloccoModificaQuantita && !p.VenditaAPeso;
            var riga = Carrello.Aggiungi(p, quantita, prezzo, accorpa);
            if (riga == null)
            {
                await MessaggioBox.Avviso("ARTICOLO NON AGGIUNTO", $"{p.Descrizione}\n\n{Carrello.UltimoErrore}");
                return;
            }
            if (!string.IsNullOrEmpty(barcodeLetto)) riga.Barcode = barcodeLetto;
            MostraInFondo(riga);
        }

        /// <summary>
        /// AggiungiProdottoAPeso del PC: prezzo al Kg/Etto (chiesto se è 0 o battuto con €), poi il peso;
        /// riga con quantità = peso e prezzo unitario.
        /// </summary>
        private async Task AggiungiAPesoAsync(Prodotto p, int? prezzoBattuto)
        {
            string unita = string.IsNullOrWhiteSpace(p.UnitaPeso) ? "Kg" : p.UnitaPeso;
            int prezzo = prezzoBattuto ?? p.PrezzoListino(Carrello.Listino);
            if (prezzo <= 0)
            {
                var v = await TastierinoPrezzo.ChiediEuro($"💶 PREZZO AL {unita.ToUpperInvariant()} — {p.Descrizione}");
                if (v == null || v <= 0) return;
                prezzo = (int)Math.Round(v.Value * 100, MidpointRounding.AwayFromZero);
            }
            var peso = await TastierinoPrezzo.ChiediQuantita($"⚖️ PESO ({unita}) — {p.Descrizione}\n€ {prezzo / 100m:N2} al {unita}");
            if (peso == null || peso <= 0) return;
            var riga = Carrello.Aggiungi(p, peso.Value, prezzo, accorpa: false);
            if (riga == null) { await MessaggioBox.Avviso("ARTICOLO NON AGGIUNTO", $"{p.Descrizione}\n\n{Carrello.UltimoErrore}"); return; }
            MostraInFondo(riga);
        }

        /// <summary>Etichetta bilancia (EAN-13 "2…"): articolo dal codice, prezzo dall'etichetta (non dal listino), come il PC.</summary>
        private async Task AggiungiDaEtichettaBilanciaAsync(string barcode)
        {
            var l = BarcodeBilancia.Leggi(barcode);
            if (!l.CheckValido)
            {
                await MessaggioBox.Avviso("BARCODE NON VALIDO", $"Il codice bilancia scansionato non è valido (checksum errato).\n\nCodice: {barcode}\n\nRiscansionare o inserire manualmente.");
                return;
            }
            var p = ContestoCassa.Catalogo.CercaCodiceBilancia(l.CodiceProdotto);
            if (p == null)
            {
                await MessaggioBox.Avviso("CODICE BILANCIA NON TROVATO", $"Barcode bilancia rilevato ma codice prodotto non trovato:\n\nCodice prodotto: {l.CodiceProdotto}\n" +
                    $"Prezzo letto: € {l.PrezzoCentesimi / 100m:N2}\n\nCrea il prodotto in Back Office con questo codice\ne spunta 'Codice bilancia'.");
                return;
            }
            if (!p.IsCodiceBilancia)
            {
                await MessaggioBox.Avviso("PRODOTTO NON CONFIGURATO", $"Il prodotto '{p.Descrizione}' (codice {l.CodiceProdotto}) esiste\nma NON è configurato come codice bilancia.\n\n" +
                    "Vai in Back Office → Modifica Prodotto → spunta 'Codice bilancia'.");
                return;
            }
            if (Cfg.BloccoRigaSingola && Carrello.HaArticoli)
            {
                _tastierino.Azzera();
                await MessaggioBox.Avviso("RIGA SINGOLA", "È consentito un solo prodotto per scontrino.\n\nChiudi lo scontrino corrente prima di aggiungere un altro articolo.");
                return;
            }
            if (_venditaAvviata || ContestoCassa.ServizioVendita.InCorso) return;   // nel frattempo è partito il documento
            var (qta, _) = _tastierino.PrendiPerArticolo();
            var riga = Carrello.Aggiungi(p, qta, l.PrezzoCentesimi, accorpa: false);
            if (riga == null) { await MessaggioBox.Avviso("ARTICOLO NON AGGIUNTO", $"{p.Descrizione}\n\n{Carrello.UltimoErrore}"); return; }
            riga.Barcode = barcode;   // nello storico l'etichetta letta
            riga.UnitaPeso = null;    // l'etichetta ha già il prezzo totale: è "1 pezzo", non "1 Kg"
            MostraInFondo(riga);
        }

        private void AggiungiDaBarcode(string codice)
        {
            // con un dialogo aperto, il popup CASSA o la stampa in corso il lettore non aggiunge articoli
            // (un articolo letto durante l'emissione verrebbe perso alla chiusura dello scontrino)
            if (HaLivelli || Attesa.IsVisible || OverlayPagamento.IsVisible || ContestoCassa.ServizioVendita.InCorso || ContestoCassa.ServizioConto.InCorso
                || _modalitaModifica || _combinazione != null || _venditaAvviata)   // anche nel calcolo resto: l'articolo andrebbe perso
            {
                // lettura ignorata: almeno una vibrazione, così il cassiere sa di dover rileggere
                try { Microsoft.Maui.Devices.Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(250)); } catch { }
                return;
            }
            // prima il codice esatto: anche gli EAN interni/a pezzi che iniziano con 2 sono articoli normali
            var (p, pezzi) = ContestoCassa.Catalogo.CercaBarcodeConQuantita(codice);
            if (p == null && Cfg.UsaBarcodeBilancia && BarcodeBilancia.IsBarcodeBilancia(codice)) { _ = AggiungiDaEtichettaBilanciaAsync(codice); return; }
            if (p == null) _ = MessaggioBox.Avviso("ARTICOLO NON TROVATO", $"Nessun articolo con codice:\n{codice}");
            else _ = AggiungiProdottoAsync(p, Math.Max(1, pezzi), codice);   // barcode di confezione: quantità × pezzi (come il PC)
        }
    }
}
