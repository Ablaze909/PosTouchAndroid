using System;
using System.Collections.Generic;
using System.Linq;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Dati;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Modelli;
using PosTouch.Core.Stampa;

namespace PosTouch.Core.Sale
{
    /// <summary>
    /// COMANDA DA BANCO (come il PC): chiudendo scontrino o conto al banco, gli articoli con un'uscita
    /// vanno in comanda con un numero eliminacode, stampato anche in appendice allo scontrino o sul conto
    /// (o su un ticket della termica preconti, se scelto).
    /// Uso: <see cref="Prepara"/> prima di emettere → <see cref="Invia"/> a documento uscito.
    /// </summary>
    public class ComandaBanco
    {
        private readonly ArchivioTavoli _archivio;
        private readonly SpoolerComande _spooler;
        private readonly Func<Impostazioni> _impostazioni;
        private readonly Func<Catalogo> _catalogo;

        public ComandaBanco(ArchivioTavoli archivio, SpoolerComande spooler, Func<Impostazioni> impostazioni, Func<Catalogo> catalogo)
        {
            _archivio = archivio; _spooler = spooler; _impostazioni = impostazioni; _catalogo = catalogo;
        }

        private ConfigStampe Stampe => _impostazioni().Stampe ?? new ConfigStampe();
        public bool Attiva => _impostazioni().Sale.AbilitaComande && Stampe.ComandeDaBanco;

        /// <summary>Righe che vanno in comanda: articoli con un'uscita, categorie non escluse.</summary>
        public List<RigaScontrino> RigheDaComandare(IEnumerable<RigaScontrino> righe)
        {
            if (!Attiva || righe == null) return new List<RigaScontrino>();
            var escluse = new HashSet<int>(((IEnumerable<Categoria>)_catalogo()?.TutteCategorie ?? Enumerable.Empty<Categoria>()).Where(c => c.EscludiComandaBanco).Select(c => c.Id));
            return righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.CentroProduzioneId > 0 && !escluse.Contains(r.CategoriaId)).ToList();
        }

        /// <summary>
        /// Numero eliminacode per questo documento (0 = niente comanda). Da chiamare PRIMA di emettere.
        /// Solo se almeno una comanda esce davvero: uscite con "nessuna stampante" = scelta di non stampare (niente numero né ticket).
        /// </summary>
        public int Prepara(IEnumerable<RigaScontrino> righe)
        {
            var st = Stampe;
            UsciteRighe.Aggiorna(righe, st);
            if (!RigheDaComandare(righe).Any(r => st.StampanteUscita(ConfigStampe.SalaBanco, r.CentroProduzioneId) != null)) return 0;
            int n = _archivio.ProssimoEliminacode();
            LogManager.Info($"COMANDA BANCO: eliminacode {n}");
            return n;
        }

        /// <summary>
        /// Documento al banco senza numero (nessuna comanda esce): avvisi per gli articoli con un'uscita cancellata,
        /// che altrimenti non arriverebbero in cucina senza che nessuno lo sappia.
        /// </summary>
        public List<string> AvvisiSenzaNumero(IEnumerable<RigaScontrino> righe)
        {
            if (!Attiva) return new List<string>();
            var st = Stampe;
            UsciteRighe.Aggiorna(righe, st);
            return UsciteRighe.Cancellate(RigheDaComandare(righe), st);
        }

        /// <summary>Il numero va in appendice allo scontrino (false = su ticket della termica).</summary>
        public bool InAppendice => !Stampe.TicketEliminacodeSuTermica;

