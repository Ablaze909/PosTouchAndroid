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
        // ══════════════ 🔀 SPOSTA / 🔗 UNISCI ══════════════

        /// <summary>
        /// 🔀 SPOSTA: salva il tavolo (storni compresi, le righe nuove restano da comandare) e lo sposta;
        /// se la destinazione è occupata i tavoli si scambiano. Dopo si torna alla sala.
        /// </summary>
        public string Sposta(int salaDest, int numeroDest, string nomeDestinazione, bool soloSeLibero = false)
        {
            if (!Carrello.HaArticoli) throw new InvalidOperationException("Il tavolo è vuoto: non c'è niente da spostare.");
            string da = Titolo, daNome = NomeTavolo;
            var comandate = Carrello.Righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.Comandata && r.CentroProduzioneId > 0).Select(r => r.Copia()).ToList();
            EsciSenzaInvio();
            bool scambio;
            try { scambio = _archivio.SpostaTavolo(Tavolo.Id, salaDest, numeroDest, soloSeLibero); }
            catch
            {
                _chiusa = false;   // spostamento fallito: il tavolo resta aperto a video e deve continuare a salvarsi
                throw;
            }
            // in cucina il foglio ha il numero vecchio: un avviso ai reparti, così VAI e STORNO col numero nuovo si abbinano
            AvvisaCambioTavolo(comandate, daNome, nomeDestinazione);
            return scambio ? $"{da} ↔ {nomeDestinazione}" : $"Spostato da {da} a {nomeDestinazione}.";
        }

        /// <summary>🔗 UNISCI: le righe dei tavoli scelti vengono aggiunte a questo tavolo (comande già fatte restano comandate).</summary>
        public void Unisci(IEnumerable<long> tavoliId)
        {
            var ids = tavoliId.Where(id => id != Tavolo.Id).Distinct().ToList();
            // documento uscito o in corso su uno dei tavoli: errore SUBITO, prima di cambiare sconto, portate o tempi
            _archivio.ControllaUnibili(ids.Append(Tavolo.Id));
            // due tavoli con lo sconto: ne uscirebbero due blocchi sconto (il secondo non ricalcolato) e un totale sbagliato
            int conSconto = (Carrello.Righe.Any(r => r.Tipo == TipoRiga.Sconto) ? 1 : 0) + ids.Count(id => _archivio.Righe(id).Any(r => r.Tipo == TipoRiga.Sconto));
            if (conSconto > 1) throw new InvalidOperationException("Più di un tavolo ha lo sconto: togli lo sconto dagli altri tavoli prima di unirli, poi rifallo sul tavolo unito.");
            // sconto in percentuale: unito, si ricalcolerebbe anche sugli articoli degli altri tavoli (es. −4 € diventava −10 €)
            // → resta lo stesso importo, come sconto a valore
            var scontoMio = Carrello.Sconto;
            (int? pc, string descr) scontoPrima = (scontoMio?.ScontoPercentualeCent, scontoMio?.Descrizione);
            if (Carrello.Sconto is { ScontoPercentualeCent: int pcMio } mio)
            {
                mio.ScontoPercentualeCent = null;
                mio.Descrizione = $"SCONTO {pcMio / 100m:0.##}% (€ {-mio.PrezzoCentesimi / 100m:N2})";
                LogManager.Info($"UNISCI {Titolo}: sconto {pcMio / 100m:0.##}% trasformato in € {-mio.PrezzoCentesimi / 100m:N2}");
            }
            List<RigaScontrino> unite;
            int portataMinima = Tavolo.PortataCorrente;
            var daAvvisare = new List<(string da, List<RigaScontrino> righe)>();
            try
            {
                SalvaBozza();
                // righe di ogni tavolo con la SUA portata (calcolata sul tavolo da solo), prima di spostarle
                var mie = Carrello.Righe.ToList();
                SegnaVaiGiaPartiti(mie, Tavolo.PortataCorrente);
                var perTavolo = new List<IList<RigaScontrino>> { mie };
                var aperti = _archivio.Aperti();
                foreach (long id in ids)
                {
                    var r = _archivio.Righe(id);
                    foreach (var sc in r.Where(x => x.Tipo == TipoRiga.Sconto && x.ScontoPercentualeCent.HasValue))
                    {
                        sc.Descrizione = $"SCONTO {sc.ScontoPercentualeCent.Value / 100m:0.##}% (€ {-sc.PrezzoCentesimi / 100m:N2})";
                        sc.ScontoPercentualeCent = null;
                    }
                    Portate.Assegna(r, Carrello.SeparatoriPortate);
                    var altro = aperti.FirstOrDefault(t => t.Id == id);
                    int sua = altro?.PortataCorrente ?? 0;
                    if (altro != null)
                    {
                        // tempi e tazzina: valgono i più recenti / basta che uno dei tavoli abbia il fine pasto
                        if (altro.UltimoOrdine > (Tavolo.UltimoOrdine ?? DateTime.MinValue)) Tavolo.UltimoOrdine = altro.UltimoOrdine;
                        if (altro.UltimoVai > (Tavolo.UltimoVai ?? DateTime.MinValue)) Tavolo.UltimoVai = altro.UltimoVai;
                        Tavolo.FinePasto |= altro.FinePasto;
                    }
                    SegnaVaiGiaPartiti(r, sua);
                    portataMinima = Math.Min(portataMinima, sua);
                    perTavolo.Add(r);
                    if (altro != null) daAvvisare.Add((NomeDi(altro), r.Where(x => x.Tipo == TipoRiga.Prodotto && x.Comandata && x.CentroProduzioneId > 0).Select(x => x.Copia()).ToList()));
                }
                // lista unita calcolata PRIMA di toccare l'archivio: se qualcosa va storto non si perde niente
                unite = UnioneTavoli.Unisci(perTavolo, Carrello.SeparatoriPortate);
                _archivio.UnisciTavoli(Tavolo.Id, ids);
            }
            catch
            {
                // unione non fatta (archivio): lo sconto del tavolo torna in percentuale com'era (prima restava in euro)
                if (scontoMio != null && scontoPrima.pc.HasValue)
                {
                    scontoMio.ScontoPercentualeCent = scontoPrima.pc;
                    scontoMio.Descrizione = scontoPrima.descr;
                    try { SalvaBozza(); } catch (Exception ex) { LogManager.Warning($"UNISCI annullata: sconto non risalvato: {ex.Message}"); }
                }
                throw;
            }
            // portata corrente = quella del tavolo più indietro: così nessun VAI resta da fare, e i piatti
            // dell'altro tavolo già partiti (VaiPartito) non vengono rimandati in cucina
            Tavolo.PortataCorrente = portataMinima;
            try { Carrello.Carica(unite); }
            catch
            {
                // l'archivio è già unito: a video si rimette quello che c'è nel database, così il prossimo salvataggio
                // non cancella le righe dei tavoli uniti
                Carrello.Carica(_archivio.Righe(Tavolo.Id));
                throw;
            }
            // anche gli storni in sospeso dei tavoli uniti (altrimenti il prossimo salvataggio li cancellerebbe)
            _storniPendenti.Clear();
            _storniPendenti.AddRange(_archivio.StorniPendenti(Tavolo.Id));
            SalvaBozza();   // ordine per portata e portata corrente salvati subito
            foreach (var (da, righeAltro) in daAvvisare)
                AvvisaCambioTavolo(righeAltro, da, NomeTavolo);
            LogManager.Info($"UNISCI in {Titolo}: {Carrello.Righe.Count(r => r.Tipo == TipoRiga.Prodotto)} articoli");
        }

        /// <summary>Nome del tavolo unito com'era sulla sua comanda: un conto cliente resta "CONTO 3" (o il nome del cliente).</summary>
        private static string NomeDi(TavoloAperto t) => t.SalaId == ConfigSale.SalaConti
            ? (string.IsNullOrWhiteSpace(t.NomeCliente) ? $"CONTO {t.Numero}" : t.NomeCliente)
            : $"TAVOLO {t.Numero}";

        /// <summary>
        /// Foglio corto ai reparti che hanno già la comanda: "TAVOLO 5 → ORA TAVOLO 12". Un errore non ferma lo spostamento.
        /// </summary>
        private void AvvisaCambioTavolo(List<RigaScontrino> comandate, string da, string a)
        {
            if (!Cfg.AbilitaComande || comandate.Count == 0 || string.Equals(da, a, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var stampe = new List<JobStampa>();
                foreach (var g in comandate.GroupBy(r => r.CentroProduzioneId))
                {
                    string nomeCentro = Stampe.NomeUscita(g.Key);
                    var st = InstradamentoStampa.Risolvi(Stampe, Tavolo.SalaId, g.Key);
                    if (st == null) continue;
                    var dati = new DatiComanda
                    {
                        NomeCentro = nomeCentro, CentroId = g.Key, NomeTavolo = a, NomeSala = NomeSala,
                        Variazioni = new List<string> { "CAMBIO TAVOLO", $"ERA: {da.ToUpperInvariant()}", $"ORA: {a.ToUpperInvariant()}" }
                    };
                    dati.ConImpostazioni(Cfg, Stampe);
                    stampe.Add(new JobStampa
                    {
                        Tipo = TipoJob.Comanda, Descrizione = $"CAMBIO TAVOLO {da} → {a} → {nomeCentro}",
                        Stampante = nomeCentro, IP = st.IP, Porta = st.Porta, ControlloStato = st.ControlloStato,
                        Dati = Finitura.Applica(LayoutComanda.Variazione(dati, Cfg.StileComandaProdotto, false, Cfg.StileComandaVariante), st, Cfg.CicalinoComande)
                    });
                }
                if (stampe.Count == 0) return;
                _archivio.AccodaStampe(stampe);
                Sveglia(stampe);
            }
            catch (Exception ex) { LogManager.Warning($"Avviso cambio tavolo {da} → {a} non accodato: {ex.Message}"); }
        }

        /// <summary>Piatti comandati di portate già avanzate su quel tavolo: il loro VAI è partito (anche per tavoli di versioni precedenti).</summary>
        private static void SegnaVaiGiaPartiti(IEnumerable<RigaScontrino> righe, int portataCorrente)
        {
            foreach (var r in righe)
                if (r.Tipo == TipoRiga.Prodotto && r.Comandata && r.Portata > 0 && r.Portata <= portataCorrente) r.VaiPartito = true;
        }

        // ══════════════ 🧾 FOGLIO CONSEGNA (asporto a domicilio) ══════════════

        /// <summary>
        /// Foglio consegna sulla stampante preconti dell'asporto. <paramref name="righe"/>: quelle del documento appena emesso
        /// (null = l'ordine a video). Restituisce null se stampato.
        /// </summary>
        /// <summary>Riga per il fattorino sul foglio: soldi da prendere o niente.</summary>
        public static string TestoPagamento(bool giaPagato, int contantiCent, int cartaCent)
        {
            string E(int c) => (c / 100m).ToString("F2", new System.Globalization.CultureInfo("it-IT"));
            if (giaPagato) return "GIA' PAGATO";
            if (contantiCent <= 0 && cartaCent > 0) return $"CARTA EURO {E(cartaCent)}";
            return $"INCASSARE EURO {E(contantiCent + cartaCent)}";
        }

        /// <param name="pagamento">riga per il fattorino (<see cref="TestoPagamento"/>); null = "INCASSARE" col totale</param>
        /// <param name="fattorino">nome sul foglio; null = quello del tavolo</param>
        /// <param name="automatico">stampa automatica (chiusura, AFFIDA): senza stampante PRECONTI non si stampa e non si avvisa (scelta)</param>
        public async Task<string> FoglioConsegnaAsync(IList<RigaScontrino> righe = null, int copie = 1, string pagamento = null, string fattorino = null, bool automatico = false)
        {
            var imp = _impostazioni();
            if (!IsAsporto || Tavolo.Asporto?.Consegna != true) return "Il foglio consegna è solo per le consegne a domicilio.";
            righe ??= Carrello.Fotografia();
            if (!righe.Any(r => r.Tipo == TipoRiga.Prodotto)) return "Non ci sono articoli.";
            var pre = imp.StampantePreconti(Tavolo.SalaId);
            if (!pre.Assegnata) return automatico ? null : "Nessuna stampante PRECONTI impostata.\n\nImpostala in IMPOSTAZIONI → 🍽️ SALE E STAMPE → 🖨️ OPZIONI DI STAMPA.";
            int tot = righe.Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi);
            // aggiunta a un ordine già pagato: sul foglio anche quello che c'era già (pagato), il totale e "INCASSARE" sono dell'aggiunta
            List<string> giaPagato = null;
            if (Tavolo.Asporto?.AggiuntaDi > 0)
            {
                var orig = _archivio.OrdineRegistro(Tavolo.Asporto.AggiuntaDi);
                if (orig != null)
                {
                    giaPagato = new List<string> { $"GIA' PAGATO (euro {orig.TotaleCent / 100m:F2}):" };
                    giaPagato.AddRange((orig.Riepilogo ?? "").Split('\n').Where(x => x.Trim().Length > 0).Select(x => "  " + x.Trim()));
                    giaPagato.Add("AGGIUNTA:");
                }
            }
            var una = LayoutConsegna.Crea(imp.IntestazioneConto1, Tavolo.Numero, Tavolo.Asporto, righe, fattorino ?? Tavolo.FattorinoNome, Tavolo.Id, DateTime.Now,
                                          pagamento ?? TestoPagamento(false, tot, 0), giaPagato);
            var tutte = new List<byte>();
            for (int i = 0; i < Math.Clamp(copie, 1, 2); i++) tutte.AddRange(Finitura.Applica(una, pre, imp.Sale.CicalinoComande));
            string errore = await AccessoStampanti.InviaAsync(pre.IP, pre.Porta, tutte.ToArray(), TimeSpan.FromSeconds(10), pre.ControlloStato);
            return errore == null ? null : $"Impossibile stampare su {pre.Descrizione}.\n{errore}\n\nFoglio consegna NON stampato.";
        }

        // ══════════════ 📋 PRECONTO ══════════════

        /// <summary>Preconto sulla termica (non salvato come conto); il tavolo diventa giallo. Restituisce null se ok.</summary>
        public async Task<string> PrecontoAsync()
        {
            var imp = _impostazioni();
            if (!imp.AbilitaStampanteTermica) return "Stampante termica disabilitata.";
            var righe = Carrello.Fotografia();
            if (!righe.Any(r => r.Tipo == TipoRiga.Prodotto)) return "Non ci sono articoli.";
            if (righe.Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi) <= 0) return "Totale non valido.";
            var pre = imp.StampantePreconti(Tavolo.SalaId);
            if (!pre.Assegnata) return "Nessuna stampante PRECONTI impostata.\n\nImpostala in IMPOSTAZIONI → 🍽️ SALE E STAMPE → 🖨️ OPZIONI DI STAMPA.";
            var dati = Finitura.Applica(LayoutConto.Crea(imp.DescrizioneLungaConto ? LayoutConto.ConDescrizioneLunga(righe) : righe, 0, imp.IntestazioneConto1, imp.IntestazioneConto2, imp.IntestazioneConto3, imp.AccorpaRigheConto, DateTime.Now, varianti: imp.VariantiSuConto,
                                        coperti: imp.StampaMediaPerCoperto ? Coperti(righe) : 0, cliente: RigheClienteConto, piede: imp.PiedeConto()),
                                        pre, imp.Sale.CicalinoComande);
            string errore = await AccessoStampanti.InviaAsync(pre.IP, pre.Porta, dati, TimeSpan.FromSeconds(10), pre.ControlloStato);
            if (errore != null) return $"Impossibile stampare su {pre.Descrizione}.\n{errore}\n\nPreconto NON stampato.";
            Tavolo.Preconto = true;
            _firmaPreconto = FirmaConto();
            SalvaBozza();
            return null;
        }
    }
}
