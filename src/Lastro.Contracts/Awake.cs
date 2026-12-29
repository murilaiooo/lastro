using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Lastro.Contracts;

/// <summary>
/// Fechar por completo e abrir de novo. Quem fecha é o próprio serviço, a pedido do dono. Abrir é um direito que o instalador deu ao dono,
/// só para o serviço do Lastro e para a tarefa que abre o componente de sensores.
/// </summary>
public static class Awake
{
    /// <summary>Anotação do componente de sensores: a pessoa fechou o Lastro. Sem ela, a tarefa o abriria de novo em um minuto.</summary>
    public const string Marker = "fechado";
    private const string Service = "Lastro", Task = "Lastro Sensores";

    /// <summary>O componente deve continuar fechado: a pessoa fechou depois que o PC ligou, e o serviço segue parado.</summary>
    public static bool Rests(DateTime? closedUtc, DateTime bootUtc, bool? stopped) => closedUtc is { } c && c > bootUtc && stopped == true;

    /// <returns>Verdadeiro quando o serviço está instalado e parado. Nulo quando não dá para saber.</returns>
    public static bool? Stopped() => State() is { } s ? s == 1 : null;

    /// <summary>Traz de volta o que foi fechado por completo. Com tudo aberto, não faz nada.</summary>
    public static void Up()
    {
        // Fechando neste instante: espera terminar, para não ficar pela metade
        for (var i = 0; i < 100 && State() == 3; i++) Thread.Sleep(200);
        if (State() == 1 && Start()) Component();
    }

    private static long _tried; private static int _wait = 1;
    /// <summary>O componente de sensores caiu com o serviço de pé: abre já, sem esperar o minuto da tarefa. Num PC em que ele não abre, tenta cada vez menos.</summary>
    public static void Sensors()
    {
        try { if (Mutex.TryOpenExisting(@"Global\Lastro.Sensores", out var m)) { m.Dispose(); _wait = 1; return; } }
        catch (UnauthorizedAccessException) { _wait = 1; return; } // existe, e é do administrador
        catch (IOException) { return; }
        if (Environment.TickCount64 - _tried < _wait * 60_000L || State() != 4) return;
        (_tried, _wait) = (Environment.TickCount64, Math.Min(_wait * 2, 60)); Component();
    }
    private static void Component()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"/run /tn \"{Task}\"") { UseShellExecute = false, CreateNoWindow = true });
            p?.WaitForExit(5000);
        }
        catch (System.ComponentModel.Win32Exception) { /* a própria tarefa confere de minuto em minuto */ }
    }

    private static int? State()
    {
        int? r = null;
        Open(4, s => { if (QueryServiceStatus(s, out var x)) r = x.State; });
        return r;
    }
    private static bool Start() { var ok = false; Open(0x10, s => ok = StartServiceW(s, 0, 0) || Marshal.GetLastPInvokeError() == 1056); return ok; }
    private static void Open(uint access, Action<nint> use)
    {
        var m = OpenSCManagerW(0, 0, 1); if (m == 0) return;
        try { var s = OpenServiceW(m, Service, access); if (s == 0) return; try { use(s); } finally { CloseServiceHandle(s); } }
        finally { CloseServiceHandle(m); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Status { public int Type, State, Accepted, Exit, Specific, Check, Wait; }
    [DllImport("advapi32", SetLastError = true)] private static extern nint OpenSCManagerW(nint machine, nint database, uint access);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenServiceW(nint m, string name, uint access);
    [DllImport("advapi32", SetLastError = true)] private static extern bool QueryServiceStatus(nint s, out Status status);
    [DllImport("advapi32", SetLastError = true)] private static extern bool StartServiceW(nint s, int n, nint a);
    [DllImport("advapi32")] private static extern bool CloseServiceHandle(nint s);
}

/// <summary>Pede ao serviço que feche por completo e espera ele parar.</summary>
public static class Leave
{
    public static async Task<bool> Service(PipeClient pipe)
    {
        if (Awake.Stopped() != false) return true; // já parado, ou ensaio sem serviço instalado
        try { if (!await pipe.AskAsync<bool>(Op.Quit)) return false; }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or ServiceError or UnauthorizedAccessException) { return Awake.Stopped() == true; }
        for (var i = 0; i < 200; i++) { if (Awake.Stopped() == true) return true; await Task.Delay(250); }
        return false;
    }
}
