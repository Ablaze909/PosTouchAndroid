namespace PosTouch.Core.Modelli
{
    /// <summary>Categoria prodotti (tabella Categorie di pos.db). Il reparto fiscale sta qui.</summary>
    public class Categoria
    {
        public int Id { get; set; }
        public string Nome { get; set; } = "";
        public int RepartoFiscale { get; set; }
        public int AliquotaIVA { get; set; } = 10;
        public string Colore { get; set; } = "#4CAF50";
        public string ColoreTesto { get; set; } = "#000000";
        public string Icona { get; set; } = "";
        public int Ordine { get; set; }
        /// <summary>Centro di produzione delle comande (0 = nessuna stampa).</summary>
        public int CentroProduzioneId { get; set; }
        /// <summary>Comanda da banco: gli articoli di questa categoria non vanno in comanda (EscludiComandaBanco del PC).</summary>
        public bool EscludiComandaBanco { get; set; }
        /// <summary>⚡ SUBITO automatico (colonna Subito del PC): al tavolo con le portate gli articoli vanno sempre nella portata SUBITO.</summary>
        public bool Subito { get; set; }
        /// <summary>☕ Fine pasto (caffè, dolci, amari…): partita la comanda, sulla mappa il tavolo mostra la tazzina.</summary>
        public bool FinePasto { get; set; }
        /// <summary>Visibile nel POS (false = nascosta, come sul PC).</summary>
        public bool Attiva { get; set; } = true;
        /// <summary>Dove compare il reparto nella vendita (tutte accese = ovunque). I suoi articoli si vendono
        /// comunque con il barcode: si nasconde solo il tasto. (Attiva = false invece blocca anche il barcode.)</summary>
        public bool UsaBanco { get; set; } = true;
        public bool UsaTavoli { get; set; } = true;   // tavoli e conti
        public bool UsaAsporto { get; set; } = true;
        public bool UsaPalmare { get; set; } = true;  // per il palmare (prossimamente)

        public bool VisibileIn(ModoVendita modo) => modo switch
        {
            ModoVendita.Banco => UsaBanco,
            ModoVendita.Tavoli => UsaTavoli,
            ModoVendita.Asporto => UsaAsporto,
            ModoVendita.Palmare => UsaPalmare,
            _ => true
        };

        /// <summary>Numero articoli attivi (calcolato dal catalogo).</summary>
        public int NumeroProdotti { get; set; }

        /// <summary>Testo del tasto: icona + nome, come la barra categorie del PC.</summary>
        public string TestoTasto => string.IsNullOrWhiteSpace(Icona) ? Nome : $"{Icona}\n{Nome}";
    }

    /// <summary>Dove si sta vendendo: decide quali reparti si vedono.</summary>
    public enum ModoVendita { Banco, Tavoli, Asporto, Palmare }
}
