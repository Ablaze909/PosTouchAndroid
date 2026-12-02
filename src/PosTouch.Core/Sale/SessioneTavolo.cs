using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Modelli;
using PosTouch.Core.Stampa;
using PosTouch.Core.Vendita;

namespace PosTouch.Core.Sale
{
    /// <summary>
    /// Un tavolo aperto sullo schermo. Logica copiata da VenditaContoClienteDialog del PC:
    /// ⬅ SALA = salva + comanda automatica delle righe nuove + storni; 🚫 NO STAMPA = segna comandate senza stampare;
    /// ⏩ AVANZA = VAI portata; 📋 PRECONTO; chiusura dopo il pagamento.
    /// La memoria è la fonte autorevole: lo stato viene salvato tutto insieme alle stampe da accodare.
    /// </summary>
    public partial class SessioneTavolo
    {
        private readonly ArchivioTavoli _archivio;
        private readonly SpoolerComande _spooler;
        private readonly Func<Impostazioni> _impostazioni;
        private readonly List<RigaScontrino> _storniPendenti = new List<RigaScontrino>();

        public TavoloAperto Tavolo { get; }
        public Sala Sala { get; }
        public Carrello Carrello { get; } = new Carrello();
        public bool IsContoCliente => Tavolo.SalaId == ConfigSale.SalaConti;
        /// <summary>Ordine da asporto (ritiro o consegna).</summary>
        public bool IsAsporto => Tavolo.SalaId == ConfigSale.SalaAsporto;
        public string NomeTavolo => IsAsporto ? $"{Tavolo.Asporto?.Tipo ?? "ASPORTO"} N° {Tavolo.Numero}"
            : IsContoCliente ? (string.IsNullOrWhiteSpace(Tavolo.NomeCliente) ? $"CONTO {Tavolo.Numero}" : Tavolo.NomeCliente) : $"TAVOLO {Tavolo.Numero}";
        public string NomeSala => IsAsporto ? "ASPORTO" : IsContoCliente ? "Conti sospesi" : Sala?.Nome ?? "";
        public string Titolo => $"{NomeSala} — {NomeTavolo}";
        public bool HaStorniPendenti => _storniPendenti.Count > 0;

        private ConfigSale Cfg => _impostazioni().Sale;
        /// <summary>Opzioni di stampa (uscite e stampanti per sala, come POSBY).</summary>
        private ConfigStampe Stampe => _impostazioni().Stampe ?? new ConfigStampe();

        public SessioneTavolo(ArchivioTavoli archivio, SpoolerComande spooler, Func<Impostazioni> impostazioni, int salaId, int numero, string nomeCliente = null)
        {
            _archivio = archivio;
            _spooler = spooler;
            _impostazioni = impostazioni;
            Sala = Cfg.SalaDa(salaId);
            Tavolo = _archivio.ApriTavolo(salaId, numero, nomeCliente);
            Carrello.SeparatoriPortate = Cfg.SeparatoriPortate;
            // listino della sala (o dei conti clienti): vale per gli articoli che si battono da ora; le righe salvate restano
            Carrello.Listino = IsAsporto ? Cfg.Asporto.Listino : IsContoCliente ? Cfg.ListinoContiClienti : Sala?.Listino ?? 1;
            if (IsAsporto && Tavolo.Asporto == null) Tavolo.Asporto = new DatiAsporto();
            Carrello.Carica(_archivio.Righe(Tavolo.Id));
            _storniPendenti.AddRange(_archivio.StorniPendenti(Tavolo.Id));   // storni rimasti da una sessione interrotta
            Carrello.ComandateRimosse += r => _storniPendenti.AddRange(r.Select(x => x.Copia()));
            // ResetPrecontoSeAttivo: il giallo si toglie solo se il conto cambia davvero (non scegliendo una portata)
            Carrello.Cambiato += () => { if (Tavolo.Preconto && FirmaConto() != _firmaPreconto) Tavolo.Preconto = false; };
            _firmaPreconto = FirmaConto();
        }

        public bool Nuovo => !Carrello.HaArticoli;
        /// <summary>
        /// Ordine da asporto creato in questa apertura (＋ NUOVO): pagarlo adesso = PAGAMENTO IN ANTICIPO (resta in elenco come PAGATO).
        /// Riaperto dall'elenco = il cliente ritira / la consegna parte.
        /// </summary>
        public bool CreatoOra { get; set; }

