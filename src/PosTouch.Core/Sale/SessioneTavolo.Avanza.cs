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
        // ══════════════ ⏩ AVANZA = VAI PORTATA (btnAvanza_Click del PC) ══════════════

        public AnteprimaAvanza PreparaAvanza()
        {
            var righe = Carrello.Righe;
            Portate.Assegna(righe, Cfg.SeparatoriPortate);
            // solo le portate con articoli: un'intestazione rimasta vuota (SEGUE 2 senza niente) non blocca più AVANZA
            var logiche = righe.Where(Portate.IsSeparatoreReale).Select(r => r.Portata).Distinct()
                               .Where(p => righe.Any(x => x.Tipo == TipoRiga.Prodotto && x.Portata == p)).OrderBy(p => p).ToList();
            if (logiche.Count == 0)
                return new AnteprimaAvanza { Titolo = "NESSUNA PORTATA", Messaggio = "Non ci sono separatori nella comanda." };

            int corrente = Tavolo.PortataCorrente, massima = logiche.Max();
            int prossima = logiche.FirstOrDefault(p => p > corrente);
            if (prossima == 0 && corrente >= massima)
                return new AnteprimaAvanza { Titolo = "PORTATE COMPLETE", Messaggio = "Tutte le portate sono state inviate." };
            if (prossima == 0) prossima = corrente + 1;

            var sep = righe.FirstOrDefault(r => Portate.IsSeparatoreReale(r) && r.Portata == prossima);
            string nomeSep = sep != null ? Portate.Nome(sep) : $"SEGUE {prossima}";
            var tutti = righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.Portata == prossima).ToList();
            // piatti il cui VAI è già partito (tavolo unito a un altro più avanti): non si rimandano
            var conCentro = tutti.Where(r => r.CentroProduzioneId > 0 && !r.VaiPartito).ToList();
            var senzaCentro = tutti.Where(r => r.CentroProduzioneId <= 0).ToList();

            if (conCentro.Count == 0)
            {
                if (tutti.Count == 0)
                    return new AnteprimaAvanza { Titolo = "NESSUN ARTICOLO", Messaggio = $"Nessun articolo in portata '{nomeSep}'." };
                // solo articoli senza reparto o già partiti: si avanza senza stampare
                return new AnteprimaAvanza { Possibile = true, SenzaStampa = true, Portata = prossima, NomeSeparatore = nomeSep };
            }
            string lista = string.Join("\n", conCentro.Select(r => r.IsAPeso ? $"  {r.Quantita:0.000} {r.UnitaPeso} {r.Descrizione}" : $"  {(int)r.Quantita}x {r.Descrizione}"));
            return new AnteprimaAvanza
            {
                Possibile = true, Portata = prossima, NomeSeparatore = nomeSep,
                Titolo = $"⏩ VAI {nomeSep}", Messaggio = $"Manda in produzione:\n\n{lista}\n\nConfermi?"
            };
        }

        public EsitoTavolo EseguiAvanza(AnteprimaAvanza a) => ConRipristino(() => EseguiAvanzaInterno(a));

        /// <summary>
        /// Ci sono portate non ancora avanzate (articoli dopo l'ultimo VAI)? Prima di incassare si chiede se mandarle:
        /// pagato il tavolo nessuno manderebbe più il VAI e la cucina resterebbe ad aspettarlo.
        /// </summary>
        public bool PortateDaAvanzare
        {
            get
            {
                if (!Cfg.AbilitaPortate || !Cfg.AbilitaComande || IsAsporto) return false;
                var righe = Carrello.Righe;
                Portate.Assegna(righe, Cfg.SeparatoriPortate);
                return righe.Any(r => r.Tipo == TipoRiga.Prodotto && r.Portata > Tavolo.PortataCorrente && r.CentroProduzioneId > 0 && !r.VaiPartito);
            }
        }

        /// <summary>Articoli già comandati che in cucina aspettano ancora il loro VAI (portata dopo quella corrente).</summary>
        public bool PortateInAttesa => Cfg.AbilitaPortate && Cfg.AbilitaComande && !IsAsporto && RigheInAttesaDiVai(Carrello.Righe).Count > 0;

        private List<RigaScontrino> RigheInAttesaDiVai(IList<RigaScontrino> righe)
        {
            if (!Cfg.AbilitaPortate || !Cfg.AbilitaComande || IsAsporto) return new List<RigaScontrino>();
            Portate.Assegna(righe, Cfg.SeparatoriPortate);
            return righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.Comandata && !r.VaiPartito && r.CentroProduzioneId > 0 && r.Portata > Tavolo.PortataCorrente).ToList();
        }

        /// <summary>VAI delle portate in attesa alla chiusura del tavolo pagato: una stampa per portata e reparto, in ordine.</summary>
        private List<JobStampa> PreparaVaiChiusura(List<RigaScontrino> inAttesa, IList<RigaScontrino> righe, EsitoTavolo esito)
        {
            var stampe = new List<JobStampa>();
            foreach (var portata in inAttesa.GroupBy(r => r.Portata).OrderBy(g => g.Key))
            {
                var sep = righe.FirstOrDefault(r => Portate.IsSeparatoreReale(r) && r.Portata == portata.Key);
                string nomeSep = sep != null ? Portate.Nome(sep) : $"SEGUE {portata.Key}";
                var gruppi = portata.GroupBy(r => r.CentroProduzioneId).ToList();
                foreach (var g in gruppi)
                {
                    string nomeCentro = Stampe.NomeUscita(g.Key);
                    var st = InstradamentoStampa.Risolvi(Stampe, Tavolo.SalaId, g.Key);
                    // uscita senza stampante = scelta di non stampare: la portata si dà per partita, nessun avviso
                    if (st == null) { foreach (var r in g) r.VaiPartito = true; LogManager.Info($"VAI {nomeSep} {Titolo}: uscita {nomeCentro} senza stampante (non si stampa per scelta)"); continue; }
                    foreach (var r in g) r.VaiPartito = true;
                    var dati = new DatiComanda
                    {
                        NomeCentro = nomeCentro, CentroId = g.Key, NomeTavolo = NomeTavolo, NomeSala = NomeSala,
                        NomeSeparatore = nomeSep, Righe = g.ToList(), AltriCentri = null
                    };
                    dati.ConImpostazioni(Cfg, Stampe);
                    stampe.Add(new JobStampa
                    {
                        Tipo = TipoJob.Vai, Descrizione = $"VAI {nomeSep} {Titolo} → {nomeCentro}",
                        Stampante = nomeCentro, IP = st.IP, Porta = st.Porta, ControlloStato = st.ControlloStato,
                        Dati = Finitura.Applica(LayoutComanda.Vai(dati, Cfg.StileComandaProdotto, 0, Cfg.StileComandaVariante), st, Cfg.CicalinoComande)
                    });
                }
            }
            LogManager.Info($"VAI alla chiusura {Titolo}: {stampe.Count} stampe");
            return stampe;
        }

        /// <summary>Manda tutti i VAI rimasti, una portata dopo l'altra (come premere ⏩ AVANZA fino alla fine).</summary>
        public EsitoTavolo AvanzaTutte()
        {
            var tot = new EsitoTavolo();
            for (int giro = 0; giro < 20; giro++)
            {
                var a = PreparaAvanza();
                if (!a.Possibile)
                {
                    // separatore senza articoli in mezzo: si salta e si prosegue con le portate dopo
                    var dopo = Carrello.Righe.Where(r => Portate.IsSeparatoreReale(r) && r.Portata > Tavolo.PortataCorrente).Select(r => r.Portata).DefaultIfEmpty(0).Min();
                    if (dopo <= 0 || !PortateDaAvanzare) break;
                    Tavolo.PortataCorrente = dopo;
                    continue;
                }
                EsitoTavolo e;
                try { e = EseguiAvanza(a); }
                catch (Exception ex)
                {
                    // gli avvisi dei VAI già partiti non vanno persi
                    LogManager.Error($"AVANZA TUTTE {Titolo}: {ex.Message}");
                    tot.Avvisi.Add($"VAI {a.NomeSeparatore} NON partito: {ex.Message}. Riprova con ⏩ AVANZA.");
                    break;
                }
                tot.Avvisi.AddRange(e.Avvisi);
                tot.ComandeAccodate += e.ComandeAccodate;
            }
            return tot;
        }

        private EsitoTavolo EseguiAvanzaInterno(AnteprimaAvanza a)
        {
            var esito = new EsitoTavolo();
            var righe = Carrello.Righe;
            var stampe = new List<JobStampa>();
            if (!a.SenzaStampa)
            {
                var gruppi = righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.Portata == a.Portata && r.CentroProduzioneId > 0 && !r.VaiPartito)
                                  .GroupBy(r => r.CentroProduzioneId).ToList();
                foreach (var g in gruppi)
                {
                    string nomeCentro = Stampe.NomeUscita(g.Key);
                    var st = InstradamentoStampa.Risolvi(Stampe, Tavolo.SalaId, g.Key);
                    if (st == null) { foreach (var r in g) { r.Comandata = true; r.VaiPartito = true; } LogManager.Info($"VAI {Titolo}: uscita {nomeCentro} senza stampante (non si stampa per scelta)"); continue; }
                    // articoli della portata non ancora trasmessi: partono con il VAI (come il PC), solo se la stampante c'è (regola 12)
                    foreach (var r in g) { r.Comandata = true; r.VaiPartito = true; }
                    Dictionary<string, List<RigaScontrino>> altri = Cfg.StampaRiepilogoAltriCentri ? Stampe.AltriPer(g.Key, gruppi) : null;
                    var dati = new DatiComanda
                    {
                        NomeCentro = nomeCentro, CentroId = g.Key, NomeTavolo = NomeTavolo, NomeSala = NomeSala,
                        NomeSeparatore = a.NomeSeparatore, Righe = g.ToList(), AltriCentri = altri
                    };
                    dati.ConImpostazioni(Cfg, Stampe);
                    stampe.Add(new JobStampa
                    {
                        Tipo = TipoJob.Vai, Descrizione = $"VAI {a.NomeSeparatore} {Titolo} → {nomeCentro}",
                        Stampante = nomeCentro, IP = st.IP, Porta = st.Porta, ControlloStato = st.ControlloStato,
                        Dati = Finitura.Applica(LayoutComanda.Vai(dati, Cfg.StileComandaProdotto, 0, Cfg.StileComandaVariante), st, Cfg.CicalinoComande)
                    });
                }
            }
            Tavolo.PortataCorrente = a.Portata;
            Tavolo.UltimoVai = DateTime.Now;   // tempo "VAI" sulla mappa
            _archivio.Salva(Tavolo, righe.ToList(), stampe, storniPendenti: _storniPendenti);
            Sveglia(stampe);
            esito.ComandeAccodate = stampe.Count;
            LogManager.Info($"VAI {a.NomeSeparatore} {Titolo}: {stampe.Count} stampe in coda");
            return esito;
        }
    }
}
