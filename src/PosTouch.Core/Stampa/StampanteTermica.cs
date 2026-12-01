using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using PosTouch.Core.Diagnostica;

namespace PosTouch.Core.Stampa
{
    /// <summary>Collegamento TCP alla stampante termica in rete (porta 9100), come sul PC.</summary>
    public class StampanteTermica : IDisposable
    {
        /// <summary>In Wi-Fi il primo collegamento dopo una pausa può superare 1,5 s: 3 s, poi un secondo tentativo immediato.</summary>
        private const int TimeoutConnessioneMs = 3000;
        private const int TimeoutInvioMs = 5000;

        private readonly string _ip;
        private readonly int _porta;
        private TcpClient _client;
        private NetworkStream _stream;

        public string UltimoErrore { get; private set; }

        public StampanteTermica(string ip, int porta)
        {
            _ip = ip;
            _porta = porta;
        }

        public async Task<bool> ConnettiAsync()
        {
            var inizio = DateTime.UtcNow;
            if (await TentativoAsync()) { Durata(inizio); return true; }
            await Task.Delay(300);   // rete appena svegliata: il secondo tentativo di solito va
            if (await TentativoAsync()) { Durata(inizio); return true; }
            LogManager.Warning($"Termica: {UltimoErrore}");
            return false;
        }

        /// <summary>Collegamenti lenti nel log: servono a capire se la rete ritarda le stampe.</summary>
        private void Durata(DateTime inizio)
        {
            var ms = (DateTime.UtcNow - inizio).TotalMilliseconds;
            if (ms > 700) LogManager.Info($"Termica {_ip}: collegata in {ms:0} ms (rete lenta)");
        }

        private async Task<bool> TentativoAsync()
        {
            try
            {
                _client = new TcpClient { SendTimeout = TimeoutInvioMs, NoDelay = true };
                using var cts = new CancellationTokenSource(TimeoutConnessioneMs);
                await _client.ConnectAsync(_ip, _porta, cts.Token);
                _stream = _client.GetStream();
                return true;
            }
            catch (OperationCanceledException)
            {
                UltimoErrore = $"Stampante non risponde ({_ip}:{_porta}).";
            }
            catch (Exception ex)
            {
                UltimoErrore = $"Stampante non raggiungibile ({_ip}:{_porta}): {PosTouch.Core.Diagnostica.ErroriRete.Testo(ex)}";
            }
            Chiudi();
            return false;
        }

        public async Task InviaAsync(byte[] dati)
        {
            using var cts = new CancellationTokenSource(TimeoutInvioMs);
            await _stream.WriteAsync(dati, 0, dati.Length, cts.Token);
            await _stream.FlushAsync(cts.Token);
        }

        /// <summary>
        /// Controllo di stato (DLE EOT): chiede alla stampante carta e coperchio prima di stampare.
        /// Restituisce null se pronta, altrimenti il motivo. Se la stampante non risponde allo stato si stampa lo stesso.
        /// </summary>
        public async Task<string> ControllaStatoAsync() => (await StatoAsync()).problema;

        /// <summary>
        /// Stato della stampante: problema (null = pronta) e se ha risposto ad almeno una domanda
        /// (le stampanti che non rispondono mai si smettono di interrogare, vedi AccessoStampanti).
        /// </summary>
        public async Task<(string problema, bool risposto)> StatoAsync()
        {
            bool risposto = false;
            try
            {
                // n=2: stato offline (bit 2 = coperchio aperto, bit 5 = carta finita che ferma la stampa, bit 6 = errore)
                var off = await ChiediStatoAsync(2);
                risposto |= off.HasValue;
                if (off.HasValue && (off.Value & 0x04) != 0) return ("Coperchio della stampante aperto: chiudilo.", true);
                if (off.HasValue && (off.Value & 0x20) != 0) return ("Carta finita: cambia il rotolo.", true);
                if (off.HasValue && (off.Value & 0x40) != 0)
                {
                    // n=3: quale errore (bit 3 = taglierina, bit 5 = guasto, bit 6 = si risolve da solo: testina calda o tensione)
                    var err = await ChiediStatoAsync(3);
                    if (err.HasValue && (err.Value & 0x08) != 0) return ("Taglierina bloccata: apri il coperchio, togli la carta inceppata e richiudi.", true);
                    if (err.HasValue && (err.Value & 0x20) != 0) return ("Guasto della stampante: spegnila e riaccendila.", true);
                    if (err.HasValue && (err.Value & 0x40) != 0) return ("Testina troppo calda: attendi qualche minuto, ripartirà da sola.", true);
                    return ("Stampante in errore: spegnila e riaccendila.", true);
                }
                // n=4: sensore carta (bit 5-6 = carta esaurita)
                var carta = await ChiediStatoAsync(4);
                risposto |= carta.HasValue;
                if (carta.HasValue && (carta.Value & 0x60) == 0x60) return ("Carta finita: cambia il rotolo.", true);
            }
            catch (Exception ex) { LogManager.Debug($"Controllo stato {_ip}: {ex.Message}"); }
            return (null, risposto);
        }

        private async Task<byte?> ChiediStatoAsync(byte n)
        {
            await _stream.WriteAsync(new byte[] { 0x10, 0x04, n }, 0, 3);
            await _stream.FlushAsync();
            var buf = new byte[1];
            using var cts = new CancellationTokenSource(800);
            try
            {
                int letti = await _stream.ReadAsync(buf, 0, 1, cts.Token);
                if (letti != 1) return null;
                // risposta ESC/POS valida: bit 0 = 0, bit 1 = 1, bit 4 = 1, bit 7 = 0. Altro (stampanti non compatibili,
                // byte rimasti nella rete) si ignora: meglio stampare che bloccare la cucina per una lettura sbagliata
                return (buf[0] & 0x93) == 0x12 ? buf[0] : null;
            }
            catch (OperationCanceledException) { return null; }
        }

        private void Chiudi()
        {
            try { _stream?.Dispose(); } catch { }
            try { _client?.Dispose(); } catch { }
            _stream = null;
            _client = null;
        }

        public void Dispose() => Chiudi();
    }
}
