using System;
using System.Collections.Generic;
using System.Linq;

namespace PosTouch.Core.Configurazione
{
    /// <summary>Come chiedere un campo della scheda cliente.</summary>
    public enum ModoCampo { Nascosto = 0, Facoltativo = 1, Obbligatorio = 2 }

    /// <summary>
    /// 🛵 ASPORTO (ritiro e consegna a domicilio), come le Opzioni Asporto di POSBY.
    /// Gli ordini sono "tavoli" della sala <see cref="ConfigSale.SalaAsporto"/>: stesse comande, riordini, storni e pagamenti.
    /// </summary>
    public class ConfigAsporto
    {
        public bool Abilita { get; set; }
        /// <summary>Consegna a domicilio (spento = solo ritiro).</summary>
        public bool AbilitaConsegna { get; set; } = true;
        /// <summary>NON USATA (il tipo si sceglie sempre con RITIRO / CONSEGNA): resta solo per leggere i file vecchi.</summary>
        [Obsolete("Non usata: il tipo si sceglie a ogni ordine")]
        public bool ConsegnaPredefinita { get; set; }
        /// <summary>Cliente e orario chiesti a fine ordine (alla porta) invece che all'inizio.</summary>
        public bool ClienteAFineOrdine { get; set; }
        /// <summary>Prima fascia oraria, "HH:mm".</summary>
        public string OrarioBase { get; set; } = "18:30";
        /// <summary>Larghezza delle fasce in minuti (5, 10, 15, 30, 60).</summary>
        public int IntervalloMinuti { get; set; } = 15;
        /// <summary>Ordini massimi per fascia (0 = nessun limite). Si può sempre forzare con conferma.</summary>
        public int MaxOrdiniFascia { get; set; }
        /// <summary>Con "solo nome" (cliente non in archivio) si chiede comunque l'orario.</summary>
        public bool ChiediOrarioSoloNome { get; set; } = true;
        /// <summary>Listino dei prezzi dell'asporto (1-4).</summary>
        public int Listino { get; set; } = 1;
        /// <summary>Dati del cliente in testa alla comanda.</summary>
        public bool ClienteInComanda { get; set; } = true;
        /// <summary>Nome del cliente in doppia larghezza sulla comanda.</summary>
        public bool ClienteDoppiaLarghezza { get; set; }
        /// <summary>Dati del cliente su conto e preconto.</summary>
        public bool ClienteSuConto { get; set; } = true;
        /// <summary>Orario o cliente cambiati dopo la comanda: stampa la VARIAZIONE ai reparti che hanno già ricevuto l'ordine.</summary>
        public bool AvvisaVariazioni { get; set; } = true;
        /// <summary>Aggiunte e variazioni: false = solo le novità, true = l'ordine completo del reparto (comanda sostitutiva).</summary>
        public bool OrdineCompleto { get; set; }
        /// <summary>Fattorini: alla chiusura di una consegna si sceglie chi la porta, l'importo resta sospeso finché non salda.</summary>
        public bool UsaFattorini { get; set; }
        /// <summary>Foglio consegna stampato da solo alla chiusura (scontrino o conto) di una consegna.</summary>
        public bool FoglioAutomatico { get; set; } = true;
        /// <summary>Copie del foglio consegna (1-2).</summary>
        public int CopieFoglio { get; set; } = 1;
        /// <summary>Campi della scheda cliente: chiave → <see cref="ModoCampo"/>.</summary>
        public Dictionary<string, int> Campi { get; set; } = new Dictionary<string, int>();

        public const int IntervalloPredefinito = 15;
        public static readonly int[] Intervalli = { 5, 10, 15, 30, 60 };

        /// <summary>Campi della scheda cliente nell'ordine in cui si mostrano (chiave, etichetta, modo predefinito).</summary>
        public static readonly (string chiave, string nome, ModoCampo predefinito)[] ElencoCampi =
        {
            (CampoTelefono, "Telefono", ModoCampo.Obbligatorio),
            (CampoVia, "Via e civico", ModoCampo.Obbligatorio),
            (CampoComune, "Comune", ModoCampo.Facoltativo),
            (CampoCitofono, "Citofono", ModoCampo.Facoltativo),
            (CampoScala, "Scala", ModoCampo.Facoltativo),
            (CampoPiano, "Piano", ModoCampo.Facoltativo),
            (CampoInterno, "Interno", ModoCampo.Facoltativo),
            (CampoNote, "Nota fissa del cliente", ModoCampo.Facoltativo),
            (CampoTelefono2, "Secondo telefono", ModoCampo.Nascosto),
            (CampoEmail, "Email", ModoCampo.Nascosto),
        };
        public const string CampoTelefono = "Telefono", CampoVia = "Via", CampoComune = "Comune", CampoCitofono = "Citofono",
            CampoScala = "Scala", CampoPiano = "Piano", CampoInterno = "Interno", CampoNote = "Note", CampoTelefono2 = "Telefono2", CampoEmail = "Email";

        /// <summary>Campi che valgono solo per la consegna (indirizzo): con il ritiro non sono mai obbligatori.</summary>
        public static bool SoloConsegna(string chiave) => chiave is CampoVia or CampoComune or CampoCitofono or CampoScala or CampoPiano or CampoInterno;

        public ModoCampo Modo(string chiave)
        {
            if (Campi != null && Campi.TryGetValue(chiave, out var v) && Enum.IsDefined(typeof(ModoCampo), v)) return (ModoCampo)v;
            return ElencoCampi.FirstOrDefault(c => c.chiave == chiave).predefinito;
        }

        /// <summary>Il campo va riempito per forza per questo tipo di ordine?</summary>
        public bool Obbligatorio(string chiave, bool consegna) =>
            Modo(chiave) == ModoCampo.Obbligatorio && (consegna || !SoloConsegna(chiave) && chiave != CampoTelefono);

        /// <summary>Orario base come minuti dalla mezzanotte (18:30 → 1110).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public int MinutiBase => LeggiOra(OrarioBase, 18 * 60 + 30);

        public static int LeggiOra(string s, int predefinito)
        {
            if (!string.IsNullOrWhiteSpace(s) && TimeSpan.TryParse(s.Trim(), out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1))
                return (int)t.TotalMinutes;
            return predefinito;
        }

        public static string ScriviOra(int minuti) => $"{minuti / 60 % 24:00}:{minuti % 60:00}";

        public void Normalizza()
        {
            Campi ??= new Dictionary<string, int>();
            if (!Intervalli.Contains(IntervalloMinuti)) IntervalloMinuti = IntervalloPredefinito;
            MaxOrdiniFascia = Math.Clamp(MaxOrdiniFascia, 0, 999);
            Listino = Math.Clamp(Listino, 1, 4);
            CopieFoglio = Math.Clamp(CopieFoglio, 1, 2);
            OrarioBase = ScriviOra(MinutiBase);
        }

        public ConfigAsporto Copia()
        {
            var c = (ConfigAsporto)MemberwiseClone();
            c.Campi = new Dictionary<string, int>(Campi ?? new Dictionary<string, int>());
            return c;
        }
    }
}
