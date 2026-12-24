using System.Globalization;

namespace Lastro.Core;

/// <summary>Um evento do Windows já filtrado. Os campos são só os que o catálogo permite guardar.</summary>
public sealed record WinEvent(string Provider, int Id, long RecordId, long UtcMs, string Kind, int Severity, IReadOnlyDictionary<string, string> Fields);

/// <summary>Lista do que pode ser lido e gravado do Event Log. Campo que não está aqui é descartado. Ver SECURITY_MODEL.md, "Privacidade".</summary>
public static class EventCatalog
{
    /// <param name="Fields">Nome do campo, ou "#n" para posição. "nome=campo" renomeia.</param>
    /// <param name="Channel">Log do Windows onde o evento mora: System ou Application.</param>
    public sealed record Def(string Provider, int[] Ids, string Kind, int Severity, string[] Fields, string Channel = "System");

    public static readonly string[] Channels = ["System", "Application"];

    public static readonly Def[] All =
    [
        new("Microsoft-Windows-Kernel-Power", [41], "boot_after_crash", 2, ["BugcheckCode", "PowerButtonTimestamp", "LongPowerButtonPressDetected", "SleepInProgress"]),
        new("EventLog", [6008], "dirty_stop", 2, []),
        new("Microsoft-Windows-Kernel-General", [12], "boot", 0, []),
        new("Microsoft-Windows-Kernel-General", [13], "shutdown", 0, []),
        new("Microsoft-Windows-Kernel-Power", [42, 506], "sleep", 0, []),
        new("Microsoft-Windows-Kernel-Power", [107, 507], "resume", 0, []),
        new("User32", [1074], "stop_request", 0, ["app=param1", "type=param5"]),
        new("volmgr", [46, 161], "dump_failed", 1, []),
        new("Microsoft-Windows-WHEA-Logger", [], "hardware_error", 2, ["ErrorSource", "ErrorType", "ApicId", "MCABank"]),
        // O texto do nvlddmkm e do Display é do driver, sem nada da pessoa: o dispositivo e o motivo bastam para comparar ocorrências
        new("nvlddmkm", [13, 14, 153], "gpu_reset", 1, ["device=#0", "info=#1"]),
        new("Display", [4101], "gpu_reset", 1, ["driver=#0"]),
        new("storahci", [129], "sata_reset", 1, ["device=#0"]),
        new("stornvme", [11, 129], "nvme_error", 1, ["device=#0"]),
        new("disk", [7, 11, 51, 153], "disk_error", 1, ["device=#0"]),
        new("Microsoft-Windows-WER-SystemErrorReporting", [1001], "bluescreen", 2, ["code=param1"]),
        new("Microsoft-Windows-Kernel-General", [1], "clock", 0, ["TimeDeltaInMs"]),
        new("Microsoft-Windows-WindowsUpdateClient", [19], "update", 0, ["title=updateTitle"]),
        new("Microsoft-Windows-UserPnp", [20001], "driver", 0, ["driver=DriverName", "version=DriverVersion", "device=DriverDescription"]),
        // Log Application. Só nome do arquivo do programa e do módulo, versão e código: o caminho pode ter o nome da pessoa
        new("Application Error", [1000], "app_crash", 1, ["app=#0", "version=#1", "module=#3", "code=#6"], "Application"),
        new("Application Hang", [1002], "app_hang", 1, ["app=#0", "version=#1"], "Application"),
        new("Windows Error Reporting", [1001], "live_kernel", 1, ["name=#2", "code=#5"], "Application"),
    ];

    /// <summary>Códigos de LiveKernelEvent que o Windows usa para a placa de vídeo.</summary>
    private static readonly HashSet<string> GpuLiveCodes = ["141", "117", "1a1", "1a8", "193"];

