using System;
using System.Collections.Generic;
using System.Linq;
using PosTouch.Core.Configurazione;

namespace PosTouch.Core.Sale
{
    /// <summary>Dati di un ordine da asporto (copia di quelli del cliente al momento dell'ordine).</summary>
    public class DatiAsporto
    {
        public bool Consegna { get; set; }
        /// <summary>Orario di ritiro/consegna (inizio della fascia scelta). null = non ancora chiesto (cliente a fine ordine).</summary>
        public DateTime? Orario { get; set; }
        /// <summary>Cliente in archivio (0 = "solo nome", non salvato).</summary>
        public long ClienteId { get; set; }
        public string Nome { get; set; } = "";
        public string Telefono { get; set; } = "";
        /// <summary>Via, civico e comune su una riga.</summary>
        public string Indirizzo { get; set; } = "";
        /// <summary>Citofono, scala, piano, interno su una riga.</summary>
        public string Dettagli { get; set; } = "";
        /// <summary>Nota fissa del cliente (es. "cane in giardino").</summary>
        public string NotaCliente { get; set; } = "";
        /// <summary>Nota di questo ordine (es. "pizze tagliate").</summary>
        public string NotaOrdine { get; set; } = "";
        /// <summary>Cliente e orario confermati: la comanda può partire.</summary>
        public bool Completo { get; set; }
        /// <summary>
        /// Consegna AFFIDATA a un fattorino senza incassare (scontrino al rientro): il fattorino ha il sacchetto e porterà i soldi.
        /// Si scrive solo con <see cref="ArchivioTavoli.AffidaOrdine"/> (non con i dati della maschera). 0 = non affidata.
        /// </summary>
        public int AffidatoId { get; set; }
        /// <summary>
        /// ➕ AGGIUNTA a un ordine già pagato (Id dell'ordine originale nel registro): si incassano solo gli articoli nuovi,
        /// poi l'aggiunta confluisce nell'ordine originale (totale, riepilogo, uscita). 0 = ordine normale.
        /// </summary>
        public long AggiuntaDi { get; set; }
        public string AffidatoNome { get; set; } = "";

        public string Tipo => Consegna ? "CONSEGNA" : "RITIRO";

        public DatiAsporto Copia() => (DatiAsporto)MemberwiseClone();

        /// <summary>Riempie i dati dell'ordine con quelli della scheda cliente.</summary>
        public void DaCliente(Cliente c)
        {
            ClienteId = c.Id;
            Nome = c.Nome ?? "";
            Telefono = c.Telefono ?? "";
            Indirizzo = c.IndirizzoCompleto;
            Dettagli = c.DettagliIndirizzo;
            NotaCliente = c.Note ?? "";
        }
    }

    /// <summary>Scheda cliente dell'asporto (archivio clienti).</summary>
    public class Cliente
    {
        public long Id { get; set; }
        public string Nome { get; set; } = "";
        public string Telefono { get; set; } = "";
        public string Telefono2 { get; set; } = "";
        public string Email { get; set; } = "";
        public string Via { get; set; } = "";
        public string Comune { get; set; } = "";
        public string Citofono { get; set; } = "";
        public string Scala { get; set; } = "";
        public string Piano { get; set; } = "";
        public string Interno { get; set; } = "";
        public string Note { get; set; } = "";
        public int Ordini { get; set; }
        public DateTime? UltimoOrdine { get; set; }

        /// <summary>"Via Roma 1, Scafati" → (via, comune): l'indirizzo dell'ordine è già unito, la scheda li vuole separati.</summary>
        public static (string via, string comune) DividiIndirizzo(string indirizzo)
        {
            indirizzo = (indirizzo ?? "").Trim();
            int i = indirizzo.LastIndexOf(',');
            if (i <= 0 || i == indirizzo.Length - 1) return (indirizzo, "");
            string dopo = indirizzo.Substring(i + 1).Trim();
            // dopo la virgola un numero civico ("Via Roma, 12") non è un comune
            if (dopo.Length == 0 || char.IsDigit(dopo[0])) return (indirizzo, "");
            return (indirizzo.Substring(0, i).Trim(), dopo);
        }

        public string IndirizzoCompleto => string.Join(", ", new[] { Via, Comune }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()));

        public string DettagliIndirizzo
        {
            get
            {
                var p = new List<string>();
                if (!string.IsNullOrWhiteSpace(Scala)) p.Add($"scala {Scala.Trim()}");
                if (!string.IsNullOrWhiteSpace(Piano)) p.Add($"piano {Piano.Trim()}");
                if (!string.IsNullOrWhiteSpace(Interno)) p.Add($"int. {Interno.Trim()}");
                if (!string.IsNullOrWhiteSpace(Citofono)) p.Add($"citofono \"{Citofono.Trim()}\"");
                return string.Join(" · ", p);
            }
        }

