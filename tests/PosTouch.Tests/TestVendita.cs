using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PosTouch.Core.Configurazione;
using PosTouch.Core.Dati;
using PosTouch.Core.Fiscale;
using PosTouch.Core.Modelli;
using PosTouch.Core.Vendita;
using static PosTouch.Tests.Verifica;

namespace PosTouch.Tests
{
    /// <summary>Emissione dello scontrino con il registratore finto: i casi che decidono incasso e doppi scontrini.</summary>
    public static class TestVendita
    {
        private static List<RigaScontrino> Righe() => new List<RigaScontrino>
        {
            new RigaScontrino { Tipo = TipoRiga.Prodotto, ProdottoId = 1, Descrizione = "CAFFÈ", Quantita = 2, PrezzoCentesimi = 120, PrezzoOriginaleCentesimi = 120, RepartoFiscale = 1 }
        };

        private static EsitoVendita Emetti(string dir, TipoCassaFiscale tipo, Action<RegistratoreFinto> prepara, out RegistratoreFinto finto)
        {
            var (rt, f) = RegistratoreFinto.Crea();
            prepara(f);
            var cfg = new Impostazioni { TipoCassa = tipo };
            var servizio = new ServizioVendita(() => cfg, new ArchivioVendite(dir), _ => rt);
            finto = f;
            return servizio.EmettiAsync(Righe(), Pagamento.Contanti()).GetAwaiter().GetResult();
        }