        /// <summary>
        /// Cliente e orario dell'ordine da asporto confermati (maschera): salvati subito e conteggiati nella fascia.
        /// Se cambiano dopo che la comanda è partita, i reparti ricevono la VARIAZIONE (opzione dell'asporto).
        /// </summary>
        public EsitoTavolo ImpostaAsporto(DatiAsporto dati)
        {
            var esito = new EsitoTavolo();
            if (!IsAsporto || dati == null) return esito;
            var prima = Tavolo.Asporto;
            var differenze = prima?.Completo == true ? Differenze(prima, dati, Cfg.Asporto?.ClienteInComanda ?? true) : new List<string>();
            Tavolo.Asporto = dati.Copia();
            var stampe = new List<JobStampa>();
            try
            {
                if (differenze.Count > 0 && Cfg.AbilitaComande && Cfg.Asporto.AvvisaVariazioni)
                    stampe = PreparaVariazioni(differenze, esito);
                if (stampe.Count > 0)
                {
                    // con le stampe: un solo salvataggio di tavolo, dati asporto e coda (come le comande)
                    if (_chiusa) throw new InvalidOperationException("Ordine già chiuso.");
                    _archivio.Salva(Tavolo, Carrello.Righe.ToList(), stampe, storniPendenti: _storniPendenti);
                    Sveglia(stampe);
                    esito.ComandeAccodate = stampe.Count;
                }
                else _archivio.SalvaAsporto(Tavolo);
            }
            catch { Tavolo.Asporto = prima; throw; }
            Tavolo.NomeCliente = dati.Nome ?? "";
            return esito;
        }

        /// <summary>Asporto con cliente e orario ancora da chiedere (cliente a fine ordine).</summary>
        public bool AsportoDaCompletare => IsAsporto && Tavolo.Asporto?.Completo != true;

