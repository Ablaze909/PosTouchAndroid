using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Dati;
using PosTouch.Core.Diagnostica;
using PosTouch.Core.Modelli;
using PosTouch.Core.Stampa;

namespace PosTouch.Core.Conti
{
    public enum StatoConto
    {
        /// <summary>Stampato e salvato.</summary>
        Stampato,
        /// <summary>Stampato ma non salvato in archivio (errore database).</summary>
        StampatoSenzaArchivio,
        /// <summary>Non è uscito nulla (stampante non raggiungibile o dati non validi): lo scontrino resta a video.</summary>
        NonStampato,
        /// <summary>Connessione caduta durante l'invio: decide l'operatore guardando la stampante.</summary>
        Incerto
    }

    public class EsitoConto
    {
        public StatoConto Stato { get; set; }
        public string Titolo { get; set; } = "";
        public string Messaggio { get; set; } = "";
        public int Numero { get; set; }
        /// <summary>Conto CERTAMENTE non stampato (stampante irraggiungibile o non pronta): si può riprovare o salvarlo senza stampa.</summary>
        public bool SenzaStampaPossibile { get; set; }
        internal List<RigaScontrino> Righe { get; set; }
        internal DateTime Quando { get; set; }
        internal string Riferimento { get; set; }

        internal static EsitoConto Errore(string titolo, string messaggio) =>
            new EsitoConto { Stato = StatoConto.NonStampato, Titolo = titolo, Messaggio = messaggio };
    }

    /// <summary>
    /// Tasto CONTO (btnConto_Click del PC): conto non fiscale sulla termica in rete,
    /// numero progressivo e salvataggio nello storico (tabelle Conti/ContiRighe).
    /// </summary>
    public class ServizioConto
    {
        private readonly Func<Impostazioni> _impostazioni;
        private readonly ArchivioVendite _archivio;
        private int _inCorso;

        public ServizioConto(Func<Impostazioni> impostazioni, ArchivioVendite archivio)
        {
            _impostazioni = impostazioni;
            _archivio = archivio;
        }

        public bool InCorso => Volatile.Read(ref _inCorso) == 1;

