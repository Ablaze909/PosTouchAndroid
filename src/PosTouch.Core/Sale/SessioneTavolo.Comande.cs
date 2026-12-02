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
    public partial class SessioneTavolo
    {
        // ══════════════ COMANDA (InviaComandaAutomaticaAsync del PC) ══════════════

        /// <param name="righe">Righe da comandare: null = carrello; le righe vendute quando il tavolo si chiude pagato.</param>
        private List<JobStampa> PreparaComande(bool stampa, EsitoTavolo esito, IList<RigaScontrino> righe = null)
        {
            bool chiusura = righe != null;   // tavolo che si chiude: ciò che non parte ora non partirà più
            righe ??= Carrello.Righe;
            var stampe = new List<JobStampa>();
            bool primaComanda = !righe.Any(r => r.Tipo == TipoRiga.Prodotto && r.Comandata);
            if (UsciteRighe.Aggiorna(righe, Stampe) is int corrette && corrette > 0)
                LogManager.Info($"COMANDA {Titolo}: {corrette} righe con uscita cancellata riprese dall'articolo");
            var nuove = righe.Where(r => r.Tipo == TipoRiga.Prodotto && !r.Comandata && r.CentroProduzioneId > 0).ToList();
            var senzaCentro = righe.Where(r => r.Tipo == TipoRiga.Prodotto && !r.Comandata && r.CentroProduzioneId <= 0).ToList();

            if (nuove.Count == 0 || !stampa)
            {
                foreach (var r in nuove.Concat(senzaCentro)) SegnaComandata(r);
                if (nuove.Count > 0) LogManager.Info($"NO STAMPA {Titolo}: {nuove.Count} righe segnate come comandate");
                return stampe;
            }

            int progressivo = _archivio.ProssimoProgressivoComanda();
            int coperti = Coperti(righe);   // pagato subito: il carrello è già vuoto, i coperti sono nelle righe vendute
            List<RigaScontrino> flusso = Cfg.AbilitaPortate && !IsAsporto ? FlussoPortate(righe, Tavolo.PortataCorrente, sempreSubito: true) : null;
            var gruppi = nuove.GroupBy(r => r.CentroProduzioneId).ToList();
            var nonInviate = new List<RigaScontrino>();

            foreach (var g in gruppi)
            {
                var st = InstradamentoStampa.Risolvi(Stampe, Tavolo.SalaId, g.Key);
                string nomeCentro = Stampe.NomeUscita(g.Key);
                if (st == null && Stampe.UscitaCancellata(g.Key))
                {
                    // l'uscita dell'articolo non esiste più (cancellata): errore di configurazione, NON scelta di non stampare.
                    // Le righe restano da comandare (partono quando l'articolo ha un'uscita valida) e si avvisa.
                    string elenco = string.Join("\n", g.Select(r => $"• {r.Quantita:0.###} x {r.Descrizione}"));
                    esito.Avvisi.Add(chiusura
                        ? $"{nomeCentro} non esiste più: comanda NON stampata.\nIl tavolo è chiuso: AVVISA A VOCE il reparto:\n{elenco}"
                        : $"{nomeCentro} non esiste più: comanda NON stampata, gli articoli restano da comandare:\n{elenco}\nCorreggi l'uscita di questi articoli (o della loro categoria): partono alla prossima uscita dal tavolo.");
                    LogManager.Warning($"COMANDA {Titolo}: {nomeCentro} inesistente, {g.Count()} righe non inviate" + (chiusura ? " (tavolo pagato)" : ""));
                    if (!chiusura) nonInviate.AddRange(g);
                    continue;
                }
                if (st == null)
                {
                    // uscita impostata su "nessuna stampante" = scelta di non stampare: righe date per comandate, nessun avviso
                    LogManager.Info($"COMANDA {Titolo}: uscita {nomeCentro} senza stampante (non si stampa per scelta)");
                    continue;
                }
                // RIORDINO per centro: solo se QUESTO centro ha già ricevuto articoli della stessa portata
                bool riordino = !primaComanda && g.Any(r => righe.Any(prev => prev != r && prev.Tipo == TipoRiga.Prodotto && prev.Comandata
                                                                       && prev.CentroProduzioneId == g.Key && prev.Portata == r.Portata));
                Dictionary<string, List<RigaScontrino>> altri = null;
                if (Cfg.StampaRiepilogoAltriCentri && (!Cfg.AbilitaPortate || IsAsporto))
                    altri = Stampe.AltriPer(g.Key, gruppi);

                var dati = new DatiComanda
                {
                    NomeCentro = nomeCentro, CentroId = g.Key, NomeTavolo = NomeTavolo, NomeSala = NomeSala,
                    Progressivo = progressivo, Coperti = coperti, Riordino = riordino,
                    Righe = g.ToList(), AltriCentri = altri, FlussoPortate = FlussoCentro(g.Key, flusso, righe),
                    Asporto = DatiAsportoStampa, ClienteGrande = Cfg.Asporto.ClienteDoppiaLarghezza,
                    // asporto con "ordine completo": il reparto riceve di nuovo anche quello che aveva già, poi le aggiunte
                    Precedenti = IsAsporto && riordino && Cfg.Asporto.OrdineCompleto
                        ? righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.Comandata && r.CentroProduzioneId == g.Key).ToList() : null
                };
                dati.ConImpostazioni(Cfg, Stampe);
                stampe.Add(new JobStampa
                {
                    Tipo = TipoJob.Comanda,
                    Descrizione = $"{(riordino ? "RIORDINO" : "COMANDA")} {Titolo} → {nomeCentro}",
                    Stampante = nomeCentro, IP = st.IP, Porta = st.Porta, ControlloStato = st.ControlloStato,
                    Dati = Finitura.Applica(LayoutComanda.Comanda(dati, Cfg.StileComandaProdotto, Cfg.StileComandaSeparatore, 0, Cfg.AccorpaStampaComanda, Cfg.StileComandaVariante),
                                            st, Cfg.CicalinoComande)
                });
            }

            foreach (var r in nuove.Concat(senzaCentro).Except(nonInviate)) SegnaComandata(r);
            esito.ComandeAccodate = stampe.Count;
            LogManager.Info($"COMANDA {Titolo}: {nuove.Count} righe, {stampe.Count} stampe in coda (Com.{progressivo})");
            return stampe;
        }

        /// <summary>
        /// Riga partita in cucina. Se la sua portata ha già avuto il VAI, è uscita con "VAI …" in testa:
        /// è già "da fare" e un VAI successivo (es. dopo un UNISCI) non deve rimandarla.
        /// </summary>
        private void SegnaComandata(RigaScontrino r)
        {
            r.Comandata = true;
            if (r.Tipo == TipoRiga.Prodotto && r.CentroProduzioneId > 0) Tavolo.UltimoOrdine = DateTime.Now;   // tempo "ORD" sulla mappa
            if (r.Tipo == TipoRiga.Prodotto && Portate.CategoriaFinePasto != null && Portate.CategoriaFinePasto(r.CategoriaId))
                Tavolo.FinePasto = true;   // ☕ sulla mappa
            if (Cfg.AbilitaPortate && r.Portata > 0 && r.Portata <= Tavolo.PortataCorrente) r.VaiPartito = true;
        }

        /// <summary>
        /// Flusso con le portate per la stampa (come il PC): righe nuove con centro + separatori seguiti
        /// da articoli della stessa portata; SUBITO in testa.
        /// Prima uscita: nel PRIMO ordine esce senza intestazione (né INIZIO né SUBITO); "!! SUBITO !!" solo se
        /// è un riordino nella prima uscita (lì c'erano già articoli mandati) o se ci sono articoli di categorie ⚡ SUBITO.
        /// </summary>
        /// <param name="portataCorrente">Ultima portata già mandata col VAI: un articolo aggiunto lì esce con "VAI …" (la cucina non lo tiene in attesa).</param>
        /// <param name="sempreSubito">Comande vere: l'intestazione SUBITO si mette sempre e la decide poi ogni reparto (FlussoCentro).</param>
        public static List<RigaScontrino> FlussoPortate(IList<RigaScontrino> righe, int portataCorrente = 0, bool sempreSubito = false)
        {
            // articoli aggiunti in una portata già avanzata (VAI fatto): vanno fatti adesso, quindi escono sotto
            // "!! SUBITO !!" come la prima uscita (copie solo per la stampa: la riga resta nella sua portata)
            bool giaPartiti = false;
            var grezzo = righe.Where(r => (r.Tipo == TipoRiga.Prodotto && !r.Comandata && r.CentroProduzioneId > 0) || r.Tipo == TipoRiga.Portata)
                .Select(r =>
                {
                    if (r.Tipo != TipoRiga.Prodotto || r.Portata <= 0 || r.Portata > portataCorrente) return r;
                    giaPartiti = true;
                    var c = r.Copia(); c.Portata = 0; return c;
                }).ToList();
            var ris = new List<RigaScontrino>();
            for (int i = 0; i < grezzo.Count; i++)
            {
                if (grezzo[i].Tipo == TipoRiga.Portata)
                {
                    int portata = grezzo[i].Portata;
                    bool haProdotti = false;
                    for (int j = i + 1; j < grezzo.Count && grezzo[j].Tipo != TipoRiga.Portata; j++)
                        if (grezzo[j].Portata == portata) { haProdotti = true; break; }
                    if (haProdotti) ris.Add(grezzo[i]);
                }
                else ris.Add(grezzo[i]);
            }
            var subitoArt = ris.Where(r => r.Tipo == TipoRiga.Prodotto && r.Portata == 0).ToList();
            ris.RemoveAll(r => r.Tipo == TipoRiga.Portata && r.Portata == 0);   // l'intestazione della prima uscita si decide qui sotto
            if (subitoArt.Count > 0)
            {
                // solo ai tavoli che usano i separatori (SEGUE…): senza, le comande restano come sempre, senza intestazioni
                bool conSeparatori = righe.Any(Portate.IsSeparatoreReale);
                bool riordino = conSeparatori && (giaPartiti || righe.Any(r => r.Tipo == TipoRiga.Prodotto && r.Comandata && r.Portata == 0));
                bool urgenti = conSeparatori && Portate.CategoriaSubito != null && subitoArt.Any(r => Portate.CategoriaSubito(r.CategoriaId));
                var testa = new List<RigaScontrino>();
                if (riordino || urgenti || (sempreSubito && conSeparatori))
                    testa.Add(righe.FirstOrDefault(Portate.IsSubito)
                              ?? new RigaScontrino { Tipo = TipoRiga.Portata, Descrizione = Portate.NomeSubito, Quantita = 0, Portata = 0 });
                ris = testa.Concat(subitoArt).Concat(ris.Where(r => r.Portata != 0)).ToList();
            }
            return ris;
        }

        /// <summary>
        /// Flusso per un reparto: "!! SUBITO !!" solo se QUESTO reparto ha già ricevuto qualcosa da questo tavolo
        /// (riordino: magari ha un SEGUE in attesa e deve capire che questi si fanno ora), ha articoli aggiunti in una
        /// portata già avanzata o di categorie ⚡ SUBITO. Una bibita del bar non lo fa più uscire anche in cucina.
        /// </summary>
        private List<RigaScontrino> FlussoCentro(int centro, List<RigaScontrino> flusso, IList<RigaScontrino> righe)
        {
            var f = Stampe.FlussoPer(centro, flusso);
            var subito = f?.FirstOrDefault(Portate.IsSubito);
            if (subito == null) return f;
            bool riordino = righe.Any(r => r.Tipo == TipoRiga.Prodotto && r.CentroProduzioneId == centro
                                           && (r.Comandata || (r.Portata > 0 && r.Portata <= Tavolo.PortataCorrente)));   // anche aggiunte in una portata già avanzata
            bool urgenti = Portate.CategoriaSubito != null
                           && f.Any(r => r.Tipo == TipoRiga.Prodotto && r.Portata == 0 && r.CentroProduzioneId == centro && Portate.CategoriaSubito(r.CategoriaId));
            if (!riordino && !urgenti) f.Remove(subito);
            return f;
        }

        /// <summary>Testa asporto della comanda: orario sempre, dati del cliente solo se l'opzione è accesa (null se non è asporto).</summary>
        private DatiAsporto DatiAsportoStampa => !IsAsporto || Tavolo.Asporto == null ? null
            : Cfg.Asporto.ClienteInComanda ? Tavolo.Asporto : new DatiAsporto { Consegna = Tavolo.Asporto.Consegna, Orario = Tavolo.Asporto.Orario, NotaOrdine = Tavolo.Asporto.NotaOrdine };

        // ══════════════ VARIAZIONE ASPORTO ══════════════

        /// <summary>Cosa è cambiato tra i dati vecchi e i nuovi (vuoto = niente che interessi la cucina).</summary>
        /// <param name="conCliente">false = i dati del cliente non vanno in comanda: un nuovo nome o indirizzo non è una variazione per la cucina.</param>
        public static List<string> Differenze(DatiAsporto prima, DatiAsporto dopo, bool conCliente = true)
        {
            var l = new List<string>();
            if (prima == null || dopo == null) return l;
            // cambia il giorno (stessa ora): si stampa anche la data, altrimenti uscirebbe "ORE 20:00 -> 20:00"
            bool giorni = prima.Orario.HasValue && dopo.Orario.HasValue && prima.Orario.Value.Date != dopo.Orario.Value.Date;
            string Ora(DatiAsporto a) => a.Orario.HasValue ? a.Orario.Value.ToString(giorni ? "dd/MM HH:mm" : "HH:mm") : "--:--";
            if (prima.Consegna != dopo.Consegna) l.Add($"{prima.Tipo} -> {dopo.Tipo}");
            if (prima.Orario != dopo.Orario) l.Add($"ORE {Ora(prima)} -> {Ora(dopo)}");
            if (!conCliente) { }
            else if (!Uguale(prima.Nome, dopo.Nome)) l.Add("NUOVO CLIENTE");
            else if (!Uguale(prima.Indirizzo, dopo.Indirizzo) || !Uguale(prima.Dettagli, dopo.Dettagli)) l.Add("NUOVO INDIRIZZO");
            if (!Uguale(prima.NotaOrdine, dopo.NotaOrdine)) l.Add("NOTA CAMBIATA");
            return l;
        }

        private static bool Uguale(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>Una VARIAZIONE per ogni reparto che ha già ricevuto articoli di questo ordine.</summary>
        private List<JobStampa> PreparaVariazioni(List<string> differenze, EsitoTavolo esito)
        {
            var stampe = new List<JobStampa>();
            var mandate = Carrello.Righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.Comandata && r.CentroProduzioneId > 0).GroupBy(r => r.CentroProduzioneId);
            foreach (var g in mandate)
            {
                var st = InstradamentoStampa.Risolvi(Stampe, Tavolo.SalaId, g.Key);
                string nomeCentro = Stampe.NomeUscita(g.Key);
                if (st == null && Stampe.UscitaCancellata(g.Key)) { esito.Avvisi.Add($"{nomeCentro} non esiste più: variazione NON stampata."); LogManager.Warning($"VARIAZIONE {Titolo}: {nomeCentro} inesistente"); continue; }
                if (st == null) { LogManager.Info($"VARIAZIONE {Titolo}: uscita {nomeCentro} senza stampante (non si stampa per scelta)"); continue; }
                var dati = new DatiComanda
                {
                    NomeCentro = nomeCentro, CentroId = g.Key, NomeTavolo = NomeTavolo, NomeSala = NomeSala, Asporto = DatiAsportoStampa,
                    ClienteGrande = Cfg.Asporto.ClienteDoppiaLarghezza, Variazioni = differenze,
                    Righe = Cfg.Asporto.OrdineCompleto ? g.ToList() : new List<RigaScontrino>()
                };
                dati.ConImpostazioni(Cfg, Stampe);
                stampe.Add(new JobStampa
                {
                    Tipo = TipoJob.Comanda, Descrizione = $"VARIAZIONE {Titolo} → {nomeCentro}",
                    Stampante = nomeCentro, IP = st.IP, Porta = st.Porta, ControlloStato = st.ControlloStato,
                    Dati = Finitura.Applica(LayoutComanda.Variazione(dati, Cfg.StileComandaProdotto, Cfg.AccorpaStampaComanda, Cfg.StileComandaVariante), st, Cfg.CicalinoComande)
                });
            }
            LogManager.Info($"VARIAZIONE {Titolo}: {string.Join(", ", differenze)} ({stampe.Count} stampe)");
            return stampe;
        }

        // ══════════════ STORNO ══════════════

        private (List<JobStampa> stampe, List<StornoRegistrato> registro) PreparaStorni(bool stampaStorni, EsitoTavolo esito)
        {
            var stampe = new List<JobStampa>();
            var registro = new List<StornoRegistrato>();
            if (_storniPendenti.Count == 0) return (stampe, registro);
            if (!Cfg.AbilitaComande) stampaStorni = false;   // comande spente: niente fogli (l'avviso si dà una volta, quando si spengono)

            foreach (var g in _storniPendenti.Where(r => r.Tipo == TipoRiga.Prodotto).GroupBy(r => r.CentroProduzioneId))
            {
                string nomeCentro = g.Key > 0 ? Stampe.NomeUscita(g.Key) : "N/A";
                var st = g.Key > 0 ? InstradamentoStampa.Risolvi(Stampe, Tavolo.SalaId, g.Key) : null;
                bool stampato = stampaStorni && st != null;
                if (stampato)
                {
                    var dati = new DatiComanda { NomeCentro = nomeCentro, CentroId = g.Key, NomeTavolo = NomeTavolo, NomeSala = NomeSala, Righe = g.ToList(), Asporto = DatiAsportoStampa };
                    dati.ConImpostazioni(Cfg, Stampe);
                    stampe.Add(new JobStampa
                    {
                        Tipo = TipoJob.Storno, Descrizione = $"STORNO {Titolo} → {nomeCentro}",
                        Stampante = nomeCentro, IP = st.IP, Porta = st.Porta, ControlloStato = st.ControlloStato,
                        Dati = Finitura.Applica(LayoutComanda.Storno(dati, Cfg.StileComandaProdotto, Cfg.StileComandaVariante), st, Cfg.CicalinoComande)
                    });
                }
                else if (stampaStorni && g.Key > 0 && Stampe.UscitaCancellata(g.Key))
                {
                    esito.Avvisi.Add($"{nomeCentro} non esiste più: storno NON stampato ({string.Join(", ", g.Select(r => $"{r.Quantita:0.###} x {r.Descrizione}"))}).");
                    LogManager.Warning($"STORNO {Titolo}: {nomeCentro} inesistente");
                }
                else if (stampaStorni && g.Key > 0)
                    LogManager.Info($"STORNO {Titolo}: uscita {nomeCentro} senza stampante (non si stampa per scelta)");

                foreach (var r in g)
                    registro.Add(new StornoRegistrato
                    {
                        Sala = NomeSala, Tavolo = NomeTavolo, Centro = nomeCentro, Descrizione = r.Descrizione,
                        Quantita = r.Quantita, PrezzoCentesimi = r.PrezzoCentesimi, Stampato = stampato
                    });
            }
            LogManager.Info($"STORNO {Titolo}: {registro.Count} righe, {stampe.Count} stampe in coda");
            return (stampe, registro);
        }
    }
}