        /// <summary>
        /// Documento uscito: accoda le comande per uscita (e il ticket eliminacode se scelto).
        /// Restituisce gli avvisi da mostrare (uscite senza stampante), mai eccezioni.
        /// </summary>
        /// <param name="ticketForzato">documento NON stampato (salva senza scontrino/stampa) con il numero in appendice:
        /// il cliente non riceverebbe il numero → ticket sulla PRECONTI</param>
        public List<string> Invia(IEnumerable<RigaScontrino> righe, int eliminacode, bool ticketForzato = false)
        {
            var avvisi = new List<string>();
            if (eliminacode <= 0) return avvisi;
            try
            {
                var imp = _impostazioni();
                var st = Stampe;
                var cfg = imp.Sale;
                UsciteRighe.Aggiorna(righe, st);
                var daComandare = RigheDaComandare(righe);
                if (daComandare.Count == 0) return avvisi;

                int progressivo = _archivio.ProssimoProgressivoComanda();
                string titolo = $"BANCO  N° {eliminacode:D3}";
                var stampe = new List<JobStampa>();
                var gruppi = daComandare.GroupBy(r => r.CentroProduzioneId).ToList();
                foreach (var g in gruppi)
                {
                    string nome = st.NomeUscita(g.Key);
                    var par = st.StampanteUscita(ConfigStampe.SalaBanco, g.Key);
                    if (par == null && st.UscitaCancellata(g.Key))
                    {
                        // prima solo nel log: vendita al banco già pagata e la cucina non sapeva niente
                        LogManager.Warning($"COMANDA BANCO N° {eliminacode:D3}: uscita {nome} inesistente (articolo con uscita cancellata), non stampata");
                        avvisi.AddRange(UsciteRighe.Cancellate(g, st));
                        continue;
                    }
                    if (par == null) { LogManager.Info($"COMANDA BANCO N° {eliminacode:D3}: uscita {nome} senza stampante (non si stampa per scelta)"); continue; }
                    Dictionary<string, List<RigaScontrino>> altri = cfg.StampaRiepilogoAltriCentri ? st.AltriPer(g.Key, gruppi) : null;
                    var dati = new DatiComanda
                    {
                        NomeCentro = nome, CentroId = g.Key, NomeTavolo = titolo, NomeSala = "",
                        Progressivo = progressivo, Righe = g.ToList(), AltriCentri = altri
                    };
                    dati.ConImpostazioni(cfg, imp.Stampe);
                    var contenuto = LayoutComanda.Comanda(dati, cfg.StileComandaProdotto, cfg.StileComandaSeparatore, 0, cfg.AccorpaStampaComanda, cfg.StileComandaVariante);
                    stampe.Add(new JobStampa
                    {
                        Tipo = TipoJob.Comanda, Descrizione = $"COMANDA {titolo} → {nome}",
                        Stampante = nome, IP = par.IP, Porta = par.Porta, ControlloStato = par.ControlloStato,
                        Dati = Finitura.Applica(contenuto, par, cfg.CicalinoComande)
                    });
                }

                if (stampe.Count > 0 && (st.TicketEliminacodeSuTermica || ticketForzato))
                {
                    var pre = st.Di(ConfigStampe.SalaBanco).Preconto;
                    if (pre.Assegnata)
                        stampe.Add(new JobStampa
                        {
                            Tipo = TipoJob.Comanda, Descrizione = $"TICKET N° {eliminacode:D3}", Stampante = "PRECONTI", IP = pre.IP, Porta = pre.Porta, ControlloStato = pre.ControlloStato,
                            Dati = Finitura.Applica(LayoutComanda.TicketEliminacode(eliminacode, imp.IntestazioneConto1, DateTime.Now), pre, cfg.CicalinoComande)
                        });
                    else LogManager.Info($"TICKET N° {eliminacode:D3}: nessuna stampante PRECONTI per il banco (non si stampa per scelta)");
                }

                if (stampe.Count > 0)
                {
                    _archivio.AccodaStampe(stampe);
                    _spooler.Sveglia();
                }
                LogManager.Info($"COMANDA BANCO N° {eliminacode}: {daComandare.Count} righe, {stampe.Count} stampe in coda");
            }
            catch (Exception ex)
            {
                LogManager.Error($"COMANDA BANCO N° {eliminacode}: {ex}");
                avvisi.Add($"Comanda N° {eliminacode:D3} NON inviata: {ex.Message}");
            }
            return avvisi;
        }
    }
}
