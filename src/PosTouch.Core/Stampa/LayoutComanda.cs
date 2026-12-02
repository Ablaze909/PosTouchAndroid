using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;

namespace PosTouch.Core.Stampa
{
    /// <summary>Dati di una stampa per un centro di produzione.</summary>
    public class DatiComanda
    {
        public string NomeCentro { get; set; } = "COMANDA";
        public int CentroId { get; set; }
        public string NomeTavolo { get; set; } = "";
        public string NomeSala { get; set; } = "";
        public int Progressivo { get; set; }
        public int Coperti { get; set; }
        public bool Riordino { get; set; }
        /// <summary>Righe di questo centro.</summary>
        public List<RigaScontrino> Righe { get; set; } = new List<RigaScontrino>();
        /// <summary>Riepilogo degli altri centri (senza portate), nome centro → righe.</summary>
        public Dictionary<string, List<RigaScontrino>> AltriCentri { get; set; }
        /// <summary>Con le portate: tutte le righe nuove di tutti i centri con i separatori, nell'ordine di uscita.</summary>
        public List<RigaScontrino> FlussoPortate { get; set; }
        public string NomeSeparatore { get; set; } = "SEGUE";
        public DateTime Quando { get; set; } = DateTime.Now;
        /// <summary>Ordine da asporto: tipo, orario e dati del cliente in testa (null = tavolo normale o dati nascosti).</summary>
        public DatiAsporto Asporto { get; set; }
        /// <summary>Asporto con "ordine completo": articoli già mandati, stampati prima delle aggiunte (null = solo le novità).</summary>
        public List<RigaScontrino> Precedenti { get; set; }
        /// <summary>Variazione dell'ordine (orario/cliente cambiati): righe che descrivono cosa è cambiato.</summary>
        public List<string> Variazioni { get; set; }
        /// <summary>Nome del cliente dell'asporto in doppia larghezza.</summary>
        public bool ClienteGrande { get; set; }
        /// <summary>Operatore del turno (vuoto = gestione operatori spenta).</summary>
        public string Operatore { get; set; } = OperatoreStampa.Corrente();
    }

    /// <summary>
    /// Comanda, RIORDINO (aggiunte), STORNO e VAI portata: stessa impaginazione di StampanteTermica del PC
    /// (StampaComandaAsync, StampaStornoComandaAsync, StampaVaiPortataAsync).
    /// </summary>
    public static class LayoutComanda
    {
        private const int L = EscPos.Colonne;
        private static readonly string Trattini = new string('-', L);
        private static readonly CultureInfo It = new CultureInfo("it-IT");

        // quantità con decimali (es. 1,5 mezze porzioni) stampate come sono: prima "1,5" diventava "1" in cucina
        private static string Qta(RigaScontrino r) => r.IsAPeso ? $"{r.Quantita.ToString("F3", It)} {r.UnitaPeso}" : r.Quantita.ToString("0.###", It);
        private static int Pezzi(IEnumerable<RigaScontrino> righe) => righe.Where(r => r.Tipo == TipoRiga.Prodotto)
            .Sum(r => r.IsAPeso ? 1 : Math.Max(1, (int)Math.Ceiling(r.Quantita)));
        private static string Tavolo(DatiComanda d) => (d.NomeTavolo ?? "").ToUpperInvariant();

        // ══════════════ COMANDA / RIORDINO ══════════════

        /// <summary>StampaVariantiComanda del PC: gusti/varianti sotto l'articolo; "*testo" = nota evidenziata.</summary>
        /// <param name="colonne">rientro in colonne di carta: gusti e varianti partono sotto il nome dell'articolo</param>
        private static void Varianti(EscPos p, RigaScontrino r, int stileVariante, int colonne = 1)
        {
            if (string.IsNullOrEmpty(r.VariantiTesto)) return;
            foreach (var parte in r.VariantiTesto.Split('|'))
            {
                var t = parte.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("*"))
                {
                    int rientroNota = Math.Max(0, colonne - 1);
                    foreach (var riga in ACapo($" *** {t.Substring(1).Trim()} *** ", L - rientroNota - 2, L - rientroNota - 2))
                        p.Grassetto(true).Testo(new string(' ', rientroNota), false).Inverso(true).Testo(riga, false).Inverso(false).Grassetto(false).Testo("");
                }
                else
                {
                    int larghezza = L / EscPos.LarghezzaStile(stileVariante);
                    int rientro = Math.Min(larghezza / 2, Math.Max(1, colonne / EscPos.LarghezzaStile(stileVariante)));
                    var spazi = new string(' ', rientro);
                    p.Stile(stileVariante);
                    foreach (var riga in ACapo(t, larghezza - rientro, larghezza - rientro)) p.Testo(spazi + riga);
                    p.ResetStile();
                }
            }
        }

