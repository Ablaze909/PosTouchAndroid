using PosTouch.App.Dialoghi;
using PosTouch.App.Servizi;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;
using PosTouch.Core.Vendita;

namespace PosTouch.App.Pagine
{
    /// <summary>
    /// VenditaPage — scontrino o conto "in corso" sul tavolo: segno scritto prima di mandarlo, tolto se di sicuro non è
    /// uscito. Se l'app si chiude a metà, alla riapertura del tavolo si chiede se è stato STAMPATO: SÌ chiude il tavolo
    /// e registra l'incasso (senza un secondo scontrino), NO toglie il segno e si paga normalmente.
    /// Al banco non serve: lo scontrino in corso non sopravvive alla chiusura dell'app.
    /// </summary>
    public partial class VenditaPage
    {
        /// <summary>Scrive il segno sul tavolo (righe salvate prima). Restituisce il riferimento, null al banco o se non scritto.</summary>
        private async Task<string> SegnaInCorsoAsync(string tipo, Pagamento pagamento, List<RigaScontrino> righe)
        {
            var s = _sessione;
            if (s?.Tavolo == null) return null;
            var t = s.Tavolo;
            var d = new DocumentoInCorso
            {
                Tipo = tipo,
                Metodo = pagamento?.Metodo ?? "",
                TotaleCent = righe.Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi),
                VersatoCent = pagamento?.VersatoCent ?? 0,
                MistoContantiCent = pagamento?.MistoContantiCent ?? 0,
                Riferimento = Guid.NewGuid().ToString("N"),
                Ora = DateTime.Now,
                FattorinoId = t.FattorinoId,
                FattorinoNome = t.FattorinoNome ?? "",
                EvasoOra = t.EvasoOra
            };
            try
            {
                // le righe a video salvate insieme al segno: alla riapertura sono quelle del documento
                await Task.Run(() => { s.SalvaBozza(); ContestoCassa.Tavoli.SegnaDocumentoInCorso(t.Id, d); });
                return d.Riferimento;
            }
            catch (Exception ex)
            {
                // il pagamento va avanti lo stesso (come prima di questo segno)
                LogManager.Warning($"Segno documento in corso non scritto su {s.NomeTavolo}: {ex.Message}");
                return null;
            }
        }

        /// <summary>Documento di sicuro NON uscito: via il segno.</summary>
        private async Task TogliInCorsoAsync()
        {
            var t = _sessione?.Tavolo;
            if (t == null) return;
            try { await Task.Run(() => ContestoCassa.Tavoli.TogliDocumentoInCorso(t.Id)); }
            catch (Exception ex) { LogManager.Warning($"Segno documento in corso non tolto: {ex.Message}"); }
        }

