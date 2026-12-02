using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PosTouch.Core.Modelli;
using PosTouch.Core.Sale;

namespace PosTouch.Core.Stampa
{
    /// <summary>Righe della comanda: articolo, gusti/varianti allineati, a capo a parola intera, separatori, prova stili.</summary>
    public static partial class LayoutComanda
    {
        /// <summary>StampaVariantiComanda del PC: gusti/varianti sotto l'articolo; "*testo" = nota evidenziata.</summary>
        /// <param name="colonne">rientro in colonne di carta: gusti e varianti partono sotto il nome dell'articolo</param>
        /// <summary>Gusto di una combinazione ("½ MARGHERITA", "1/5 …") e non variante.</summary>
        private static bool IsGusto(string t) => t.StartsWith("½") || t.StartsWith("⅓") || t.StartsWith("¼") || System.Text.RegularExpressions.Regex.IsMatch(t, @"^1/\d+ ");

        private static void Varianti(EscPos p, RigaScontrino r, int stileVariante, int colonne = 1, int stileGusto = 0)
        {
            if (string.IsNullOrEmpty(r.VariantiTesto)) return;
            foreach (var parte in r.VariantiTesto.Split('|'))
            {
                var t = parte.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("*"))
                {
                    int rientroNota = Math.Max(0, colonne - 1);
                    string nota = EscPos.Sanitizza(t.Substring(1).Replace('\n', ' ').Trim());
                    if (nota.Length == 0) continue;   // nota fatta solo di simboli tolti in stampa: niente "***  ***" vuoto
                    foreach (var riga in ACapo($" *** {nota} *** ", L - rientroNota - 2, L - rientroNota - 2))
                        p.Grassetto(true).Testo(new string(' ', rientroNota), false).Inverso(true).Testo(riga, false).Inverso(false).Grassetto(false).Testo("");
                }
                else
                {
                    int stile = stileGusto > 0 && IsGusto(t) ? stileGusto : stileVariante;
                    int larghezza = L / EscPos.LarghezzaStile(stile);
                    int rientro = Math.Min(larghezza / 2, Math.Max(1, colonne / EscPos.LarghezzaStile(stile)));
                    var spazi = new string(' ', rientro);
                    p.Stile(stile);
                    foreach (var riga in ACapo(t, larghezza - rientro, larghezza - rientro)) p.Testo(spazi + riga);
                    p.ResetStile();
                }
            }
        }

        /// <summary>Riga articolo ("prefisso" + quantità + descrizione) e sotto i suoi gusti/varianti allineati al nome.</summary>
        private static void Articolo(EscPos p, DatiComanda d, RigaScontrino r, string prefisso, int stileProdotto, int stileVariante)
        {
            bool lunga = d?.DescrizioneLunga == true;
            if (lunga) stileProdotto = d.StileLunga;
            string descrizione = lunga ? r.DescrizioneLungaOBreve : r.Descrizione;
            string testa = $"{prefisso}{Qta(r)}  ";
            // a capo a parola intera e seconda riga sotto il nome (la stampante da sola tagliava a metà parola e ripartiva dal bordo)
            int larghezza = L / EscPos.LarghezzaStile(stileProdotto);
            int rientro = Math.Min(testa.Length, larghezza / 2);
            p.Stile(stileProdotto);
            bool prima = true;
            foreach (var riga in ACapo(descrizione ?? "", larghezza - testa.Length, larghezza - rientro))
            {
                p.Testo((prima ? testa : new string(' ', rientro)) + riga);
                prima = false;
            }
            p.ResetStile();
            Varianti(p, r, stileVariante, Math.Min(L / 2, testa.Length * EscPos.LarghezzaStile(stileProdotto)), d?.StileGusto ?? 0);
        }