        /// <summary>Riga articolo ("prefisso" + quantità + descrizione) e sotto i suoi gusti/varianti allineati al nome.</summary>
        private static void Articolo(EscPos p, RigaScontrino r, string prefisso, int stileProdotto, int stileVariante)
        {
            string testa = $"{prefisso}{Qta(r)}  ";
            // a capo a parola intera e seconda riga sotto il nome (la stampante da sola tagliava a metà parola e ripartiva dal bordo)
            int larghezza = L / EscPos.LarghezzaStile(stileProdotto);
            int rientro = Math.Min(testa.Length, larghezza / 2);
            p.Stile(stileProdotto);
            bool prima = true;
            foreach (var riga in ACapo(r.Descrizione ?? "", larghezza - testa.Length, larghezza - rientro))
            {
                p.Testo((prima ? testa : new string(' ', rientro)) + riga);
                prima = false;
            }
            p.ResetStile();
            Varianti(p, r, stileVariante, Math.Min(L / 2, testa.Length * EscPos.LarghezzaStile(stileProdotto)));
        }

        /// <summary>
        /// 🎨 TEST STILI STAMPA (come sul PC): i 12 stili numerati e un esempio di comanda con gli stili scelti adesso,
        /// per decidere guardando la carta.
        /// </summary>
        public static byte[] ProvaStili(int stileProdotto, int stileVariante, int stileSeparatore)
        {
            var p = new EscPos();
            p.Centro().Grassetto(true).DoppiaDimensione().Testo("TEST STILI").Normale().Grassetto(false).Sinistra().Testo(Trattini);
            for (int id = 1; id <= 12; id++)
                p.Stile(id).Testo($"{id:00} {EscPos.NomiStili[id - 1].Substring(EscPos.NomiStili[id - 1].IndexOf(' ') + 1)}").ResetStile();
            p.Testo(Trattini);
            p.Centro().Grassetto(true).Testo($"ESEMPIO COMANDA: articoli {stileProdotto}, varianti {stileVariante}, separatori {stileSeparatore}").Grassetto(false).Sinistra();
            p.Testo(Trattini);
            Articolo(p, new RigaScontrino { Descrizione = "MARGHERITA", Quantita = 2, VariantiTesto = "+ MOZZARELLA DI BUFALA|SENZA BASILICO|*BEN COTTA" }, "", stileProdotto, stileVariante);
            Articolo(p, new RigaScontrino { Descrizione = "PIZZA 2 GUSTI", Quantita = 1, VariantiTesto = "½ DIAVOLA|½ CAPRICCIOSA|+ PEPERONCINO" }, "", stileProdotto, stileVariante);
            p.Stile(stileSeparatore).Centro().Testo(RigaSeparatore("SEGUE", stileSeparatore)).ResetStile().Sinistra();
            Articolo(p, new RigaScontrino { Descrizione = "TAGLIATA", Quantita = 1, VariantiTesto = "MEDIA COTTURA" }, "", stileProdotto, stileVariante);
            p.Stile(stileSeparatore).Centro().Testo(RigaSeparatore("SEGUE 2", stileSeparatore)).ResetStile().Sinistra();
            Articolo(p, new RigaScontrino { Descrizione = "TIRAMISU'", Quantita = 2 }, "", stileProdotto, stileVariante);
            return p.Byte();
        }