        /// <summary>
        /// All'apertura del tavolo e prima di ogni documento. true = si continua normalmente (nessun segno, o NON uscito);
        /// false = gestito qui (tavolo chiuso e ritorno in sala, oppure lasciato com'è).
        /// </summary>
        /// <param name="primaDelDocumento">chiamato da CASSA/CONTO: se l'archivio non si legge ci si ferma (non si rischia il doppio)</param>
        private async Task<bool> ControllaDocumentoInCorsoAsync(bool primaDelDocumento = false)
        {
            var s = _sessione;
            if (s?.Tavolo == null) return true;
            DocumentoInCorso d;
            bool registrato;
            try
            {
                (d, registrato) = await Task.Run(() =>
                {
                    var x = ContestoCassa.Tavoli.LeggiDocumentoInCorso(s.Tavolo.Id);
                    return (x, x != null && ContestoCassa.Vendite.EsisteRiferimento(x.Riferimento));
                });
            }
            catch (Exception ex)
            {
                LogManager.Warning($"Controllo documento in corso: {ex.Message}");
                if (!primaDelDocumento) return true;
                await MessaggioBox.Errore("ARCHIVIO TAVOLI", $"Non riesco a controllare se per questo tavolo un documento è già uscito:\n{ex.Message}\n\nRiprova tra qualche secondo.");
                return false;
            }
            if (d == null || !ReferenceEquals(s, _sessione)) return true;

            string chi = s.IsAsporto ? $"l'ordine N° {s.Tavolo.Numero}" : s.NomeTavolo;
            string diverso = Carrello.TotaleCent != d.TotaleCent
                ? $"\n\n⚠️ Gli articoli adesso valgono € {Carrello.TotaleCent / 100m:N2}: controllali."
                : "";
            LogManager.Warning($"DOCUMENTO IN CORSO trovato su {s.NomeTavolo}: {d.Descrizione} alle {d.Ora:HH:mm} ({(registrato ? "registrato" : "da confermare")})");
            if (registrato)
            {
                // registrato nello storico = uscito di sicuro: il tavolo si chiude, niente domanda
                // "incassato" e non "uscito": può essere anche una vendita salvata senza scontrino o un conto senza stampa
                await MessaggioBox.Info("⚠️ GIÀ INCASSATO",
                    $"Per {chi} alle {d.Ora:HH:mm} risulta già INCASSATO:\n{d.Descrizione}\n\nL'app si era chiusa prima di chiudere il tavolo: ora si chiude (niente secondo documento).{diverso}");
                if (!await ChiudiRecuperatoAsync(d, giaRegistrato: true)) await TornaAllaSalaAsync();   // mai restare a pagarlo di nuovo
                return false;
            }
            bool uscito = await MessaggioBox.DomandaFiscale("⚠️ DOCUMENTO DA VERIFICARE",
                $"Alle {d.Ora:HH:mm} per {chi} stava uscendo:\n{d.Descrizione}\n\nma l'app si è chiusa prima di finire.{diverso}\n\nÈ stato STAMPATO?");
            if (!ReferenceEquals(s, _sessione)) return false;   // nel frattempo la pagina è passata ad altro: si rifà alla riapertura
            if (!uscito)
            {
                LogManager.Warning($"Documento in corso su {s.NomeTavolo}: NON uscito (risposta dell'operatore)");
                await TogliInCorsoAsync();
                return true;
            }
            // incasso non registrato o tavolo non chiuso: si torna in sala, il segno resta e la domanda si ripete alla riapertura
            if (!await ChiudiRecuperatoAsync(d, giaRegistrato: false)) await TornaAllaSalaAsync();
            return false;
        }

        /// <summary>Documento uscito: registra l'incasso (se manca) e chiude il tavolo come dopo un pagamento normale. false = non fatto.</summary>
        private async Task<bool> ChiudiRecuperatoAsync(DocumentoInCorso d, bool giaRegistrato)
        {
            if (_venditaAvviata || _sessione?.Tavolo == null) return false;
            _venditaAvviata = true;
            try
            {
                var righe = Carrello.Fotografia();
                var t = _sessione.Tavolo;
                // asporto: fattorino e "uscito adesso" come al momento del pagamento (non si richiede)
                (t.FattorinoId, t.FattorinoNome, t.EvasoOra) = (d.FattorinoId, d.FattorinoNome ?? "", d.EvasoOra);
                bool conto = d.Tipo == DocumentoInCorso.Conto;
                Pagamento pag = conto ? null
                    : d.Metodo == MetodiPagamento.Carta ? Pagamento.Carta()
                    : d.Metodo == MetodiPagamento.Misto ? Pagamento.Misto(d.MistoContantiCent)
                    : Pagamento.Contanti();   // il resto è già stato dato: il versato non serve (e non deve bloccare la registrazione)
                if (!giaRegistrato)
                {
                    if (conto)
                    {
                        var e = await Task.Run(() => ContestoCassa.ServizioConto.RegistraRecuperato(righe, d.Riferimento));
                        if (e.Stato == PosTouch.Core.Conti.StatoConto.NonStampato) { await MessaggioBox.Errore(e.Titolo, e.Messaggio); return false; }
                        if (e.Stato == PosTouch.Core.Conti.StatoConto.StampatoSenzaArchivio) await MessaggioBox.Errore(e.Titolo, e.Messaggio);
                    }
                    else
                    {
                        var e = await Task.Run(() => ContestoCassa.ServizioVendita.RegistraRecuperata(righe, pag, d.Riferimento));
                        if (e.Stato == StatoEsito.Fallito) { await MessaggioBox.Errore(e.Titolo, e.Messaggio); return false; }
                        if (e.Stato == StatoEsito.RiuscitoSenzaArchivio) await MessaggioBox.Avviso("ATTENZIONE", e.Messaggio);
                    }
                }
                ImpostaSospeso(pag, righe);
                var esitoTavolo = await ChiudiTavoloPagatoAsync(righe);
                if (!_chiusuraFallita) await FoglioAutomaticoAsync(righe);
                SvuotaScontrino();
                await DopoPagamentoAsync(esitoTavolo);
                return true;
            }
            finally { _venditaAvviata = false; }
        }
    }
}