        /// <param name="salaId">Sala del conto (Banco = <see cref="ConfigStampe.SalaBanco"/>): decide la stampante PRECONTI.</param>
        /// <param name="eliminacode">Comanda da banco: numero stampato sul conto (0 = nessuno).</param>
        /// <param name="riferimento">Conto partito da un tavolo: segno uguale a quello scritto sul tavolo (va col conto nello storico).</param>
        public async Task<EsitoConto> StampaAsync(List<RigaScontrino> righe, int salaId = ConfigStampe.SalaBanco, int eliminacode = 0, IList<string> cliente = null, string riferimento = null)
        {
            if (Interlocked.CompareExchange(ref _inCorso, 1, 0) != 0)
                return EsitoConto.Errore("ATTENDERE", "Stampa in corso...\nAttendere il completamento.");
            bool preso = false;
            string ipPreso = null; int portaPresa = 0;
            try
            {
                var cfg = _impostazioni();
                if (!cfg.AbilitaStampanteTermica)
                    return EsitoConto.Errore("FUNZIONE DISABILITATA",
                        "La stampante termica è disabilitata nelle impostazioni.\n\nAbilitala per poter stampare conti.");
                if (!righe.Any(r => r.Tipo == TipoRiga.Prodotto))
                    return EsitoConto.Errore("ATTENZIONE", "Lo scontrino è vuoto!\n\nAggiungi almeno un prodotto prima di stampare il conto.");
                int totale = righe.Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi);
                if (totale <= 0)
                    return EsitoConto.Errore("TOTALE NON VALIDO", "Non è possibile stampare un conto con totale negativo o zero!");

                var pre = cfg.StampantePreconti(salaId);
                if (!pre.Assegnata)
                    return EsitoConto.Errore("STAMPANTE NON IMPOSTATA", "Nessuna stampante PRECONTI impostata.\n\nImpostala in IMPOSTAZIONI → 🍽️ SALE E STAMPE → 🖨️ OPZIONI DI STAMPA.");
                preso = await AccessoStampanti.PrendiAsync(pre.IP, pre.Porta, TimeSpan.FromSeconds(10));
                ipPreso = pre.IP; portaPresa = pre.Porta;
                if (!preso) return EsitoConto.Errore("STAMPANTE OCCUPATA", "La stampante sta eseguendo un'altra stampa.\nRiprovare tra qualche secondo.");

                using var st = new StampanteTermica(pre.IP, pre.Porta);
                if (!await st.ConnettiAsync())
                    return NonStampabile(EsitoConto.Errore("STAMPANTE NON RAGGIUNGIBILE",
                        $"{st.UltimoErrore}\n\nIl conto NON è stato stampato."));
                if (pre.ControlloStato && await st.ControllaStatoAsync() is string problema)
                    return NonStampabile(EsitoConto.Errore("STAMPANTE NON PRONTA", $"{problema}\n\nIl conto NON è stato stampato."));

                // Numero preso solo a stampante collegata: se non si collega il numero non va perso
                int numero = _archivio.ProssimoNumeroConto();
                var quando = DateTime.Now;
                var dati = Finitura.Applica(LayoutConto.Crea(cfg.DescrizioneLungaConto ? LayoutConto.ConDescrizioneLunga(righe) : righe, numero, cfg.IntestazioneConto1, cfg.IntestazioneConto2, cfg.IntestazioneConto3,
                                            cfg.AccorpaRigheConto, quando, stampaNumero: cfg.StampaNumeroConto, varianti: cfg.VariantiSuConto, eliminacode: eliminacode,
                                            coperti: cfg.StampaMediaPerCoperto ? Coperti(righe, cfg.Sale?.SalaDa(salaId)?.CopertoProdottoId ?? 0) : 0, cliente: cliente, piede: cfg.PiedeConto()),
                                            pre, cfg.Sale.CicalinoComande);
                try
                {
                    await st.InviaAsync(dati);
                }
                catch (Exception ex)
                {
                    LogManager.Error($"Conto N. {numero}: invio interrotto: {ex.Message}");
                    return new EsitoConto
                    {
                        Stato = StatoConto.Incerto, Numero = numero, Righe = righe, Quando = quando, Riferimento = riferimento,
                        Titolo = "VERIFICARE IL CONTO",
                        Messaggio = $"La comunicazione con la stampante si è interrotta durante la stampa del conto N. {numero}.\n\n" +
                                    $"Totale: € {totale / 100m:N2}"
                    };
                }
                LogManager.Info($"Conto N. {numero} stampato: €{totale / 100m:F2}");
                return Registra(righe, numero, quando, true, riferimento);
            }
            catch (Exception ex)
            {
                LogManager.Error($"Conto: errore imprevisto: {ex}");
                // l'invio ha un suo catch (Incerto): qui si arriva solo prima di mandare il conto alla stampante.
                // Errore dell'archivio (numero conto): SALVA SENZA STAMPA fallirebbe allo stesso modo → solo RIPROVA
                bool archivio = ex is Microsoft.Data.Sqlite.SqliteException || ex.InnerException is Microsoft.Data.Sqlite.SqliteException;
                var err = EsitoConto.Errore("ERRORE STAMPA CONTO", PosTouch.Core.Diagnostica.ErroriRete.Testo(ex));
                return archivio ? err : NonStampabile(err);
            }
            finally
            {
                if (preso) AccessoStampanti.Rilascia(ipPreso, portaPresa);
                Interlocked.Exchange(ref _inCorso, 0);
            }
        }

        private static EsitoConto NonStampabile(EsitoConto e) { e.SenzaStampaPossibile = true; return e; }

        /// <summary>SALVA SENZA STAMPA (come il PC): il conto prende il suo numero e si registra come non stampato.</summary>
        public EsitoConto SalvaNonStampato(List<RigaScontrino> righe, string riferimento = null)
        {
            int numero;
            try { numero = _archivio.ProssimoNumeroConto(); }
            catch (Exception ex)
            {
                LogManager.Error($"Conto senza stampa: numero non assegnato: {ex.Message}");
                return EsitoConto.Errore("CONTO NON SALVATO", "Non è stato possibile salvare il conto (archivio non disponibile).\n\nLo scontrino resta a video: riprova tra poco.");
            }
            LogManager.Warning($"Conto N. {numero} salvato SENZA STAMPA: €{righe.Where(r => r.ContaNelTotale).Sum(r => r.ImportoCentesimi) / 100m:F2}");
            var e = Registra(righe, numero, DateTime.Now, false, riferimento);
            if (e.Stato == StatoConto.Stampato) { e.Titolo = "CONTO SALVATO"; e.Messaggio = $"Conto N. {numero} salvato, NON stampato."; }
            else   // né stampato né salvato: resta a video (prima diceva "stampato" e chiudeva)
                e = EsitoConto.Errore("CONTO NON SALVATO", "Non è stato possibile salvare il conto (archivio non disponibile).\n\nLo scontrino resta a video: riprova tra poco.");
            return e;
        }

