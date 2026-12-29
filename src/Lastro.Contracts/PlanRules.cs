using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Lastro.Contracts;

/// <param name="Exe">Só o nome do arquivo, sem caminho, como "editor.exe".</param>
/// <param name="Plan">Vazio não mexe no plano.</param>
/// <param name="Priority">0 não mexe, 1 menor, 2 maior, 3 alta. Tempo real não existe aqui: pode travar o PC.</param>
/// <param name="Cores">0 não mexe, 1 primeira metade do processador, 2 segunda metade.</param>
public sealed record PlanRule(string Exe, Guid Plan, int Priority = 0, int Cores = 0);
/// <param name="Before">O plano de antes, para devolver.</param>
/// <param name="Left">A pessoa trocou o plano no meio: o Lastro não mexe mais até o programa fechar.</param>
public sealed record PlanHeld(Guid Before, Guid Ours, bool Left = false);

/// <summary>Plano de energia por programa. Vale a primeira regra da lista com o programa aberto. Quando ele fecha, o plano de antes volta.</summary>
public static class PlanRules
{
    public static (Guid? Set, PlanHeld? Held) Step(IReadOnlyList<PlanRule> rules, Func<string, bool> open, Guid now, PlanHeld? held)
    {
        if (rules.FirstOrDefault(r => r.Plan != Guid.Empty && open(r.Exe)) is not { } r) return held is { Left: false } h && now == h.Ours && now != h.Before ? (h.Before, null) : (null, null);
        if (held is null) return (now == r.Plan ? null : r.Plan, new(now, r.Plan));
        if (held.Left) return (null, held);
        if (now != held.Ours) return (null, held with { Left = true });
        return r.Plan == held.Ours ? (null, held) : (r.Plan, held with { Ours = r.Plan });
    }