        public static void Esegui()
        {
            string dir = Path.Combine(Path.GetTempPath(), "postouch_vend_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var ok = Emetti(dir, TipoCassaFiscale.RT3i, f => { }, out var f1);
                Ok(ok.Stato == StatoEsito.Riuscito && ok.NumeroDocumento == 42, "scontrino emesso con numero documento");
                Ok(f1.Comandi.Any(c => c.StartsWith("VendiRepartoAsync(1,CAFFE'")), "descrizione senza accenti al registratore");
                Ok(f1.Comandi.Contains("ChiudiContantiAutoAsync"), "contanti esatti: chiusura a saldo");

                var rifiuto = Emetti(dir, TipoCassaFiscale.RT3i, f => f.Rifiuta.Add("VendiRepartoAsync"), out var f2);
                Ok(rifiuto.Stato == StatoEsito.Fallito && f2.Comandi.Count(c => c == "RecuperaScontrinoApertoAsync") >= 2, "riga rifiutata: scontrino annullato, vendita a video");
                Ok(!f2.Comandi.Any(c => c.StartsWith("Chiudi")), "riga rifiutata: nessuna chiusura inviata");

                // non emesso con certezza: RIPROVA o SALVA SENZA SCONTRINO (come il PC)
                var spento = Emetti(dir, TipoCassaFiscale.RT3i, f => f.Rifiuta.Add("ConnectAsync"), out _);
                Ok(spento.Stato == StatoEsito.Fallito && spento.SenzaScontrinoPossibile && spento.DaRegistrare != null, "RT irraggiungibile: si può salvare senza scontrino");
                Ok(rifiuto.SenzaScontrinoPossibile, "riga rifiutata e annullata: si può salvare senza scontrino");
                {
                    var (rtS, _) = RegistratoreFinto.Crea();
                    var arch = new ArchivioVendite(dir);
                    var srv = new ServizioVendita(() => new Impostazioni { TipoCassa = TipoCassaFiscale.RT3i }, arch, _ => rtS);
                    ((RegistratoreFinto)(object)rtS).Rifiuta.Add("ConnectAsync");
                    var e1 = srv.EmettiAsync(Righe(), Pagamento.Contanti()).GetAwaiter().GetResult();
                    var prima = arch.TotaliDi(DateTime.Today);
                    var salvata = srv.RegistraSenzaScontrino(e1);
                    var dopo = arch.TotaliDi(DateTime.Today);
                    Ok(salvata.Emesso && salvata.SenzaScontrino, "salvata senza scontrino: chiude la vendita");
                    Ok(dopo.SenzaScontrino == prima.SenzaScontrino + 1 && dopo.NumeroScontrini == prima.NumeroScontrini + 1, "nei totali: una vendita in più, segnata senza scontrino");
                }

                var chiusura = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.Rifiuta.Add("ChiudiContantiAutoAsync"); f.StatoDopoChiusura = null; }, out _);
                Ok(chiusura.Stato == StatoEsito.Incerto && chiusura.DaRegistrare != null && !chiusura.SenzaScontrinoPossibile, "chiusura senza risposta e stato non leggibile: decide l'operatore (niente doppio scontrino)");
                var aperta = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.Rifiuta.Add("ChiudiContantiAutoAsync"); f.StatoDopoChiusura = true; }, out var fA);
                Ok(aperta.Stato == StatoEsito.Fallito && fA.Comandi.Count(c => c == "RecuperaScontrinoApertoAsync") >= 2, "chiusura rifiutata e scontrino ancora aperto: annullato, vendita a video");
                var chiusa = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.Rifiuta.Add("ChiudiContantiAutoAsync"); f.StatoDopoChiusura = false; }, out _);
                Ok(chiusa.Stato != StatoEsito.Incerto && chiusa.Stato != StatoEsito.Fallito, "chiusura senza risposta ma RT dice CHIUSO: emesso");

                // v0.27: scontrino chiuso DA SOLO dopo l'invio della chiusura, o annullo non riuscito → mai "non emesso"
                var daSolo = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.Rifiuta.Add("ChiudiContantiAutoAsync"); f.StatoDopoChiusura = true; f.Recupero = EsitoRecupero.GiaPulito; }, out _);
                Ok(daSolo.Stato == StatoEsito.Incerto && !daSolo.SenzaScontrinoPossibile, "chiusura inviata e scontrino chiuso da solo: da verificare (niente RIPROVA)");
                var nonAnnullato = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.Rifiuta.Add("ChiudiContantiAutoAsync"); f.StatoDopoChiusura = true; f.RecuperiRiusciti = 1; }, out _);
                Ok(nonAnnullato.Stato == StatoEsito.Incerto && !nonAnnullato.SenzaScontrinoPossibile, "chiusura inviata e annullo fallito: da verificare (niente SALVA SENZA)");
                var rigaNonAnnullata = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.Rifiuta.Add("VendiRepartoAsync"); f.RecuperiRiusciti = 1; }, out _);
                Ok(rigaNonAnnullata.Stato == StatoEsito.Fallito && !rigaNonAnnullata.SenzaScontrinoPossibile, "riga rifiutata e annullo fallito: niente SALVA SENZA SCONTRINO");

                var aperto = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.FooterConfermato = false; f.StatoDopoChiusura = true; }, out _);
                Ok(aperto.Stato == StatoEsito.Fallito, "senza conferma e scontrino ancora aperto: annullato");

                var ignoto = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.FooterConfermato = false; f.StatoDopoChiusura = null; }, out _);
                Ok(ignoto.Stato == StatoEsito.Incerto, "3i senza conferma e stato illeggibile: incerto");

                var cadutaAnnullo = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.FooterConfermato = false; f.StatoDopoChiusura = true; f.Lancia.Add("RecuperaScontrinoApertoAsync"); f.LanciaDopo["RecuperaScontrinoApertoAsync"] = 1; }, out _);
                Ok(cadutaAnnullo.Stato == StatoEsito.Incerto, "rete caduta mentre si annulla lo scontrino aperto: incerto, mai \"emesso\"");

                var cadutaFooter = Emetti(dir, TipoCassaFiscale.RT3i, f => f.Lancia.Add("LeggiTxFooterAsync"), out _);
                Ok(cadutaFooter.Stato == StatoEsito.Incerto, "rete caduta leggendo la conferma: incerto, mai \"emesso\"");

                var chiuso = Emetti(dir, TipoCassaFiscale.RT3i, f => { f.FooterConfermato = false; f.StatoDopoChiusura = false; }, out _);
                Ok(chiuso.Stato == StatoEsito.Riuscito, "senza conferma ma scontrino chiuso: emesso");

                var epson = Emetti(dir, TipoCassaFiscale.Epson, f => { f.FooterConfermato = false; f.StatoDopoChiusura = null; }, out _);
                Ok(epson.Stato == StatoEsito.Riuscito, "Epson: stato non verificabile non blocca");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
