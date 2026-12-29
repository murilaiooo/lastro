using System.Security.Principal;
using System.ServiceProcess;
using Lastro.Service;
using Lastro.Core.Thermal;
using Lastro.Sources;
using Lastro.Storage;
using Lastro.Contracts;
using Microsoft.Win32;

// Instalado, o serviço ignora qualquer argumento e lê a configuração de uma chave que só administrador altera.
// `--dev <pasta>` só vale fora do SCM: roda como a própria pessoa, sem instalar nada.
if (!Environment.UserInteractive || args.Length == 0)
{
    ServiceBase.Run(new LastroService());
    return;
}
// --simulado troca as peças de verdade por uma placa de mentira
if (args is not ["--dev", var folder, ..]) { Console.Error.WriteLine("Uso: Lastro.Service --dev <pasta> [segundos] [--simulado]"); Environment.ExitCode = 2; return; }

using var me = WindowsIdentity.GetCurrent();
using var host = new Host(Path.GetFullPath(folder), Path.Combine(Path.GetFullPath(folder), "backup"), PipeClient.Development, me.User!, me.User!, Console.WriteLine, args.Contains("--simulado"));
using var end = new ManualResetEventSlim();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; end.Set(); };
// Arquivo "parar" na pasta encerra com o último minuto fechado, mesmo sem console
var until = args.Length > 2 && args[2] != "--simulado" ? DateTime.UtcNow.AddSeconds(int.Parse(args[2])) : DateTime.MaxValue;
var signal = Path.Combine(folder, "parar");
File.Delete(signal);
while (!end.Wait(500) && DateTime.UtcNow < until && !File.Exists(signal)) { }

namespace Lastro.Service
{
    internal sealed class Host : IDisposable
    {
        private readonly Store _store;
        private readonly Recorder _recorder;
        private readonly PipeServer _pipe;
        private readonly ThermalHost _thermal;
        private readonly Action<string> _log;

        public Host(string data, string backup, string pipe, SecurityIdentifier owner, SecurityIdentifier self, Action<string>? also = null, bool simulated = false, Action? quit = null)
        {
            Directory.CreateDirectory(data);
            var file = Path.Combine(data, "lastro.log");
            var gate = new Lock();
            _log = m =>
            {
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {m}";
                also?.Invoke(line);
                try
                {
                    lock (gate)
                    {
                        if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Move(file, file + ".1", true);
                        File.AppendAllText(file, line + Environment.NewLine);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* O log não pode encerrar o gravador se o volume falhar. */ }
            };
            _store = Store.Open(Path.Combine(data, "lastro.db"), backup, DateTime.Now, _log, out var rescued);
            var installed = pipe == PipeClient.Installed;
            var sensors = Path.Combine(data, "sensores");
            List<(string, Func<IThermalProvider>)> sources = simulated ? [("Placa simulada", () => new FakeBoard())] :
            [
                ("Placa de vídeo, ventoinhas", () => new NvmlThermal()), ("Temperatura dos discos", () => new NvmeThermal()),
                .. Laptop.Portable ? new (string, Func<IThermalProvider>)[] { ("Interior do notebook", () => new ZoneThermal()) } : [],
                ("Placa-mãe e processador", () => new BrokerClient(installed ? BrokerClient.Installed : BrokerClient.Development, installed ? [new(WellKnownSidType.BuiltinAdministratorsSid, null)] : [self])),
            ];
            _thermal = new(sources, sensors, () => Clock.Now().InterruptMs, simulated) { Bench = !installed };
            _recorder = new(_store, backup, _log, installed ? "Lastro-Rede" : "Lastro-Rede-dev", null, _thermal) { Owner = owner, Note = rescued };
            _recorder.Failed += e => { Failed?.Invoke(e); };
            _pipe = new(pipe, owner, self, _recorder, _log, quit is null ? null : () => { _log("A pessoa fechou o Lastro por completo"); _thermal.Closing = true; quit(); });
            _recorder.Start();
            _pipe.Start();
        }
        public event Action<Exception>? Failed;
        public void Dispose() { /* as ventoinhas voltam ao firmware antes de tudo */ _pipe.Dispose(); _thermal.Dispose(); _recorder.Dispose(); _store.Dispose(); }
    }

    internal sealed class LastroService : ServiceBase
    {
        private Host? _host; private Timer? _calm;
        public LastroService() { ServiceName = "Lastro"; CanShutdown = true; CanStop = true; AutoLog = false; }

        protected override void OnStart(string[] args)
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Lastro") ?? throw new InvalidOperationException("Configuração ausente. Rode o instalador.");
            string V(string n) => k.GetValue(n) as string ?? throw new InvalidOperationException($"Configuração {n} ausente.");
            var self = (SecurityIdentifier)new NTAccount(@"NT SERVICE\Lastro").Translate(typeof(SecurityIdentifier));
            // Ao ligar o PC, o Lastro passa na frente até as ventoinhas e a tela terem dados. Depois volta a ser discreto
            Priority(System.Diagnostics.ProcessPriorityClass.High);
            _calm = new(_ => Priority(System.Diagnostics.ProcessPriorityClass.Normal), null, 60_000, Timeout.Infinite);
            // O disco do histórico pode aparecer depois do serviço
            RequestAdditionalTime(600_000); // um histórico com defeito é conferido inteiro antes de voltar da cópia
            var data = V("Dados");
            for (var i = 0; i < 240 && !Directory.Exists(data); i++) Thread.Sleep(250);
            _host = new(data, V("Backup"), PipeClient.Installed, new(V("Dono")), self, quit: Leave);
            // Sem gravador não há por que ficar de pé: o SCM reinicia
            _host.Failed += _ => Environment.Exit(1);
        }
        /// <summary>A resposta sai antes de o serviço parar. Parar por vontade própria não conta como falha: o Windows não o reabre.</summary>
        private void Leave() => _ = Task.Run(async () => { await Task.Delay(300); Stop(); });
        private static void Priority(System.Diagnostics.ProcessPriorityClass p)
        {
            try { using var me = System.Diagnostics.Process.GetCurrentProcess(); me.PriorityClass = p; }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { /* sem prioridade, só demora um pouco mais */ }
        }
        protected override void OnStop() { _calm?.Dispose(); _host?.Dispose(); _host = null; }
        protected override void OnShutdown() => OnStop();
    }
}