        /// <summary>Stato Incerto: l'operatore conferma che il conto è uscito → si salva con lo stesso numero.</summary>
        public EsitoConto ConfermaContoStampato(EsitoConto incerto)
        {
            if (incerto?.Righe == null) return incerto;
            LogManager.Warning($"Conto N. {incerto.Numero} confermato a mano dall'operatore");
            return Registra(incerto.Righe, incerto.Numero, incerto.Quando, true, incerto.Riferimento);
        }

        /// <summary>
        /// Riapertura di un tavolo col conto "in corso" e l'operatore che dice che è USCITO: si salva con un numero nuovo
        /// (quello stampato non è noto) e lo stesso riferimento.
        /// </summary>
        public EsitoConto RegistraRecuperato(List<RigaScontrino> righe, string riferimento)
        {
            int numero;
            try { numero = _archivio.ProssimoNumeroConto(); }
            catch (Exception ex)
            {
                LogManager.Error($"Conto recuperato: numero non assegnato: {ex.Message}");
                return EsitoConto.Errore("CONTO NON SALVATO", "Non è stato possibile salvare il conto (archivio non disponibile).\n\nRiprova tra poco.");
            }
            LogManager.Warning($"Conto {riferimento} confermato USCITO alla riapertura del tavolo: salvato come N. {numero}");
            return Registra(righe, numero, DateTime.Now, true, riferimento);
        }

        private EsitoConto Registra(List<RigaScontrino> righe, int numero, DateTime quando, bool stampato, string riferimento = null)
        {
            try
            {
                _archivio.SalvaConto(righe, numero, quando, stampato, riferimento);
                return new EsitoConto { Stato = StatoConto.Stampato, Numero = numero, Titolo = "CONTO STAMPATO" };
            }
            catch (Exception ex)
            {
                // Rete di sicurezza: il conto resta almeno nel log
                LogManager.Error($"=== CONTO NON SALVATO IN ARCHIVIO === N. {numero} {quando:yyyy-MM-dd HH:mm:ss}\n" +
                                 string.Join("\n", righe.Where(r => r.ContaNelTotale).Select(r => $"  {r.Quantita}x {r.Descrizione} €{r.ImportoEuro:F2}")));
                return new EsitoConto
                {
                    Stato = StatoConto.StampatoSenzaArchivio, Numero = numero, Titolo = "⚠️ CONTO NON SALVATO",
                    Messaggio = $"Il conto N. {numero} è stato STAMPATO\nma NON è stato salvato nello storico.\n\nErrore: {ex.Message}\n\nI dati sono stati scritti nel log."
                };
            }
        }

        /// <summary>🖨️ Stampa di prova (impostazioni), con IP e porta indicati.</summary>
        public static async Task<(bool ok, string messaggio)> ProvaAsync(string ip, int porta, string intestazione)
            => await ProvaAsync(new ParametriStampa { IP = ip, Porta = porta }, intestazione, 0);

        /// <summary>🖨️ Stampa di prova con i parametri di una stampa (Configura): salto righe, taglio, cicalino, inversione.</summary>
        public static async Task<(bool ok, string messaggio)> ProvaAsync(ParametriStampa p, string intestazione, int tipoCicalino)
        {
            if (p == null || !p.Assegnata) return (false, "Nessuna stampante scelta.");
            var dati = Finitura.Applica(LayoutConto.Prova(intestazione, p.IP, p.Porta), p, tipoCicalino);
            string errore = await AccessoStampanti.InviaAsync(p.IP, p.Porta, dati, TimeSpan.FromSeconds(5));
            return errore == null ? (true, $"Stampa di prova inviata a {p.Descrizione}.") : (false, errore);
        }

        /// <summary>Coperti = quantità della riga dell'articolo coperto della sala (0 = nessuno).</summary>
        private static int Coperti(IEnumerable<RigaScontrino> righe, int copertoId) =>
            copertoId <= 0 ? 0 : (int)righe.Where(r => r.Tipo == TipoRiga.Prodotto && r.ProdottoId == copertoId).Sum(r => r.Quantita);
    }
}