        /// <summary>Righe del cliente per conto e preconto dell'asporto (null = niente).</summary>
        public List<string> RigheClienteConto
        {
            get
            {
                var a = Tavolo.Asporto;
                if (!IsAsporto || a == null) return null;
                // aggiunta: sul conto si dice che il resto dell'ordine è già pagato (anche senza cliente sul conto)
                string giaPagato = null;
                if (a.AggiuntaDi > 0)
                {
                    try { var o = _archivio.OrdineRegistro(a.AggiuntaDi); if (o != null) giaPagato = $"AGGIUNTA - GIA' PAGATO EURO {o.TotaleCent / 100m:F2}"; }
                    catch { }
                }
                if (!Cfg.Asporto.ClienteSuConto) return giaPagato == null ? null : new List<string> { $"{a.Tipo} N. {Tavolo.Numero}", giaPagato };
                var l = new List<string> { $"{a.Tipo} N. {Tavolo.Numero}" + (a.Orario.HasValue ? $" - ORE {a.Orario.Value:HH:mm}" + (ArchivioTavoli.GiornataLavorativa(a.Orario.Value) != ArchivioTavoli.GiornataLavorativa() ? $" DEL {a.Orario.Value:dd/MM}" : "") : "") };
                if (!string.IsNullOrWhiteSpace(a.Nome)) l.Add(a.Nome.Trim().ToUpperInvariant());
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Indirizzo)) l.Add(a.Indirizzo.Trim());
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Dettagli)) l.Add(a.Dettagli.Trim());
                if (!string.IsNullOrWhiteSpace(a.Telefono)) l.Add($"Tel. {a.Telefono.Trim()}");
                if (giaPagato != null) l.Add(giaPagato);
                return l;
            }
        }

        private string _firmaPreconto;
        private string FirmaConto() => $"{Carrello.TotaleCent}|{string.Join(",", Carrello.Righe.Where(r => r.Tipo == TipoRiga.Prodotto).Select(r => $"{r.ProdottoId}x{r.Quantita}"))}";

        /// <summary>Salvataggio intermedio (dopo ogni modifica): nessuna stampa, il tavolo resta aperto anche se vuoto, storni pendenti al sicuro.</summary>
        public void SalvaBozza()
        {
            if (_chiusa) return;
            _archivio.Salva(Tavolo, Carrello.Righe.ToList(), storniPendenti: _storniPendenti);
        }

        private bool _chiusa;

        /// <summary>Esegue un'uscita; se il salvataggio fallisce rimette i flag "comandata" e la portata com'erano (si può riprovare).</summary>
        private EsitoTavolo ConRipristino(Func<EsitoTavolo> azione)
        {
            // anche VaiPartito: un AVANZA non salvato non deve far credere che il VAI sia già partito (al nuovo tentativo non uscirebbe)
            var comandate = Carrello.Righe.Where(r => r.Tipo == TipoRiga.Prodotto).ToDictionary(r => r, r => (r.Comandata, r.VaiPartito));
            int portata = Tavolo.PortataCorrente;
            var (ordine, vai, finePasto) = (Tavolo.UltimoOrdine, Tavolo.UltimoVai, Tavolo.FinePasto);
            try { return azione(); }
            catch
            {
                foreach (var kv in comandate) (kv.Key.Comandata, kv.Key.VaiPartito) = kv.Value;
                Tavolo.PortataCorrente = portata;
                (Tavolo.UltimoOrdine, Tavolo.UltimoVai, Tavolo.FinePasto) = (ordine, vai, finePasto);
                throw;
            }
        }

        // ══════════════ USCITE DAL TAVOLO ══════════════

        /// <summary>⬅ SALA (btnTornaSala_Click): comanda automatica delle righe nuove + storni accumulati.</summary>
        public EsitoTavolo EsciConComanda() => Esci(stampaComande: true, stampaStorni: true);

        /// <summary>🚫 NO STAMPA: righe segnate come comandate senza stampa; storni stampati solo se l'impostazione lo prevede.</summary>
        public EsitoTavolo EsciNoStampa() => Esci(stampaComande: false, stampaStorni: Cfg.StampaStorniConNoStampa);

        /// <summary>✖ ANNULLA: salva senza inviare le comande (gli storni partono comunque, per non lasciare la cucina all'oscuro).</summary>
        public EsitoTavolo EsciSenzaInvio()
        {
            var esito = new EsitoTavolo();
            var (stampe, storni) = PreparaStorni(stampaStorni: true, esito);
            Carrello.RiordinaPortate();
            _archivio.Salva(Tavolo, Carrello.Righe.ToList(), stampe, storni, liberaSeVuoto: true);
            _chiusa = true;   // uscita salvata: nessun salvataggio successivo può riaprire il tavolo
            _storniPendenti.Clear();
            Sveglia(stampe);
            esito.StorniAccodati = stampe.Count;
            return esito;
        }

        /// <summary>
        /// Tavolo pagato (scontrino o conto): si libera. Gli articoli venduti non ancora comandati partono in comanda
        /// (pagato subito al tavolo: la cucina deve comunque prepararli) e gli storni pendenti vengono stampati.
        /// </summary>
        /// <param name="venduti">Righe del documento emesso (il carrello a video è già stato svuotato).</param>
        /// <param name="mandaPortate">true = le portate già comandate e in attesa ricevono il loro VAI ora, DOPO la comanda
        /// degli articoli nuovi (prima partivano prima del pagamento: pagamento annullato = cucina già al lavoro)</param>
        public EsitoTavolo ChiudiPagato(IList<RigaScontrino> venduti = null, bool mandaPortate = false)
        {
            // salvataggio fallito: righe e tavolo tornano com'erano, così un nuovo tentativo rifà la comanda
            // (prima le righe restavano "comandate" in memoria e al secondo tentativo la cucina non riceveva niente)
            var righe = (venduti ?? Carrello.Righe).Where(r => r.Tipo == TipoRiga.Prodotto).ToDictionary(r => r, r => (r.Comandata, r.VaiPartito));
            var (ordine, vai, finePasto, portata) = (Tavolo.UltimoOrdine, Tavolo.UltimoVai, Tavolo.FinePasto, Tavolo.PortataCorrente);
            var (pagato, totale, riepilogo) = (Tavolo.PagatoOra, Tavolo.TotaleCent, Tavolo.RiepilogoPagato);
            var orarioAsporto = Tavolo.Asporto?.Orario;   // l'archivio mette l'ora del pagamento se manca
            try { return ChiudiPagatoInterno(venduti, mandaPortate); }
            catch
            {
                foreach (var kv in righe) (kv.Key.Comandata, kv.Key.VaiPartito) = kv.Value;
                (Tavolo.UltimoOrdine, Tavolo.UltimoVai, Tavolo.FinePasto, Tavolo.PortataCorrente) = (ordine, vai, finePasto, portata);
                (Tavolo.PagatoOra, Tavolo.TotaleCent, Tavolo.RiepilogoPagato) = (pagato, totale, riepilogo);
                if (Tavolo.Asporto != null) Tavolo.Asporto.Orario = orarioAsporto;
                _chiusa = false;
                throw;
            }
        }

        private EsitoTavolo ChiudiPagatoInterno(IList<RigaScontrino> venduti, bool mandaPortate)
        {
            var esito = new EsitoTavolo();
            var stampe = new List<JobStampa>();
            // portate in attesa: prese PRIMA della comanda (che segna come comandati gli articoli nuovi, che partono subito)
            var inAttesa = mandaPortate ? RigheInAttesaDiVai(venduti ?? Carrello.Righe) : new List<RigaScontrino>();
            if (venduti != null && venduti.Any(r => r.Tipo == TipoRiga.Prodotto && !r.Comandata))
            {
                // la comanda si prepara sulle righe vendute (copie: il carrello a video non si tocca), poi il tavolo si salva vuoto
                if (Cfg.AbilitaComande) stampe.AddRange(PreparaComande(true, esito, venduti));
            }
            if (inAttesa.Count > 0) stampe.AddRange(PreparaVaiChiusura(inAttesa, venduti ?? Carrello.Righe, esito));
            var (stampeStorno, storni) = PreparaStorni(stampaStorni: true, esito);
            stampe.AddRange(stampeStorno);
            if (IsAsporto)
            {
                // l'ordine resta nel registro della giornata come PAGATO, con il riepilogo di cosa ha preso
                var art = (venduti ?? Carrello.Righe).Where(r => r.Tipo == TipoRiga.Prodotto).ToList();
                Tavolo.PagatoOra = true;
                Tavolo.TotaleCent = (venduti ?? Carrello.Righe).Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi);
                Tavolo.RiepilogoPagato = string.Join("\n", art.Select(r => $"{r.Quantita:0.###} x {r.Descrizione}"));
            }
            _archivio.Salva(Tavolo, new List<RigaScontrino>(), stampe, storni, liberaSeVuoto: true, sicuro: true);   // tavolo incassato: subito su memoria
            _chiusa = true;   // uscita salvata: nessun salvataggio successivo può riaprire il tavolo
            _storniPendenti.Clear();
            Sveglia(stampe);
            // storico del cliente: l'ordine conta solo quando è pagato (prima contava anche se poi veniva annullato)
            if (IsAsporto && Tavolo.Asporto?.ClienteId > 0)
            {
                try { _archivio.RegistraOrdineCliente(Tavolo.Asporto.ClienteId); } catch (Exception ex) { LogManager.Warning($"Storico cliente non aggiornato: {ex.Message}"); }
            }
            return esito;
        }

        private EsitoTavolo Esci(bool stampaComande, bool stampaStorni) => ConRipristino(() => EsciInterno(stampaComande, stampaStorni));

        private EsitoTavolo EsciInterno(bool stampaComande, bool stampaStorni)
        {
            var esito = new EsitoTavolo();
            // sessione già chiusa (spostata, unita, pagata): un'uscita arrivata dopo non manda comande col tavolo vecchio
            if (_chiusa) { LogManager.Warning($"Uscita da {Titolo} già chiuso: ignorata"); return esito; }
            Carrello.RiordinaPortate();   // prima della comanda: la cucina riceve le portate in ordine (SEGUE prima di SEGUE 2)
            var stampe = new List<JobStampa>();
            // comande attive: si prepara sempre (anche senza uscite: gli articoli restano da comandare con avviso, regola 12)
            if (Cfg.AbilitaComande)
                stampe.AddRange(PreparaComande(stampaComande, esito));
            else
                foreach (var r in Carrello.Righe.Where(r => r.Tipo == TipoRiga.Prodotto)) r.Comandata = true;

            var (stampeStorno, storni) = PreparaStorni(stampaStorni, esito);
            stampe.AddRange(stampeStorno);
            _archivio.Salva(Tavolo, Carrello.Righe.ToList(), stampe, storni, liberaSeVuoto: true);
            _chiusa = true;   // uscita salvata: nessun salvataggio successivo può riaprire il tavolo   // tutto insieme: niente ristampe, niente perdite
            _storniPendenti.Clear();
            Sveglia(stampe);
            esito.StorniAccodati = stampeStorno.Count;
            return esito;
        }

        // ══════════════ interni ══════════════

        /// <summary>Coperti del tavolo (per la banda "dove sono" della vendita).</summary>
        public int NumeroCoperti => Coperti();

        /// <summary>Coperti = quantità della riga "coperto" della sala.</summary>
        private int Coperti(IEnumerable<RigaScontrino> righe = null)
        {
            // il coperto di QUALSIASI sala (tavolo spostato o unito da una sala con un altro articolo coperto)
            var id = new HashSet<int>((Cfg.Sale ?? new List<Sala>()).Select(s => s.CopertoProdottoId).Where(x => x > 0));
            if (Sala?.CopertoProdottoId > 0) id.Add(Sala.CopertoProdottoId);
            if (id.Count == 0) return 0;
            return (int)(righe ?? Carrello.Righe).Where(r => r.Tipo == TipoRiga.Prodotto && r.ProdottoId is int pid && id.Contains(pid)).Sum(r => r.Quantita);
        }

        private void Sveglia(List<JobStampa> stampe) { if (stampe.Count > 0) _spooler.Sveglia(); }
    }
}