        /// <summary>
        /// 🎨 TEST STILI STAMPA (come sul PC): i 12 stili numerati e un esempio di comanda con gli stili scelti adesso,
        /// per decidere guardando la carta.
        /// </summary>
        public static byte[] ProvaStili(int stileProdotto, int stileVariante, int stileSeparatore, int stileGusto = 0, int stileLunga = 6)
        {
            var d = new DatiComanda { StileGusto = stileGusto, StileLunga = stileLunga };
            var dl = new DatiComanda { StileGusto = stileGusto, StileLunga = stileLunga, DescrizioneLunga = true };
            var p = new EscPos();
            p.Centro().Grassetto(true).DoppiaDimensione().Testo("TEST STILI").Normale().Grassetto(false).Sinistra().Testo(Trattini);
            for (int id = 1; id <= 12; id++)
            {
                // ogni nome nella sua riga: negli stili larghi va a capo a parola intera invece di spezzarsi
                p.Stile(id);
                foreach (var riga in ACapo($"{id:00} {EscPos.NomiStili[id - 1].Substring(EscPos.NomiStili[id - 1].IndexOf(' ') + 1)}", L / EscPos.LarghezzaStile(id), L / EscPos.LarghezzaStile(id)))
                    p.Testo(riga);
                p.ResetStile();
            }
            p.Testo(Trattini);
            p.Centro().Grassetto(true).Testo($"ESEMPIO: art. {stileProdotto} gusti {(stileGusto > 0 ? stileGusto : stileVariante)} var. {stileVariante} sep. {stileSeparatore}").Grassetto(false).Sinistra();
            p.Testo(Trattini);
            Articolo(p, d, new RigaScontrino { Descrizione = "MARGHERITA", Quantita = 2, VariantiTesto = "+ MOZZARELLA DI BUFALA|SENZA BASILICO|*BEN COTTA" }, "", stileProdotto, stileVariante);
            Articolo(p, d, new RigaScontrino { Descrizione = "PIZZA 2 GUSTI", Quantita = 1, VariantiTesto = "½ DIAVOLA|½ CAPRICCIOSA|+ PEPERONCINO" }, "", stileProdotto, stileVariante);
            p.Stile(stileSeparatore).Centro().Testo(RigaSeparatore("SEGUE", stileSeparatore)).ResetStile().Sinistra();
            Articolo(p, d, new RigaScontrino { Descrizione = "TAGLIATA", Quantita = 1, VariantiTesto = "MEDIA COTTURA" }, "", stileProdotto, stileVariante);
            p.Stile(stileSeparatore).Centro().Testo(RigaSeparatore("SEGUE 2", stileSeparatore)).ResetStile().Sinistra();
            Articolo(p, d, new RigaScontrino { Descrizione = "TIRAMISU'", Quantita = 2 }, "", stileProdotto, stileVariante);
            p.Testo(Trattini).Centro().Grassetto(true).Testo($"DESCRIZIONE LUNGA (stile {stileLunga})").Grassetto(false).Sinistra();
            Articolo(p, dl, new RigaScontrino { Descrizione = "PROSC. FUNGHI", DescrizioneLunga = "PIZZA PROSCIUTTO COTTO E FUNGHI CHAMPIGNON", Quantita = 1, VariantiTesto = "+ BUFALA" }, "", stileProdotto, stileVariante);
            return p.Byte();
        }

        /// <summary>Divide un testo in righe a parola intera (le parole più lunghe della riga si spezzano).</summary>
        public static List<string> ACapo(string testo, int primaRiga, int altreRighe)
        {
            testo = testo == null ? null : EscPos.Sanitizza(testo);   // si conta il testo come esce ("€" diventa "euro")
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
            nome = EscPos.Sanitizza(nome ?? "");
            // mai a capo, e almeno un trattino per lato (senza, "SEGUE 2" da solo non si capiva che era un separatore)
            if (nome.Length > spazio - 2) nome = nome.Substring(0, Math.Max(0, spazio - 2)).TrimEnd();
            int trattini = Math.Clamp((spazio - nome.Length) / 2, 1, 9);
            var t = new string('-', trattini);
            return t + nome + t;
        }
    }
}