    private static string Folder => Path.GetDirectoryName(Path.GetFullPath(UserPrefs.File))!;
    private static string RulesFile => Path.Combine(Folder, "regras.json");
    private static string HeldFile => Path.Combine(Folder, "regras-agora.json");
    public static PlanRule[] Load() => (Read<PlanRule[]>(RulesFile) ?? []).Where(r => r is not null && Valid(r.Exe)).Take(50).ToArray();
    public static bool Save(PlanRule[] r) => Write(RulesFile, r);
    public static PlanHeld? Held() => Read<PlanHeld>(HeldFile);
    public static bool Hold(PlanHeld? h) { if (h is not null) return Write(HeldFile, h); try { File.Delete(HeldFile); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
    public static bool Valid(string? exe) => exe is { Length: > 4 and < 200 } && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && exe.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static string KnownFile => Path.Combine(Folder, "rede-conhecidos.json");
    /// <summary>Programas que já usaram a internet. Nulo na primeira vez.</summary>
    public static string[]? KnownOnline() => Read<string[]>(KnownFile)?.Where(x => x is not null).ToArray();
    public static bool KnowOnline(string[] names) => Write(KnownFile, names);

    private static T? Read<T>(string f) where T : class
    {
        try { return File.Exists(f) ? JsonSerializer.Deserialize<T>(File.ReadAllText(f)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    private static bool Write<T>(string f, T v)
    {
        try { Directory.CreateDirectory(Folder); File.WriteAllText(f + ".novo", JsonSerializer.Serialize(v)); File.Move(f + ".novo", f, true); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Prioridade e núcleos por programa. Aplica uma vez em cada programa aberto; depois respeita quem mudar. Apagar a regra devolve o que era.</summary>
public sealed class ProgramTuner
{
    private sealed record Held(PlanRule Rule, ProcessPriorityClass Priority, nint Cores, bool Ok);
    private readonly Dictionary<(int Pid, DateTime Start), Held> _held = [];
    public static bool Halves => Environment.ProcessorCount is >= 4 and <= 64 && Environment.ProcessorCount % 2 == 0;
    public static ProcessPriorityClass? Class(int p) => p switch { 1 => ProcessPriorityClass.BelowNormal, 2 => ProcessPriorityClass.AboveNormal, 3 => ProcessPriorityClass.High, _ => null };
    /// <summary>Metade dos núcleos, na ordem do Windows. Num Ryzen de dois blocos, cada metade é um bloco.</summary>
    public static ulong? Mask(int cores, int threads) => cores is 1 or 2 && threads is >= 4 and <= 64 && threads % 2 == 0 ? ((1UL << threads / 2) - 1) << (cores == 2 ? threads / 2 : 0) : null;

    public void Step(IReadOnlyList<PlanRule> rules)
    {
        rules = [.. rules.Where(r => r.Priority != 0 || r.Cores != 0)]; if (rules.Count == 0 && _held.Count == 0) return;
        var alive = new HashSet<(int, DateTime)>();
        foreach (var r in rules)
            foreach (var p in Process.GetProcessesByName(r.Exe[..^4]))
                using (p)
                    try
                    {
                        if (p.SessionId != Mine) continue;
                        var key = (p.Id, p.StartTime); if (!alive.Add(key)) continue; // vale a primeira regra da lista
                        if (_held.TryGetValue(key, out var h)) { if (h.Rule == r) continue; if (h.Ok) Put(p, h.Priority, h.Cores); }
                        var (was, on) = h is { Ok: true } ? (h.Priority, h.Cores) : (p.PriorityClass, p.ProcessorAffinity); var ok = false;
                        try { if (Class(r.Priority) is { } c) { p.PriorityClass = c; ok = true; } if (Mask(r.Cores, Environment.ProcessorCount) is { } m) { p.ProcessorAffinity = (nint)(long)m; ok = true; } }
                        finally { _held[key] = new(r, was, on, ok); }
                    }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { } // protegido ou já fechado
        foreach (var (key, h) in _held.Where(x => !alive.Contains(x.Key)).ToArray())
        {
            _held.Remove(key); if (!h.Ok) continue;
            try { using var p = Process.GetProcessById(key.Pid); if (p.StartTime == key.Start) Put(p, h.Priority, h.Cores); }
            catch (Exception e) when (e is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
        }
    }
    private static readonly int Mine = Session();
    private static int Session() { using var p = Process.GetCurrentProcess(); return p.SessionId; }
    private static void Put(Process p, ProcessPriorityClass c, nint cores) { p.PriorityClass = c; p.ProcessorAffinity = cores; }
}

/// <summary>Planos de energia do Windows. Trocar entre os que existem não pede administrador.</summary>
public static class PowerPlans
{
    public static Guid? Now()
    {
        if (PowerGetActiveScheme(0, out var p) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); }
    }
    public static bool Set(Guid g) => PowerSetActiveScheme(0, ref g) == 0;
    public static (Guid Id, string Name)[] All()
    {
        var l = new List<(Guid, string)>();
        for (uint i = 0; i < 64; i++)
        {
            var b = new byte[16]; uint n = 16;
            if (PowerEnumerate(0, 0, 0, 16, i, b, ref n) != 0) break;
            var g = new Guid(b); var t = new byte[1024]; n = 1024;
            l.Add((g, PowerReadFriendlyName(0, ref g, 0, 0, t, ref n) == 0 ? Encoding.Unicode.GetString(t, 0, (int)Math.Min(n, 1024)).TrimEnd('\0') : g.ToString()));
        }
        return [.. l];
    }
    private static Guid Screen = new("7516b95f-f776-4464-8c53-06167f40cc99"), ScreenOff = new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e"), Sleep = new("238c9fa8-0aad-41ed-83f4-97be242c8f20"), SleepAfter = new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
    /// <summary>Segundos sem uso, na tomada, até a tela apagar e o PC suspender. Zero é nunca. Nulo é não deu para ler.</summary>
    public static (uint? Screen, uint? Sleep) Idle(Guid g) => (PowerReadACValueIndex(0, ref g, ref Screen, ref ScreenOff, out var a) == 0 ? a : null, PowerReadACValueIndex(0, ref g, ref Sleep, ref SleepAfter, out var b) == 0 ? b : null);
    /// <summary>O que este plano faz com o PC parado, em uma frase.</summary>
    public static string Tell(uint? screen, uint? sleep)
    {
        if (screen is null || sleep is null) return "Não deu para ler quando este plano apaga a tela ou suspende o PC. Confira nas opções de energia do Windows.";
        if (screen == 0 && sleep == 0) return "Com o PC parado, este plano não apaga a tela nem suspende.";
        static string T(uint s) => s < 60 ? $"{s} s" : $"{s / 60} min";
        var a = screen == 0 ? "não apaga a tela" : $"apaga a tela após {T(screen.Value)} sem uso"; var b = sleep == 0 ? "não suspende o PC" : $"suspende o PC após {T(sleep.Value)} sem uso";
        return $"Atenção: na tomada, este plano {a} e {b}. Se o PC já estiver parado há mais tempo, isso pode acontecer logo na troca.";
    }
    [DllImport("powrprof")] private static extern uint PowerReadACValueIndex(nint root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint v);
    [DllImport("powrprof")] private static extern uint PowerGetActiveScheme(nint root, out nint g);
    [DllImport("powrprof")] private static extern uint PowerSetActiveScheme(nint root, ref Guid g);
    [DllImport("powrprof")] private static extern uint PowerEnumerate(nint root, nint scheme, nint sub, uint access, uint index, byte[] b, ref uint n);
    [DllImport("powrprof")] private static extern uint PowerReadFriendlyName(nint root, ref Guid scheme, nint sub, nint setting, byte[] b, ref uint n);
    [DllImport("kernel32")] private static extern nint LocalFree(nint p);
}