        /// <summary>Divide un testo in righe a parola intera (le parole più lunghe della riga si spezzano).</summary>
        public static List<string> ACapo(string testo, int primaRiga, int altreRighe)
        {
            var righe = new List<string>();
            var corrente = new System.Text.StringBuilder();
            int max = Math.Max(4, primaRiga);
            foreach (var parola0 in (testo ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var parola = parola0;
                while (true)
                {
                    int serve = corrente.Length == 0 ? parola.Length : corrente.Length + 1 + parola.Length;
                    if (serve <= max) { if (corrente.Length > 0) corrente.Append(' '); corrente.Append(parola); break; }
                    if (corrente.Length > 0) { righe.Add(corrente.ToString()); corrente.Clear(); max = Math.Max(4, altreRighe); continue; }
                    righe.Add(parola.Substring(0, max)); parola = parola.Substring(max); max = Math.Max(4, altreRighe);   // parola più lunga della riga
                    if (parola.Length == 0) break;
                }
            }
            if (corrente.Length > 0 || righe.Count == 0) righe.Add(corrente.ToString());
            // spazi iniziali/finali voluti (es. " *** NOTA *** ") restano sulla prima e sull'ultima riga
            if (testo != null && testo.StartsWith(" ") && righe.Count > 0) righe[0] = " " + righe[0];
            if (testo != null && testo.EndsWith(" ") && righe.Count > 0) righe[^1] = righe[^1] + " ";
            return righe;
        }

        /// <summary>---------SEGUE 2--------- : trattini (al massimo 9 per lato) quanti ne stanno su una riga nello stile scelto.</summary>
        public static string RigaSeparatore(string nome, int stile)
        {
            int spazio = L / EscPos.LarghezzaStile(stile);
            int trattini = Math.Clamp((spazio - nome.Length) / 2, 1, 9);
            var t = new string('-', trattini);
            return t + nome + t;
        }

        /// <summary>Asporto: ORE grande sotto il numero, poi cliente, indirizzo, telefono e note.</summary>
        private static void TestaAsporto(EscPos p, DatiComanda d)
        {
            var a = d.Asporto;
            if (a == null) return;
            if (a.Orario.HasValue)
            {
                bool altroGiorno = ArchivioTavoli.GiornataLavorativa(a.Orario.Value) != ArchivioTavoli.GiornataLavorativa(d.Quando);
                string ore = altroGiorno ? $"{a.Orario.Value:dd/MM} ORE {a.Orario.Value:HH:mm}" : $"ORE {a.Orario.Value:HH:mm}";
                p.Centro().Grassetto(true).DoppiaDimensione().Inverso(true).Testo($" {ore} ").Inverso(false).Normale().Grassetto(false);
            }
            p.Sinistra().Normale().Testo(Trattini);
            if (!string.IsNullOrWhiteSpace(a.Nome))
            {
                p.Grassetto(true);
                if (d.ClienteGrande) p.DoppiaDimensione(); else p.DoppiaAltezza();
                p.Testo(a.Nome.Trim().ToUpperInvariant()).Normale().Grassetto(false);
            }
            if (a.Consegna && !string.IsNullOrWhiteSpace(a.Indirizzo)) p.Grassetto(true).Testo(a.Indirizzo.Trim()).Grassetto(false);
            if (a.Consegna && !string.IsNullOrWhiteSpace(a.Dettagli)) p.Testo(a.Dettagli.Trim());
            if (!string.IsNullOrWhiteSpace(a.Telefono)) p.Testo($"Tel. {a.Telefono.Trim()}");
            if (!string.IsNullOrWhiteSpace(a.NotaCliente)) p.Testo($"Nota: {a.NotaCliente.Trim()}");
            if (!string.IsNullOrWhiteSpace(a.NotaOrdine))
                p.Grassetto(true).Inverso(true).Testo($" *** {a.NotaOrdine.Trim()} *** ").Inverso(false).Grassetto(false);
        }

        public static byte[] Comanda(DatiComanda d, int stileProdotto, int stileSeparatore, int cicalino, bool accorpa, int stileVariante = 5)
        {
            var p = new EscPos();
            p.Normale().Sinistra();
            p.Testo(EscPos.DueColonne(d.NomeCentro.ToUpperInvariant(), d.Quando.ToString("dd/MM/yy HH:mm", It)));
            string op = string.IsNullOrEmpty(d.Operatore) ? "" : $"Op: {d.Operatore}";
            if (d.Progressivo > 0 || op.Length > 0) p.Testo(EscPos.DueColonne(d.Progressivo > 0 ? $"Com.{d.Progressivo}" : "", op));

            if (d.Precedenti != null && d.Precedenti.Count > 0)
            {
                p.Centro().Grassetto(true).DoppiaDimensione().Inverso(true)
                 .Testo(" ORDINE COMPLETO ")
                 .Inverso(false).Normale().Testo("(sostituisce la comanda precedente)").Grassetto(false).Sinistra();
            }
            else if (d.Riordino)
            {
                p.Centro().Grassetto(true).DoppiaDimensione().Inverso(true)
                 .Testo(" *** RIORDINO *** ")
                 .Inverso(false).Normale().Grassetto(false).Sinistra();
            }

            string sx = d.Coperti > 0 ? $"Coperti {d.Coperti}" : "";
            string dx = string.IsNullOrWhiteSpace(d.NomeSala) ? "" : d.NomeSala.ToUpperInvariant();
            if (sx.Length > 0 || dx.Length > 0)
                // doppia larghezza: 24 colonne (prima a 48 il nome della sala andava a capo)
                p.Grassetto(true).DoppiaAltezza().Testo(EscPos.DueColonne(sx, dx, 24)).Normale().Grassetto(false);

            p.Normale().Testo(Trattini);
            p.Centro().Grassetto(true).DoppiaDimensione().Testo(Tavolo(d)).Normale().Grassetto(false);
            TestaAsporto(p, d);
            p.Sinistra().Testo(Trattini);

            if (d.FlussoPortate != null && d.FlussoPortate.Count > 0)
            {
                // con le portate: separatori, articoli di questo centro grandi, degli altri centri piccoli
                foreach (var art in accorpa ? AccorpaFlusso(d.FlussoPortate) : Esplodi(d.FlussoPortate))
                {
                    if (art.Tipo == TipoRiga.Portata)
                    {
                        string nome = Portate.Nome(art).ToUpperInvariant();
                        if (nome.Contains("SUBITO"))
                        {
                            p.Normale().Sinistra().Grassetto(true)
                             .Testo(new string('=', L))
                             .DoppiaAltezza().Testo("     !! SUBITO !!").Normale()
                             .Testo(new string('=', L))
                             .Grassetto(false);
                        }
                        else
                        {
                            p.Stile(stileSeparatore).Centro().Testo(RigaSeparatore(nome, stileSeparatore)).ResetStile().Sinistra();
                        }
                    }
                    else if (art.CentroProduzioneId == d.CentroId)
                    {
                        Articolo(p, art, "", stileProdotto, stileVariante);
                    }
                    else
                    {
                        p.Normale().Testo($"  {Qta(art)} {art.Descrizione}");
                    }
                }
            }
            else
            {
                if (d.Precedenti != null && d.Precedenti.Count > 0)
                {
                    // ordine completo: prima quello già mandato, poi le aggiunte ben separate
                    foreach (var r in accorpa ? Accorpa(d.Precedenti) : Esplodi(d.Precedenti))
                    {
                        Articolo(p, r, "", stileProdotto, stileVariante);
                    }
                    if (d.Righe.Count > 0)
                        p.Normale().Grassetto(true).Centro().Testo("+++++ AGGIUNTI +++++").Grassetto(false).Sinistra();
                }
                foreach (var r in accorpa ? Accorpa(d.Righe) : Esplodi(d.Righe))
                {
                    Articolo(p, r, "", stileProdotto, stileVariante);
                }

                if (d.AltriCentri != null && d.AltriCentri.Count > 0)
                {
                    p.Normale();
                    foreach (var altro in d.AltriCentri)
                        foreach (var r in accorpa ? Accorpa(altro.Value) : Esplodi(altro.Value))
                            p.Testo($"  {Qta(r)} {r.Descrizione}");
                }
            }

            p.Normale().Testo(Trattini);
            p.Grassetto(true).Testo($"Pezzi: {Pezzi(d.Righe.Concat(d.Precedenti ?? new List<RigaScontrino>()))}").Grassetto(false);
            return p.Byte();   // salto righe, cicalino e taglio: Finitura (parametri dell'uscita)
        }

        // ══════════════ VARIAZIONE (asporto: orario o cliente cambiati dopo la comanda) ══════════════

        /// <summary>
        /// Avviso alla cucina: "VARIAZIONE", cosa è cambiato, i dati nuovi dell'ordine e (con "ordine completo")
        /// gli articoli già mandati a questo reparto.
        /// </summary>
        public static byte[] Variazione(DatiComanda d, int stileProdotto, bool accorpa, int stileVariante = 5)
        {
            var p = new EscPos();
            p.Normale().Sinistra();
            p.Testo(EscPos.DueColonne(d.NomeCentro.ToUpperInvariant(), d.Quando.ToString("dd/MM/yy HH:mm", It)));
            if (!string.IsNullOrEmpty(d.Operatore)) p.Testo($"Op: {d.Operatore}");
            p.Centro().Grassetto(true).DoppiaDimensione().Inverso(true).Testo(" VARIAZIONE ").Inverso(false).Normale().Grassetto(false).Sinistra();
            p.Normale().Testo(Trattini);
            p.Centro().Grassetto(true).DoppiaDimensione().Testo(Tavolo(d)).Normale().Grassetto(false);
            TestaAsporto(p, d);
            p.Sinistra().Testo(Trattini);
            if (d.Variazioni != null)
                foreach (var v in d.Variazioni) p.Grassetto(true).DoppiaAltezza().Testo(v).Normale().Grassetto(false);
            if (d.Righe != null && d.Righe.Count > 0)
            {
                p.Normale().Testo(Trattini);
                foreach (var r in accorpa ? Accorpa(d.Righe) : Esplodi(d.Righe))
                {
                    Articolo(p, r, "", stileProdotto, stileVariante);
                }
                p.Normale().Testo(Trattini);
                p.Grassetto(true).Testo($"Pezzi: {Pezzi(d.Righe)}").Grassetto(false);
            }
            return p.Byte();
        }

        // ══════════════ TICKET ELIMINACODE (comanda da banco) ══════════════

        /// <summary>StampaTicketEliminacodeAsync del PC: numero grande da consegnare al cliente.</summary>
        public static byte[] TicketEliminacode(int numero, string intestazione, DateTime quando)
        {
            var p = new EscPos();
            if (!string.IsNullOrWhiteSpace(intestazione)) p.Centrato(intestazione, true, false);
            p.Centro().Grassetto(true).Testo("IL TUO NUMERO").Grassetto(false);
            p.Centro().Stile(9).Testo(numero.ToString("D3")).ResetStile();
            p.Centro().Testo(quando.ToString("dd/MM/yyyy HH:mm", It)).Sinistra();
            return p.Byte();
        }

        // ══════════════ STORNO ══════════════

        public static byte[] Storno(DatiComanda d, int stileProdotto, int stileVariante = 5)
        {
            var p = new EscPos();
            p.Normale().Grassetto(true).Sinistra()
             .Testo(new string('*', L))
             .Testo("***" + new string(' ', L - 6) + "***");
            p.Centro().DoppiaDimensione().Inverso(true).Testo("  *** STORNO ***  ").Inverso(false).Normale();
            p.Sinistra()
             .Testo("***" + new string(' ', L - 6) + "***")
             .Testo(new string('*', L)).Grassetto(false);

            p.Normale().Testo(EscPos.DueColonne(d.NomeCentro.ToUpperInvariant(), d.Quando.ToString("dd/MM/yy HH:mm", It)));
            if (!string.IsNullOrEmpty(d.Operatore)) p.Testo($"Op: {d.Operatore}");
            if (!string.IsNullOrWhiteSpace(d.NomeSala)) p.Grassetto(true).Testo(d.NomeSala.ToUpperInvariant()).Grassetto(false);

            p.Testo(Trattini);
            p.Centro().Grassetto(true).DoppiaDimensione().Testo(Tavolo(d)).Normale().Grassetto(false);
            if (!string.IsNullOrWhiteSpace(d.Asporto?.Nome)) p.Grassetto(true).DoppiaAltezza().Testo(d.Asporto.Nome.Trim().ToUpperInvariant()).Normale().Grassetto(false);
            p.Sinistra().Testo(Trattini);

            foreach (var r in d.Righe.Where(x => x.Tipo == TipoRiga.Prodotto))
            {
                Articolo(p, r, "- ", stileProdotto, stileVariante);
                p.Testo("      ^^^ STORNATO ^^^");
            }

            p.Normale().Testo(Trattini);
            p.Grassetto(true).Inverso(true).Testo($"  STORNATI: {Pezzi(d.Righe)} pezzi  ").Inverso(false).Grassetto(false);
            p.Grassetto(true)
             .Testo(new string('*', L))
             .Testo("***           FINE STORNO" + new string(' ', L - 28) + "***")
             .Testo(new string('*', L))
             .Grassetto(false);
            return p.Byte();
        }

        // ══════════════ VAI PORTATA ══════════════

        public static byte[] Vai(DatiComanda d, int stileProdotto, int cicalino, int stileVariante = 5)
        {
            var p = new EscPos();
            p.Normale().Grassetto(true).Sinistra().Testo(new string('=', L));
            p.Centro().DoppiaDimensione().Inverso(true).Testo($" VAI {d.NomeSeparatore.ToUpperInvariant()} ").Inverso(false).Normale();
            p.Sinistra().Testo(new string('=', L)).Grassetto(false);

            p.Testo(EscPos.DueColonne(d.NomeCentro.ToUpperInvariant(), d.Quando.ToString("dd/MM/yy HH:mm", It)));
            if (!string.IsNullOrEmpty(d.Operatore)) p.Testo($"Op: {d.Operatore}");
            if (!string.IsNullOrWhiteSpace(d.NomeSala)) p.Grassetto(true).Testo(d.NomeSala.ToUpperInvariant()).Grassetto(false);

            p.Testo(Trattini);
            p.Centro().Grassetto(true).DoppiaDimensione().Testo(Tavolo(d)).Normale().Grassetto(false);
            if (!string.IsNullOrWhiteSpace(d.Asporto?.Nome)) p.Grassetto(true).DoppiaAltezza().Testo(d.Asporto.Nome.Trim().ToUpperInvariant()).Normale().Grassetto(false);
            p.Sinistra().Testo(Trattini);

            foreach (var r in d.Righe.Where(x => x.Tipo == TipoRiga.Prodotto))
            {
                Articolo(p, r, " ", stileProdotto, stileVariante);
            }

            if (d.AltriCentri != null && d.AltriCentri.Count > 0)
            {
                p.Normale();
                foreach (var altro in d.AltriCentri)
                    foreach (var r in altro.Value.Where(x => x.Tipo == TipoRiga.Prodotto))
                        p.Testo($"  {Qta(r)} {r.Descrizione}");
            }

            p.Testo(Trattini);
            p.Centro().Grassetto(true).Inverso(true).Testo($"  MARCIA: {Pezzi(d.Righe)} pezzi  ").Inverso(false).Grassetto(false);
            p.Grassetto(true).Testo(new string('=', L)).Grassetto(false);
            p.Sinistra();
            return p.Byte();
        }

        // ══════════════ accorpa / esplodi (come il PC) ══════════════

        private static List<RigaScontrino> Accorpa(IEnumerable<RigaScontrino> righe)
        {
            var ris = new List<RigaScontrino>();
            foreach (var r in righe.Where(x => x.Tipo == TipoRiga.Prodotto))
            {
                var es = PuoAccorpare(r)
                    ? ris.FirstOrDefault(x => PuoAccorpare(x) && x.ProdottoId == r.ProdottoId && x.PrezzoCentesimi == r.PrezzoCentesimi)
                    : null;
                if (es != null) es.Quantita += r.Quantita; else ris.Add(r.Copia());
            }
            return ris;
        }

        /// <summary>Accorpa dentro ogni sezione portata, lasciando i separatori al loro posto.</summary>
        private static List<RigaScontrino> AccorpaFlusso(IEnumerable<RigaScontrino> flusso)
        {
            var ris = new List<RigaScontrino>();
            int inizioSezione = 0;
            foreach (var r in flusso)
            {
                if (r.Tipo == TipoRiga.Portata) { ris.Add(r); inizioSezione = ris.Count; continue; }
                RigaScontrino es = null;
                if (PuoAccorpare(r))
                    for (int i = inizioSezione; i < ris.Count; i++)
                    {
                        var x = ris[i];
                        if (x.Tipo == TipoRiga.Prodotto && PuoAccorpare(x) && x.ProdottoId == r.ProdottoId &&
                            x.PrezzoCentesimi == r.PrezzoCentesimi && x.CentroProduzioneId == r.CentroProduzioneId) { es = x; break; }
                    }
                if (es != null) es.Quantita += r.Quantita; else ris.Add(r.Copia());
            }
            return ris;
        }

        private static bool PuoAccorpare(RigaScontrino r) => !r.IsAPeso && r.ProdottoId.HasValue && string.IsNullOrEmpty(r.VariantiTesto);

        private static List<RigaScontrino> Esplodi(IEnumerable<RigaScontrino> righe)
        {
            var ris = new List<RigaScontrino>();
            foreach (var r in righe.Where(x => x.Tipo == TipoRiga.Prodotto || x.Tipo == TipoRiga.Portata))
            {
                if (r.Tipo == TipoRiga.Prodotto && !r.IsAPeso && string.IsNullOrEmpty(r.VariantiTesto) && r.Quantita > 1 && r.Quantita == Math.Floor(r.Quantita))
                    for (int i = 0; i < (int)r.Quantita; i++) { var c = r.Copia(); c.Quantita = 1; ris.Add(c); }
                else ris.Add(r.Copia());
            }
            return ris;
        }
    }
}