        public string Valore(string campo) => campo switch
        {
            ConfigAsporto.CampoTelefono => Telefono, ConfigAsporto.CampoTelefono2 => Telefono2, ConfigAsporto.CampoEmail => Email,
            ConfigAsporto.CampoVia => Via, ConfigAsporto.CampoComune => Comune, ConfigAsporto.CampoCitofono => Citofono,
            ConfigAsporto.CampoScala => Scala, ConfigAsporto.CampoPiano => Piano, ConfigAsporto.CampoInterno => Interno,
            ConfigAsporto.CampoNote => Note, _ => ""
        } ?? "";

        public void Imposta(string campo, string v)
        {
            v = (v ?? "").Trim();
            switch (campo)
            {
                case ConfigAsporto.CampoTelefono: Telefono = v; break;
                case ConfigAsporto.CampoTelefono2: Telefono2 = v; break;
                case ConfigAsporto.CampoEmail: Email = v; break;
                case ConfigAsporto.CampoVia: Via = v; break;
                case ConfigAsporto.CampoComune: Comune = v; break;
                case ConfigAsporto.CampoCitofono: Citofono = v; break;
                case ConfigAsporto.CampoScala: Scala = v; break;
                case ConfigAsporto.CampoPiano: Piano = v; break;
                case ConfigAsporto.CampoInterno: Interno = v; break;
                case ConfigAsporto.CampoNote: Note = v; break;
            }
        }

        public Cliente Copia() => (Cliente)MemberwiseClone();
    }

    /// <summary>Una fascia oraria della maschera asporto.</summary>
    public class FasciaOraria
    {
        public DateTime Inizio { get; set; }
        public int Ordini { get; set; }
        public int Massimo { get; set; }
        /// <summary>Già iniziata (si può scegliere lo stesso, con conferma).</summary>
        public bool Passata { get; set; }
        public bool Piena => Massimo > 0 && Ordini >= Massimo;
        /// <summary>Manca un ordine al limite.</summary>
        public bool QuasiPiena => Massimo > 1 && Ordini == Massimo - 1;
    }

    /// <summary>Fasce orarie dell'asporto: da Orario base a fine giornata, larghe quanto l'intervallo.</summary>
    public static class FasceAsporto
    {
        /// <summary>
        /// Fasce di una giornata lavorativa (data = giorno in cui inizia la serata).
        /// <paramref name="conteggi"/>: ordini già presi per inizio fascia.
        /// </summary>
        public static List<FasciaOraria> Genera(ConfigSale cfg, DateTime giorno, IDictionary<DateTime, int> conteggi, DateTime adesso)
        {
            var a = cfg.Asporto ?? new ConfigAsporto();
            int passo = ConfigAsporto.Intervalli.Contains(a.IntervalloMinuti) ? a.IntervalloMinuti : ConfigAsporto.IntervalloPredefinito;
            var inizioGiornata = giorno.Date.AddMinutes(cfg.MinutiFineGiornata);
            var fine = inizioGiornata.AddDays(1);
            var primo = giorno.Date.AddMinutes(a.MinutiBase);
            if (primo < inizioGiornata) primo = primo.AddDays(1);   // es. base 01:00 con fine giornata 05:00: è la notte dopo
            var l = new List<FasciaOraria>();
            for (var t = primo; t < fine && l.Count < 24 * 60 / 5; t = t.AddMinutes(passo))
                l.Add(new FasciaOraria
                {
                    Inizio = t, Massimo = a.MaxOrdiniFascia,
                    Ordini = conteggi != null && conteggi.TryGetValue(t, out var n) ? n : 0,
                    Passata = t < adesso
                });
            return l;
        }

        /// <summary>Fascia proposta: la prima non passata e non piena (null = nessuna).</summary>
        public static FasciaOraria Proposta(IList<FasciaOraria> fasce, DateTime adesso)
        {
            return fasce.FirstOrDefault(f => !f.Passata && !f.Piena);
        }

        /// <summary>Inizio della fascia che contiene un orario (per contare gli ordini già presi).</summary>
        public static DateTime InizioFascia(ConfigSale cfg, DateTime orario)
        {
            var a = cfg.Asporto ?? new ConfigAsporto();
            int passo = ConfigAsporto.Intervalli.Contains(a.IntervalloMinuti) ? a.IntervalloMinuti : ConfigAsporto.IntervalloPredefinito;
            var b = orario.Date.AddMinutes(a.MinutiBase);
            double diff = (orario - b).TotalMinutes;
            double k = Math.Floor(diff / passo);
            return b.AddMinutes(k * passo);
        }

        /// <summary>Giornata lavorativa (data in cui comincia) di un orario.</summary>
        public static DateTime Giornata(ConfigSale cfg, DateTime quando) => quando.AddMinutes(-cfg.MinutiFineGiornata).Date;
    }
}
