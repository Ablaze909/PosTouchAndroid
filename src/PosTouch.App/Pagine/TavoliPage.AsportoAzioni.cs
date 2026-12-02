using PosTouch.App.Controlli;
using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;

namespace PosTouch.App.Pagine
{
    /// <summary>Scheda 🛵 ASPORTO — azioni sugli ordini: anteprima, menu sul dito tenuto, apertura, nuovo ordine.</summary>
    public partial class TavoliPage
    {
        // ══════════════ azioni ══════════════

        /// <summary>Dito tenuto (o ordine già pagato): cliente e cosa ha ordinato.</summary>
        private static async Task AnteprimaAsportoAsync(VoceAsporto v)
        {
            var righe = new List<string>();
            var a = v.Tavolo?.Asporto;
            if (a != null)
            {
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Indirizzo)) righe.Add($"📍 {a.Indirizzo}");
                if (a.Consegna && !string.IsNullOrWhiteSpace(a.Dettagli)) righe.Add($"     {a.Dettagli}");
                if (!string.IsNullOrWhiteSpace(a.Telefono)) righe.Add($"📞 {a.Telefono}");
                if (!string.IsNullOrWhiteSpace(a.NotaCliente)) righe.Add($"📝 {a.NotaCliente}");
                if (!string.IsNullOrWhiteSpace(a.NotaOrdine)) righe.Add($"❗ {a.NotaOrdine}");
            }
            else if (v.Registro != null)
            {
                if (v.Consegna && !string.IsNullOrWhiteSpace(v.Registro.Indirizzo)) righe.Add($"📍 {v.Registro.Indirizzo}");
                if (!string.IsNullOrWhiteSpace(v.Registro.Telefono)) righe.Add($"📞 {v.Registro.Telefono}");
            }
            if (righe.Count > 0) righe.Add("");

            // aggiunta: prima quello che è già pagato, poi quello da pagare
            if (v.Tavolo?.Asporto?.AggiuntaDi > 0)
            {
                OrdineAsporto orig = null;
                try { orig = ContestoCassa.Tavoli.OrdineRegistro(v.Tavolo.Asporto.AggiuntaDi); } catch { }
                if (orig != null)
                {
                    righe.Add($"✓ GIÀ PAGATO  € {orig.TotaleCent / 100m:N2}");
                    righe.AddRange((orig.Riepilogo ?? "").Split('\n').Where(x => x.Trim().Length > 0).Select(x => "   " + x.Trim()));
                    righe.Add("");
                    righe.Add($"➕ DA PAGARE  € {v.TotaleCent / 100m:N2}");
                }
            }
            if (v.Tavolo != null)
            {
                List<RigaScontrino> art;
                try { art = ContestoCassa.Tavoli.Righe(v.TavoloId).Where(r => r.Tipo == TipoRiga.Prodotto).ToList(); }
                catch { art = new List<RigaScontrino>(); }
                foreach (var r in art) righe.Add($"{r.Quantita:0.###} x {r.Descrizione}   € {r.ImportoCentesimi / 100m:N2}");
            }
            else if (!string.IsNullOrWhiteSpace(v.Registro?.Riepilogo)) righe.AddRange(v.Registro.Riepilogo.Split('\n'));
            righe.Add("");
            righe.Add(v.GiaPagatoCent > 0 ? $"TOTALE ORDINE € {(v.GiaPagatoCent + v.TotaleCent) / 100m:N2}  (da pagare € {v.TotaleCent / 100m:N2})"
                                         : $"TOTALE € {v.TotaleCent / 100m:N2}" + (v.Pagato ? "  ✓ PAGATO" : ""));
            if (!string.IsNullOrWhiteSpace(v.Fattorino)) righe.Add($"🛵 Fattorino: {v.Fattorino.ToUpperInvariant()}" + (v.Registro?.DaFattorino == true ? " (porta i soldi)" : ""));
            if (v.Pagato) righe.Add(v.DaEvadere ? "⏳ Pagato, NON ancora uscito" : "✅ Uscito");

