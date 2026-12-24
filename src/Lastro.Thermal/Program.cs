using System.Security.Principal;
using Lastro.Contracts;
using Lastro.Thermal;
using Microsoft.Win32;

// O único processo elevado do Lastro. Lê e comanda as peças que exigem administrador, e não faz mais nada.
var fake = args is ["--simulado", ..];
var watcher = args is ["--vigia", ..];
using var me = WindowsIdentity.GetCurrent();
var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
var folder = AppContext.BaseDirectory;
var authorized = false;
if (!fake)
{
    if (!watcher && args.Length != 0 || !new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator))
        return Server.Fail("Abra o componente pelo agendamento do Lastro com permissão de administrador.", 5);
    using var options = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Lastro");
    folder = options?.GetValue("Sensores") as string ?? "";
    if (folder.Length == 0 || !Directory.Exists(folder)) return Server.Fail("Configuração ausente. Rode o instalador do componente de sensores.", 2);
    // Só o instalador, elevado e a pedido da pessoa, grava isto
    authorized = options?.GetValue("ControleVentoinhas") is 1;
}
var diary = new Diary(fake ? null : folder);
if (watcher)
    try { return Watcher.Run(args, folder, m => diary.Say("[vigia] " + m)); }
    catch (Exception e) { diary.Say("[vigia] " + e.Message); return 8; }
using var one = new Mutex(false, fake ? "Lastro.Sensores.dev" : @"Global\Lastro.Sensores", out var mine);
if (!mine) return 7;
if (!fake)
{
    // Fechado pela pessoa: a tarefa tenta abrir de minuto em minuto, e ele continua fechado até o serviço voltar ou o PC ligar de novo
    var mark = Path.Combine(folder, Awake.Marker);
    if (Awake.Rests(File.Exists(mark) ? File.GetLastWriteTimeUtc(mark) : null, DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64), Awake.Stopped())) return 0;
    try { File.Delete(mark); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
}
var client = fake ? me.User! : (SecurityIdentifier)new NTAccount(@"NT SERVICE\Lastro").Translate(typeof(SecurityIdentifier));
using var server = new Server(fake, fake ? me.User! : admins, client, fake ? BrokerClient.Development : BrokerClient.Installed, folder, authorized, diary);
return server.Run(args);
