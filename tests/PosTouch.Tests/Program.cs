using System;
using PosTouch.Tests;

// Test automatici di POS Touch Android (logica del Core).
// POSTOUCH_TEST_DB=0 salta i test sui database (servono le librerie SQLite vere).
Verifica.Esegui("Carrello", TestCarrello.Esegui);
Verifica.Esegui("Tastierino", TestTastierino.Esegui);
Verifica.Esegui("Varianti", TestVarianti.Esegui);
Verifica.Esegui("Barcode bilancia", TestBilancia.Esegui);
Verifica.Esegui("Opzioni di stampa", TestStampe.Esegui);
Verifica.Esegui("Unisci tavoli e password assistenza", TestUnione.Esegui);
Verifica.Esegui("Asporto: fasce, campi, comanda", TestAsporto.Esegui);
Verifica.Esegui("Correzioni revisione", TestCorrezioni.Esegui);
if (Environment.GetEnvironmentVariable("POSTOUCH_TEST_DB") != "0")
{
    Verifica.Esegui("Archivio tavoli (SQLite)", TestArchivio.Esegui);
    Verifica.Esegui("Mappa: lettura tavoli aperti nuova = vecchia (SQLite)", TestApertiConfronto.Esegui);
    Verifica.Esegui("Stampante ferma: avviso a ogni comanda nuova (SQLite)", TestAvvisoFerme.Esegui);
    Verifica.Esegui("Asporto: numeri, registro, clienti (SQLite)", TestAsporto.EseguiDb);
    Verifica.Esegui("Import catalogo (SQLite)", TestCatalogo.Esegui);
    Verifica.Esegui("Operatori e turni (SQLite)", TestOperatori.Esegui);
    Verifica.Esegui("Fattorini senza PIN (SQLite)", TestCorrezioni.EseguiDb);
    Verifica.Esegui("Emissione scontrino (registratore finto)", TestVendita.Esegui);
    Verifica.Esegui("Driver 3i contro registratore finto (guasti)", TestFinto3i.Esegui);
    Verifica.Esegui("Driver Epson contro stampante finta (guasti)", TestFintoEpson.Esegui);
    Verifica.Esegui("Revisione v0.41 (stampe, sposta conto, asporto, descrizioni)", TestRevisione41.Esegui);
    Verifica.Esegui("Revisione v0.42 (documento in corso, numero RT, coda stampe, uscite)", TestRevisione42.Esegui);
}

// test di carico (serata piena simulata): solo su richiesta, flusso "Test di carico" su GitHub
if (Environment.GetEnvironmentVariable("POSTOUCH_CARICO") == "1")
    Verifica.Esegui("Carico: serata piena con asporto", TestCarico.Esegui);

Console.WriteLine($"\n{Verifica.Totale - Verifica.Errori}/{Verifica.Totale} controlli superati, {Verifica.Errori} errori");
return Verifica.Errori == 0 ? 0 : 1;