            string tipo = v.Consegna ? "🛵 CONSEGNA" : "🚶 RITIRO";
            string ora = v.Orario.HasValue ? $" · ORE {v.Orario:HH:mm}" + (ArchivioTavoli.GiornataLavorativa(v.Orario.Value) != ArchivioTavoli.GiornataLavorativa() ? $" del {v.Orario:dd/MM}" : "") : "";
            await MessaggioBox.Info($"{tipo} N° {v.Numero}{ora}\n{v.Nome.ToUpperInvariant()}", string.Join("\n", righe));
        }

        // menu del dito tenuto: parte senza che nessuno ne aspetti l'esito, quindi gli errori si mostrano qui
        private async Task MenuAsportoAsync(VoceAsporto v)
        {
            try { await MenuAsportoInternoAsync(v); }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Menu ordine asporto N° {v?.Numero}: {ex}");
                await MessaggioBox.Errore("ASPORTO", $"Operazione non riuscita:\n{ex.Message}");
                RinfrescaAsporto();
            }
        }

        /// <summary>Dito tenuto su un ordine aperto: vedi ordine, scheda cliente (o salva come cliente), cambia cliente e orario.</summary>
        private async Task MenuAsportoInternoAsync(VoceAsporto v)
        {
            if (v.Pagato || v.Tavolo == null) { await AnteprimaAsportoAsync(v); return; }
            var a = v.Tavolo.Asporto ?? new DatiAsporto();
            Cliente c = null;
            if (a.ClienteId > 0) { try { c = ContestoCassa.Tavoli.LeggiCliente(a.ClienteId); } catch { c = null; } }
            var voci = new List<string> { "📋 VEDI ORDINE", c != null ? "✏️ SCHEDA CLIENTE" : "💾 SALVA COME CLIENTE", "🕒 CAMBIA CLIENTE O ORARIO" };
            // consegna da incassare al rientro: parte col fattorino senza scontrino
            bool affida = v.Consegna && CfgAsporto.UsaFattorini;   // anche un'aggiunta: il fattorino incassa la differenza
            if (affida) voci.Add(a.AffidatoId > 0 ? $"🛵 CAMBIA FATTORINO ({a.AffidatoNome.ToUpperInvariant()})" : "🛵 AFFIDA A… (incassa al rientro)");
            if (affida && a.AffidatoId > 0) voci.Add("↩ TOGLI AFFIDO (non è partita)");
            int scelta = await SceltaBox.Testi($"ORDINE N° {v.Numero}\n{v.Nome.ToUpperInvariant()}", voci, 1);
            if (scelta == 0) { await AnteprimaAsportoAsync(v); return; }
            if (scelta == 3 && affida) { await AffidaApertoAsync(v); return; }
            if (scelta == 4 && affida)
            {
                if (!await MessaggioBox.Domanda("TOGLI AFFIDO", $"La consegna N° {v.Numero} non è più affidata a {a.AffidatoNome.ToUpperInvariant()}.\n\nContinuare?")) return;
                try { await Task.Run(() => ContestoCassa.Tavoli.AffidaOrdine(v.TavoloId, 0, "")); }
                catch (Exception ex) { await MessaggioBox.Errore("AFFIDO", ex.Message); }
                RinfrescaAsporto();
                return;
            }
            DatiAsporto dati;
            if (scelta == 1)
            {
                // la scheda corretta (o creata dal "solo nome") aggiorna anche questo ordine
                var base_ = c ?? new Cliente { Nome = a.Nome, Telefono = a.Telefono, Via = Cliente.DividiIndirizzo(a.Indirizzo).via, Comune = Cliente.DividiIndirizzo(a.Indirizzo).comune, Note = a.NotaCliente };
                var salvato = await ClienteBox.Mostra(base_, a.Consegna, salva: true);
                if (salvato == null) return;
                dati = a.Copia();
                string dettagli = dati.Dettagli;
                dati.DaCliente(salvato);
                if (c == null && string.IsNullOrEmpty(dati.Dettagli)) dati.Dettagli = dettagli;
            }
            else if (scelta == 2)
            {
                dati = await AsportoBox.Chiedi(a, v.TavoloId);
                if (dati == null) return;
            }
            else return;
            try
            {
                var s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, v.Numero);
                var esito = s.ImpostaAsporto(dati);
                if (esito.Avvisi.Count > 0) await MessaggioBox.Avviso("⚠️ COMANDE", string.Join("\n\n", esito.Avvisi));
            }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Modifica ordine asporto: {ex}");
                await MessaggioBox.Errore("ASPORTO", $"Ordine NON aggiornato:\n{ex.Message}");
            }
            RinfrescaAsporto();
        }

        // ══════════════ 🛵 AFFIDA / RITIRATO ══════════════

        /// <summary>
        /// Consegna NON incassata che parte col fattorino (scontrino al rientro): si segna a chi è affidata e
        /// esce il foglio con "INCASSARE". Nei SOSPESI compare sotto il fattorino come "da incassare".
        /// </summary>
        private async Task AffidaApertoAsync(VoceAsporto v)
        {
            var f = await VenditaPage.ScegliFattorinoAsync($"🛵 A CHI AFFIDI LA CONSEGNA N° {v.Numero}?\n{v.Nome.ToUpperInvariant()}\n(i soldi li prende lui: scontrino al rientro)");
            if (f == null) return;
            string errore = null;
            try { await Task.Run(() => ContestoCassa.Tavoli.AffidaOrdine(v.TavoloId, f.Id, f.Nome)); }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Affida consegna: {ex}");
                await MessaggioBox.Errore("AFFIDA", $"Consegna NON affidata:\n{ex.Message}");
                return;
            }
            // affidata: un errore del foglio non la "disaffida" (prima il messaggio diceva NON affidata, ma lo era)
            try
            {
                var s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, v.Numero);
                errore = await s.FoglioConsegnaAsync(null, CfgAsporto.CopieFoglio, fattorino: f.Nome, automatico: true);
            }
            catch (Exception ex)
            {
                PosTouch.Core.Diagnostica.LogManager.Error($"Foglio consegna affidata: {ex}");
                errore = ex.Message;
            }
            PosTouch.Core.Diagnostica.LogManager.Info($"Consegna N° {v.Numero} affidata a {f.Nome} (da incassare al rientro)");
            if (errore != null) await MessaggioBox.Avviso("🧾 FOGLIO CONSEGNA", errore + "\n\nLa consegna è comunque affidata: nel foglio va scritto INCASSARE a mano.");
            if (!_soloEvasi)
                await MessaggioBox.Info("🛵 IN CONSEGNA", $"Consegna N° {v.Numero} affidata a {f.Nome.ToUpperInvariant()}: da incassare al rientro.\n\nTolta dall'elenco: la trovi in ✓ EVASI.");
            RinfrescaAsporto();
        }

        /// <summary>Ordine pagato in anticipo e non ancora uscito: RITIRATO / CONSEGNATA, AFFIDA (foglio "GIA' PAGATO"), vedi.</summary>
        private async Task MenuPagatoAsync(VoceAsporto v)
        {
            // un ordine pagato NON si riapre per incassare di nuovo: solo uscita, affido, aggiunta (si paga solo la differenza)
            var voci = new List<string> { v.Consegna ? "✅ CONSEGNATA" : "✅ RITIRATO" };
            bool affida = v.Consegna && CfgAsporto.UsaFattorini;
            if (affida) voci.Add(string.IsNullOrWhiteSpace(v.Fattorino) ? "🛵 AFFIDA A… (foglio GIÀ PAGATO)" : $"🛵 CAMBIA FATTORINO ({v.Fattorino.ToUpperInvariant()})");
            voci.Add("➕ AGGIUNGI ARTICOLI (si paga solo l'aggiunta)");
            voci.Add("📋 VEDI ORDINE");
            int k = await SceltaBox.Testi($"{(v.Consegna ? "🛵 CONSEGNA" : "🚶 RITIRO")} N° {v.Numero}  ·  ✓ PAGATO\n{v.Nome.ToUpperInvariant()}", voci, 1);
            if (k < 0) return;
            if (k == voci.Count - 2) { await AggiuntaAsync(v); return; }
            if (k == 0)
            {
                try { await Task.Run(() => ContestoCassa.Tavoli.SegnaEvaso(v.TavoloId)); }
                catch (Exception ex) { await MessaggioBox.Errore("ASPORTO", ex.Message); return; }
                RinfrescaAsporto();
                return;
            }
            if (affida && k == 1) { await AffidaPagatoAsync(v); return; }
            await AnteprimaAsportoAsync(v);
        }

        /// <summary>
        /// ➕ AGGIUNGI ARTICOLI a un ordine già pagato (il cliente richiama): si apre un'aggiunta con lo stesso numero e cliente,
        /// in cucina vanno solo gli articoli nuovi, si incassa solo la differenza; pagata, confluisce nell'ordine originale.
        /// </summary>
        private async Task AggiuntaAsync(VoceAsporto v)
        {
            if (_apertura || v.Registro == null) return;
            var o = v.Registro;
            TavoloAperto gia;
            try { gia = ContestoCassa.Tavoli.Aperti().FirstOrDefault(t => t.SalaId == ConfigSale.SalaAsporto && t.Occupato && t.Numero == o.Numero); }
            catch (Exception ex) { await MessaggioBox.Errore("AGGIUNTA", ex.Message); return; }
            // un'aggiunta già aperta per questo ordine: si riprende quella
            if (gia != null && gia.Asporto?.AggiuntaDi == o.TavoloId) { await ApriAsportoAsync(o.Numero); return; }
            if (gia != null) { await MessaggioBox.Avviso("AGGIUNTA", $"C'è già un altro ordine aperto con il N° {o.Numero}: chiudilo prima."); return; }
            _apertura = true;
            try
            {
                if (!await Navigazione.Chiudi(this)) return;
                SessioneTavolo s;
                try
                {
                    s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, o.Numero, o.Nome);
                    s.ImpostaAsporto(new DatiAsporto
                    {
                        Consegna = o.Consegna, Orario = o.SenzaOrario ? null : o.Orario, Nome = o.Nome, Indirizzo = o.Indirizzo, Telefono = o.Telefono,
                        Completo = true, AggiuntaDi = o.TavoloId
                    });
                    s.CreatoOra = true;   // pagata subito, con l'ordine non ancora uscito = anticipo anche lei
                    // l'aggiunta si fa solo su un ordine NON ancora uscito (menu dei PAGATI): non eredita mai un fattorino.
                    // Ordine già uscito o consegnato: dagli EVASI c'è 🆕 NUOVO ORDINE STESSO CLIENTE
                }
                catch (Exception ex) { await MessaggioBox.Errore("AGGIUNTA", $"Impossibile aprire l'aggiunta:\n{ex.Message}"); return; }
                PosTouch.Core.Diagnostica.LogManager.Info($"Aggiunta all'ordine pagato N° {o.Numero} (registro {o.TavoloId})");
                await ContestoCassa.PaginaVendita.ApriTavoloAsync(s);
            }
            finally { _apertura = false; }
        }

        /// <summary>Ordine evaso (vista ✓ EVASI): vedi ordine, oppure ↩ rimettilo tra quelli da fare (cliente non passato, fattorino tornato indietro).</summary>
        private async Task MenuEvasoAsync(VoceAsporto v)
        {
            if (!v.Pagato && v.Tavolo != null) { await MenuAffidataAsync(v); return; }
            // con i soldi in mano al fattorino (sospeso) non si torna indietro da qui: si gestisce in SOSPESI
            bool puoTornare = v.Registro != null && !v.Registro.DaFattorino;
            var voci = new List<string> { "📋 VEDI ORDINE" };
            if (puoTornare) voci.Add(v.Consegna ? "↩ NON CONSEGNATA (torna da fare)" : "↩ NON RITIRATO (torna da fare)");
            bool nuovo = v.Registro != null;
            if (nuovo) voci.Add("🆕 NUOVO ORDINE STESSO CLIENTE");
            int k = await SceltaBox.Testi($"{(v.Consegna ? "🛵 CONSEGNA" : "🚶 RITIRO")} N° {v.Numero}  ·  ✓ EVASO\n{v.Nome.ToUpperInvariant()}", voci, 1);
            if (k == 0) { await AnteprimaAsportoAsync(v); return; }
            if (nuovo && k == voci.Count - 1)
            {
                // ordine già uscito: niente aggiunta (soldi e fattorini di due consegne diverse), ma un ordine nuovo già compilato
                var o = v.Registro;
                var dati = new DatiAsporto { Consegna = o.Consegna, Nome = o.Nome, Indirizzo = o.Indirizzo, Telefono = o.Telefono };
                // scheda cliente (citofono, piano, note, storico ordini) ritrovata dal telefono, se c'è
                try
                {
                    string tel = (o.Telefono ?? "").Replace(" ", "");
                    var scheda = tel.Length < 5 ? null : (await Task.Run(() => ContestoCassa.Tavoli.CercaClienti(tel, 5)))
                        .FirstOrDefault(c => (c.Telefono ?? "").Replace(" ", "") == tel);
                    if (scheda != null) { dati.DaCliente(scheda); dati.Consegna = o.Consegna; }
                }
                catch (Exception ex) { PosTouch.Core.Diagnostica.LogManager.Warning($"Nuovo ordine stesso cliente: scheda non letta: {ex.Message}"); }
                await NuovoAsportoAsync(o.Consegna, dati);
                return;
            }
            if (k != 1) return;
            if (!await MessaggioBox.Domanda("↩ TORNA DA FARE", $"L'ordine N° {v.Numero} torna nell'elenco come PAGATO da far uscire.\n\nContinuare?")) return;
            try { await Task.Run(() => ContestoCassa.Tavoli.SegnaEvaso(v.TavoloId, false)); }
            catch (Exception ex) { await MessaggioBox.Errore("ASPORTO", ex.Message); return; }
            RinfrescaAsporto();
        }

        /// <summary>Consegna affidata da incassare (vista ✓ EVASI): vedi, 💶 INCASSA al rientro, ↩ NON PARTITA (torna tra quelle da fare).</summary>
        private async Task MenuAffidataAsync(VoceAsporto v)
        {
            var voci = new List<string> { "📋 VEDI ORDINE", "💶 INCASSA (è rientrato)", "↩ NON PARTITA (torna da fare)" };
            int k = await SceltaBox.Testi($"🛵 CONSEGNA N° {v.Numero}  ·  {v.Fattorino.ToUpperInvariant()} · DA INCASSARE\n{v.Nome.ToUpperInvariant()}", voci, 1);
            if (k == 0) { await AnteprimaAsportoAsync(v); return; }
            if (k == 1) { await ApriAsportoAsync(v.Numero); return; }
            if (k != 2) return;
            if (!await MessaggioBox.Domanda("↩ NON PARTITA", $"La consegna N° {v.Numero} non è più affidata a {v.Fattorino.ToUpperInvariant()} e torna tra quelle da fare.\n\nContinuare?")) return;
            try { await Task.Run(() => ContestoCassa.Tavoli.AffidaOrdine(v.TavoloId, 0, "")); }
            catch (Exception ex) { await MessaggioBox.Errore("AFFIDO", ex.Message); return; }
            RinfrescaAsporto();
        }

        /// <summary>Consegna già pagata in cassa che parte: nessun sospeso, foglio con "GIA' PAGATO" (dal riepilogo dell'ordine).</summary>
        private async Task AffidaPagatoAsync(VoceAsporto v)
        {
            var f = await VenditaPage.ScegliFattorinoAsync($"🛵 A CHI AFFIDI LA CONSEGNA N° {v.Numero}?\n{v.Nome.ToUpperInvariant()}\n(già pagata: il fattorino NON chiede soldi)");
            if (f == null) return;
            // già pagata: il fattorino non porta soldi → niente sospesi, e la consegna è uscita (va tra gli ✓ EVASI)
            try { await Task.Run(() => ContestoCassa.Tavoli.AffidaPagatoEUscito(v.TavoloId, f.Id, f.Nome)); }
            catch (Exception ex) { await MessaggioBox.Errore("AFFIDA", $"Consegna NON affidata:\n{ex.Message}"); return; }
            string errore = null;
            var o = v.Registro;
            if (CfgAsporto.FoglioAutomatico && o != null)
            {
                try
                {
                    var imp = ContestoCassa.Impostazioni;
                    var pre = imp.StampantePreconti(ConfigSale.SalaAsporto);
                    if (!pre.Assegnata) { }   // nessuna stampante = scelta di non stampare
                    else
                    {
                        var dati = new DatiAsporto { Consegna = true, Orario = o.Orario, Nome = o.Nome, Indirizzo = o.Indirizzo, Telefono = o.Telefono };
                        var una = PosTouch.Core.Stampa.LayoutConsegna.Crea(imp.IntestazioneConto1, o.Numero, dati, null, f.Nome, o.TavoloId, DateTime.Now,
                            SessioneTavolo.TestoPagamento(true, 0, 0), (o.Riepilogo ?? "").Split('\n'), o.TotaleCent);
                        var tutte = new List<byte>();
                        for (int i = 0; i < Math.Clamp(CfgAsporto.CopieFoglio, 1, 2); i++) tutte.AddRange(PosTouch.Core.Stampa.Finitura.Applica(una, pre, imp.Sale.CicalinoComande));
                        string err = await PosTouch.Core.Stampa.AccessoStampanti.InviaAsync(pre.IP, pre.Porta, tutte.ToArray(), TimeSpan.FromSeconds(10), pre.ControlloStato);
                        if (err != null) errore = $"Impossibile stampare su {pre.Descrizione}.\n{err}\n\nFoglio consegna NON stampato.";
                    }
                }
                catch (Exception ex) { errore = ex.Message; PosTouch.Core.Diagnostica.LogManager.Error($"Foglio consegna pagata: {ex}"); }
            }
            PosTouch.Core.Diagnostica.LogManager.Info($"Consegna N° {v.Numero} (già pagata) affidata a {f.Nome}");
            if (errore != null) await MessaggioBox.Avviso("🧾 FOGLIO CONSEGNA", errore + "\n\nDì al fattorino che è GIÀ PAGATA.");
            await MessaggioBox.Info("🛵 IN CONSEGNA", $"Consegna N° {v.Numero} affidata a {f.Nome.ToUpperInvariant()}.\n\n" +
                "Già pagata: il fattorino NON deve incassare nulla.\nTolta dall'elenco: la trovi in ✓ EVASI.");
            RinfrescaAsporto();
        }

        private Task ApriAsportoAsync(int numero)
        {
            var sala = Sale().FirstOrDefault(x => x.Id == ConfigSale.SalaAsporto);
            return sala == null ? Task.CompletedTask : ApriAsync(sala, numero);
        }

        /// <summary>
        /// ＋ NUOVO: con il cliente all'inizio si apre subito la maschera (annullata = nessun ordine, nessun numero usato);
        /// con il cliente a fine ordine si va diretti alla vendita e la maschera arriva alla porta.
        /// </summary>
        /// <param name="cliente">NUOVO ORDINE STESSO CLIENTE: nome, indirizzo e telefono già scritti (la maschera si apre sempre)</param>
        private async Task NuovoAsportoAsync(bool consegna, DatiAsporto cliente = null)
        {
            if (_apertura) return;
            _apertura = true;
            try
            {
                var dati = cliente ?? new DatiAsporto { Consegna = consegna };
                if (!CfgAsporto.ClienteAFineOrdine || cliente != null)
                {
                    dati = await AsportoBox.Chiedi(dati, 0);
                    if (dati == null) return;
                }
                // il numero si prende solo a mappa chiusa: se la navigazione non va, nessun numero sprecato
                if (!await Navigazione.Chiudi(this)) return;
                int numero;
                try { numero = ContestoCassa.Tavoli.ProssimoNumeroAsporto(); }
                catch (Exception ex) { await MessaggioBox.Errore("ASPORTO", $"Impossibile creare l'ordine:\n{ex.Message}"); return; }
                SessioneTavolo s;
                try
                {
                    s = ContestoCassa.ApriTavolo(ConfigSale.SalaAsporto, numero, dati.Nome);
                    s.ImpostaAsporto(dati);
                    s.CreatoOra = true;   // pagato adesso = pagamento in anticipo
                }
                catch (Exception ex) { await MessaggioBox.Errore("ASPORTO", $"Impossibile aprire l'ordine:\n{ex.Message}"); return; }
                await ContestoCassa.PaginaVendita.ApriTavoloAsync(s);
            }
            finally { _apertura = false; }
        }
    }
}