    public static Def? Find(string provider, int id) =>
        Array.Find(All, d => d.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase) && (d.Ids.Length == 0 || d.Ids.Contains(id)));

    public static Def[] Of(string channel) => [.. All.Where(d => d.Channel == channel)];

    /// <returns>Nulo quando o evento não interessa.</returns>
    public static WinEvent? Filter(string provider, int id, long recordId, long utcMs, int level, IReadOnlyList<(string? Name, string Value)> data, byte[]? binary)
    {
        if (Find(provider, id) is not { } d) return null;
        var f = new Dictionary<string, string>();
        foreach (var spec in d.Fields)
        {
            var parts = spec.Split('=');
            var (to, from) = (parts[0], parts[^1]);
            var v = from[0] == '#' ? data.ElementAtOrDefault(int.Parse(from[1..], CultureInfo.InvariantCulture)).Value : data.FirstOrDefault(x => x.Name == from).Value;
            if (!string.IsNullOrEmpty(v)) f[to] = v;
        }
        // Tira a pasta antes de cortar o tamanho, para não sobrar pedaço de caminho
        if (f.TryGetValue("app", out var app)) f["app"] = FileName(app);
        if (f.TryGetValue("driver", out var drv)) f["driver"] = FileName(drv);
        if (f.TryGetValue("module", out var mod)) f["module"] = FileName(mod);
        foreach (var k in f.Keys.ToArray()) f[k] = Clean(f[k]);

        if (d.Kind == "dirty_stop" && StopUtcMs(binary) is { } stop) f["stop_utc_ms"] = stop.ToString(CultureInfo.InvariantCulture);
        if (d.Kind == "clock" && (!long.TryParse(f.GetValueOrDefault("TimeDeltaInMs"), out var delta) || Math.Abs(delta) < 60_000)) return null;
        if (d.Kind == "update" && f.GetValueOrDefault("title", "").Contains("KB2267602", StringComparison.Ordinal)) return null; // definições do antivírus, várias por dia
        // O WER 1001 repete os travamentos que o 1000 já trouxe. Só o LiveKernelEvent é novo
        if (d.Kind == "live_kernel")
        {
            if (!f.GetValueOrDefault("name", "").Equals("LiveKernelEvent", StringComparison.OrdinalIgnoreCase)) return null;
            f.Remove("name");
            f["code"] = f.GetValueOrDefault("code", "").Trim().ToLowerInvariant();
            if (GpuLiveCodes.Contains(f["code"])) f["gpu"] = "1";
        }
        var severity = d.Kind == "hardware_error" && level > 2 ? 1 : d.Severity; // nível 3 ou mais: o próprio hardware corrigiu
        return new(provider, id, recordId, utcMs, d.Kind, severity, f);
    }

    // Tira pasta e o nome do PC que o Windows põe entre parênteses. O caminho pode ter o nome da pessoa.
    private static string FileName(string s)
    {
        var exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) s = s[..(exe + 4)];
        s = s[(s.LastIndexOfAny(['\\', '/']) + 1)..];
        var p = s.IndexOf(" (", StringComparison.Ordinal);
        return p > 0 ? s[..p] : s;
    }

    private static string Clean(string s) => new([.. s.Where(c => !char.IsControl(c) && c is not ('‎' or '‏')).Take(200)]);

    /// <summary>O 6008 traz dois SYSTEMTIME no binário: hora local e depois UTC. O texto vem traduzido e com marcas invisíveis.</summary>
    public static long? StopUtcMs(byte[]? b)
    {
        if (b is null || b.Length < 32) return null;
        int W(int i) => BitConverter.ToUInt16(b, 16 + i * 2);
        try { return new DateTimeOffset(W(0), W(1), W(3), W(4), W(5), W(6), W(7), TimeSpan.Zero).ToUnixTimeMilliseconds(); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>
    /// O que costuma estar por trás de cada tipo de evento, em linguagem simples. Nunca afirma a causa deste caso:
    /// o Lastro não sabe, e o texto diz isso. Nulo quando não há nada útil a dizer.
    /// </summary>
    public static string? Hint(string kind) => kind switch
    {
        "gpu_reset" => "O Windows reiniciou o driver de vídeo porque a placa parou de responder por alguns segundos. Costuma vir do driver, de overclock ou subtensão, de temperatura ou da energia que chega à placa. Vários seguidos apontam para a placa ou o driver, não para um jogo só.",
        "live_kernel" => "O Windows guardou um relatório de travamento de hardware ou driver sem desligar o PC. Os códigos 141 e 117 são da placa de vídeo; o 1a8 é de dispositivo que demorou a voltar da suspensão.",
        "app_crash" => "O programa fechou sozinho. O módulo diz onde o erro aconteceu: se é um arquivo do próprio programa, o problema costuma ser dele; se é do Windows ou de um driver (nvwgf2umx, igd, amdxx), vale olhar o driver.",
        "app_hang" => "O programa ficou sem responder e foi fechado. Às vezes é o próprio programa; às vezes é um disco lento ou a memória cheia naquele momento.",
        "hardware_error" => "Erro corrigido ou detectado pelo processador, pela memória ou pelo barramento (WHEA). Um ou outro isolado acontece; vários seguidos pedem atenção a memória, overclock e temperatura.",
        "sata_reset" or "nvme_error" or "disk_error" => "O disco não respondeu como deveria. Repetido, olhe a saúde do disco em Armazenamento e o cabo ou o encaixe.",
        "dirty_stop" or "boot_after_crash" or "bluescreen" => "O PC parou sem desligar normalmente. Os números de antes da queda ajudam a separar temperatura, energia e carga.",
        _ => null,
    };

    /// <summary>
    /// Junta repetições: mesmo tipo, título e detalhe, a até 10 min uma da outra, viram uma linha com a contagem.
    /// A lista entra da mais nova para a mais antiga e sai igual. A linha que fica é a mais nova; o começo vai em FirstUtcMs.
    /// </summary>
    public static List<T> Collapse<T>(IReadOnlyList<T> newestFirst, Func<T, (string Kind, string Title, string Detail, long UtcMs)> key, Func<T, int, long, T> merged, long windowMs = 600_000)
    {
        var o = new List<T>(newestFirst.Count);
        for (var i = 0; i < newestFirst.Count;)
        {
            var k = key(newestFirst[i]);
            var (j, oldest) = (i + 1, k.UtcMs);
            while (j < newestFirst.Count && key(newestFirst[j]) is var n && (n.Kind, n.Title, n.Detail) == (k.Kind, k.Title, k.Detail) && oldest - n.UtcMs <= windowMs) { oldest = n.UtcMs; j++; }
            o.Add(j - i == 1 ? newestFirst[i] : merged(newestFirst[i], j - i, oldest));
            i = j;
        }
        return o;
    }

    public static (string Title, string Detail) Describe(string kind, IReadOnlyDictionary<string, string> f)
    {
        string G(string k) => f.GetValueOrDefault(k, "");
        string Port() => G("device").Replace(@"\Device\RaidPort", "Porta ").Replace(@"\Device\", "");
        return kind switch
        {
            "boot_after_crash" => ("Partida depois de um desligamento inesperado", G("BugcheckCode") is "" or "0" ? "O Windows não registrou a causa" : $"Código de parada {G("BugcheckCode")}"),
            "dirty_stop" => ("Desligamento inesperado", "Último sinal guardado pelo Windows"),
            "boot" => ("PC ligado", ""),
            "shutdown" => ("PC desligado", ""),
            "sleep" => ("Suspensão", ""),
            "resume" => ("Volta da suspensão", ""),
            "stop_request" => (G("type") is "restart" or "reiniciar" or "reinicialização" ? "Pedido de reinício" : "Pedido de desligamento", G("app") is { Length: > 0 } a ? $"Por {a}" : ""),
            "dump_failed" => ("O Windows não conseguiu gravar o despejo de memória", ""),
            "hardware_error" => ("Erro de hardware informado pelo Windows", G("ErrorSource") is { Length: > 0 } s ? $"Origem {s}" : ""),
            "gpu_reset" => ("Driver de vídeo reiniciou", string.Join(", ", new[] { G("driver"), G("device").Replace(@"\Device\", ""), G("info") }.Where(x => x.Length > 0))),
            "live_kernel" => (G("gpu") == "1" ? "Travamento da placa de vídeo registrado pelo Windows" : "Falha de hardware ou driver registrada pelo Windows", G("code") is { Length: > 0 } c ? $"Código {c}" : ""),
            "app_crash" => ($"{(G("app") is { Length: > 0 } a2 ? a2 : "Um programa")} fechou com erro", string.Join(", ", new[] { G("module") is { Length: > 0 } m ? $"módulo {m}" : "", G("code") is { Length: > 0 } x ? $"código {x}" : "" }.Where(y => y.Length > 0))),
            "app_hang" => ($"{(G("app") is { Length: > 0 } a3 ? a3 : "Um programa")} parou de responder", G("version") is { Length: > 0 } v ? $"versão {v}" : ""),
            "sata_reset" => ("Porta SATA reiniciada", Port()),
            "nvme_error" => ("Erro em disco NVMe", Port()),
            "disk_error" => ("Erro de disco", Port()),
            "bluescreen" => ("Tela azul", G("code")),
            "clock" => ("Relógio ajustado", long.TryParse(G("TimeDeltaInMs"), out var ms) ? $"{ms / 60000.0:0.#} min" : ""),
            "update" => ("Atualização instalada", G("title")),
            "driver" => ("Driver instalado", string.Join(" ", new[] { G("device"), G("version") }.Where(x => x.Length > 0))),
            _ => (kind, ""),
        };
    }
}
