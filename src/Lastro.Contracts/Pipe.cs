using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;

namespace Lastro.Contracts;

/// <summary>Só estes comandos existem. Nenhum recebe SQL, caminho ou programa a executar.</summary>
public enum Op : ushort
{
    Ok = 0, Error = 1,
    Hello = 10, Live, Series, Summary, Apps, Events, Changes, Incident, Status, Days, Disks, Games, AppHistory, Inventory, Settings, NetApps, NetSeries, NetNow, GameHints,
    AgentState = 30, AgentIdentity,
    Answer = 40, AppPrivate, Pause, BackupNow, SaveSettings, AppEdit, GameHintDismiss,
    ThermalLive = 50, ThermalInventory, ThermalSeries, ThermalStats, ThermalEvents, ThermalStorage, ThermalPreview, ProfileList, ProfileGet, ProfileCheck, CalibrationNow, Calibrations, AlertRules,
    SensorEdit = 80, ThermalPolicy, ThermalPolicyCancel, ProfileSave, ProfileActivate, ProfileDelete, ControlManual, ControlRelease, Calibrate, CalibrateCancel, SaveAlertRules, SilenceAlert, ThermalKeep,
    PairDetect = 93, ThermalRefresh, ProfileSelect, Quit,
    // Quadros, benchmark e o resto do roteiro de 17/12/2026. Grupo próprio: os de cima já estão perto do limite do grupo seguinte
    FramesLive = 110, Benches, BenchToggle, BenchEdit, EventContext, Insights, InsightVote, Destinations, DestSkip, DestErase,
    // Só entre o serviço e o componente de sensores. O serviço recusa estes
    BrokerHello = 100, BrokerRead, BrokerSet, BrokerRelease, BrokerQuit,
}

public sealed record HelloReply(int Protocol, long NowUtcMs, long FirstUtcMs, long CollectingSinceUtcMs, bool Paused, long RawSinceUtcMs = 0);
public sealed record RangeRequest(long FromUtcMs, long ToUtcMs);
public sealed record SeriesRequest(long FromUtcMs, int StepS, int Count);
public sealed record LiveReply(long UtcMs, double? CpuW, double? GpuW, double? GpuC, double? RxMbit, double? TxMbit, double? CpuPct, double? GpuPct, long? RamMib, int State, string? App,
    long? GpuFan = null, long? GpuMhz = null, long? VramMib = null, long? CommitMib = null, double? DiskReadMb = null, double? DiskWriteMb = null, double? DiskBusyPct = null, long? LinkMbps = null,
    float[]? Cores = null, double? CpuGhz = null, Core.Machine.BatteryState? Battery = null, bool GpuAsleep = false, bool Portable = false);
/// <param name="GapNetB">Parte de RxB e TxB que passou sem o Lastro gravar: só o contador do Windows sabe, e o gráfico não mostra.</param>
public sealed record SummaryReply(long OnMs, long InputMs, long PresentMs, long AwayMs, long AgentLostMs, long AsleepMs, double CpuKwh, double GpuKwh, double BulkKwh,
    bool LowerBound, double AwayKwh, double Coverage, long NoReadingMs, long RxB, long TxB, double? GpuCMax, double? NvmeCMax, double? AvgW,
    double? CpuPct = null, double? CpuPctMax = null, double? GpuPct = null, double? GpuPctMax = null, double? CpuWMax = null, double? GpuWMax = null, double? RamMib = null, double? RamMaxMib = null, double? CommitMaxMib = null, double? VramMaxMib = null,
    double? FanPct = null, long? PowerLimitMs = 0, long ThermalLimitMs = 0, double? RxMaxMbit = null, double? TxMaxMbit = null, long GameMs = 0, long GapNetB = 0);
public sealed record AppRow(long Id, string Name, string Kind, long FgMs, long? CpuMs, long? GpuMs, long? ReadKib, long? WriteKib, long? OpenMs = null, long? RamMaxMib = null);
/// <param name="Date">aaaammdd, no fuso do PC.</param>
public sealed record DayRow(int Date, long OnMs, long UseMs, long AwayMs, double CpuKwh, double GpuKwh, long RxB, long TxB, double? GpuCMax, long GameMs, bool Today);
public sealed record DiskRow(long Id, string Name, bool Nvme, double? TempC, double? TempMaxC, long? ReadKib, long? WriteKib, double? BusyPct, int? WearPct, long? WrittenB, long? ReadB, long? PowerHours, long? UnsafeStops, long? MediaErrors, long? HealthUtcMs);
public sealed record VolumeRow(string Name, long FreeB, long TotalB, long? BeforeFreeB, int? BeforeDate);
public sealed record DisksReply(DiskRow[] Disks, VolumeRow[] Volumes);
/// <summary>Uma partida de jogo: trechos em primeiro plano com menos de 10 min entre eles.</summary>
/// <param name="AvgFps">Quadros da partida, quando o Lastro os mediu (1.5 em diante). Mesmas regras de Lastro.Core.Frames.FrameMath.</param>
public sealed record GameRow(long AppId, string Name, long FromUtcMs, long ToUtcMs, long PlayedMs, double Kwh, double? AvgW, double? GpuCMax, double? GpuPct, double? CpuPct, double? RamMaxMib, double? VramMaxMib, long ThermalLimitMs,
    double? AvgFps = null, double? Low1Fps = null, double? Low01Fps = null, int? Stutters = null, string? PresentMode = null);
public sealed record AppHistoryRequest(long Id, long FromUtcMs, long ToUtcMs);
/// <param name="StepS">3600 ou 86400.</param>
public sealed record AppHistoryReply(int StepS, long[] StartUtcMs, long[] FgMs, long[] CpuMs, long[] GpuMs);
public sealed record Fact(string Key, string Value);
public sealed record AppEditRequest(long Id, string? Name, string? Kind);
/// <summary>Aplicativo sem rótulo de jogo que, na frente, usou a GPU como um jogo. É só sugestão: quem decide é a pessoa.</summary>
public sealed record GameHint(long AppId, string Name, long FgMs, long GpuMs);
public sealed record GameHintRequest(long AppId);
/// <summary>Quadros do jogo na frente, para o overlay e as telas. Nada disto é gravado: o que fica são os minutos.</summary>
/// <param name="On">Está medindo agora.</param>
/// <param name="Fps">Quadros do último segundo.</param>
/// <param name="Low1Fps">1 % baixo dos últimos 512 quadros. Nulo com menos de 100.</param>
/// <param name="Graph">Tempos de quadro em ms, do mais antigo para o mais novo. Vazio se ninguém pediu.</param>
/// <param name="Why">Por que não mede, em palavras para a pessoa. Nulo quando não há problema.</param>
/// <param name="BenchMs">Tempo da medição de benchmark em andamento. Nulo sem medição.</param>
public sealed record FramesLive(bool On, long? AppId, string? App, double? Fps, double? Low1Fps, double? FrameMs, double[] Graph, string? PresentMode, string? Why, int? Pid = null, long? BenchMs = null, int? BenchLimitS = null);

/// <summary>Começa ou para a medição de benchmark do jogo que está sendo medido.</summary>
/// <param name="Seconds">Zero: até parar pelo atalho (no máximo 30 min).</param>
public sealed record BenchRequest(int Seconds);
/// <summary>Resposta ao atalho: o que aconteceu, em palavras para a notificação.</summary>
public sealed record BenchReply(bool Started, bool Saved, string Text);
/// <summary>Uma medição de benchmark gravada. Números exatos, quadro a quadro, pelas regras de Lastro.Core.Frames.FrameMath.</summary>
/// <param name="Timeline">Até 600 pontos com o maior tempo de quadro de cada fatia, em ms.</param>
/// <param name="AvgW">CPU + GPU, média medida pelos contadores de energia.</param>
public sealed record BenchRow(long Id, long AppId, string Name, long FromUtcMs, long ToUtcMs, Lastro.Core.Frames.FrameSummary Frames,
    double? AvgW, double? CpuW, double? GpuW, double? GpuCMax, double? GpuPct, double? CpuPct, float[] Timeline, string? Note);
/// <param name="Delete">Apaga a medição. Sem volta.</param>
public sealed record BenchEditRequest(long Id, string? Note, bool Delete = false);
public sealed record FramesLiveRequest(bool Graph);

/// <summary>O que muda a coleta. Fica no banco e vale para o serviço. Fora dos limites, a mudança é recusada.</summary>
/// <param name="IdleMinutes">Sem mouse nem teclado por este tempo, ninguém está usando.</param>
/// <param name="RawDays">Detalhe de 2 s. Os minutos ficam para sempre.</param>
/// <param name="BackupDays">0 desliga a cópia automática.</param>
/// <param name="NetByApp">Nasce desligada: a pessoa liga.</param>
/// <param name="Destinations">Histórico de destinos por domínio. Nasce desligado; precisa da rede por aplicativo. DestDays é o prazo de guarda.</param>
public sealed record ServiceSettings(int IdleMinutes = 1, int RawDays = 7, int AppDays = 90, int BackupDays = 7, int BackupKeep = 4, bool GpuByApp = true, bool NetByApp = false, bool Destinations = false, int DestDays = 30)
{
    public bool Valid => IdleMinutes is >= 1 and <= 30 && RawDays is >= 3 and <= 60 && AppDays is >= 30 and <= 730 && BackupDays is >= 0 and <= 90 && BackupKeep is >= 1 and <= 30 && DestDays is >= 7 and <= 180;
}
/// <summary>Bytes de um aplicativo: TCP e UDP, sem cabeçalhos e sem o que não saiu do PC.</summary>
public sealed record NetAppRow(long Id, string Name, string Kind, long RxB, long TxB) { public long Total => RxB + TxB; }
/// <param name="CovMs">Tempo com a leitura por aplicativo de pé e sem perda.</param>
/// <param name="LostMs">Tempo em que o Windows avisou perda. Os bytes contados nele são um mínimo.</param>
/// <param name="CardRxB">Placas físicas enquanto a leitura por aplicativo estava ligada. Serve para comparar.</param>
/// <param name="UnRxB">Visto na camada dos programas, sem processo conhecido.</param>
/// <param name="VpnRxB">Transporte da VPN pela placa, já contado em quem usou a VPN.</param>
/// <param name="SinceUtcMs">Primeira leitura por aplicativo. Nulo se nunca houve.</param>
/// <param name="ResolutionS">Tamanho do trecho somado: 10, 60 ou 3600.</param>
/// <param name="Period">Total das placas no período, quando dá para somar pelo detalhe de 2 s. Nulo: vale o resumo.</param>
public sealed record NetAppsReply(NetAppRow[] Apps, long CovMs, long LostMs, long CardRxB, long CardTxB, long UnRxB, long UnTxB, long VpnRxB, long VpnTxB, long? SinceUtcMs, int ResolutionS, NetTotals? Period)
{
    public long AttributedRxB => Apps.Sum(a => a.RxB);
    public long AttributedTxB => Apps.Sum(a => a.TxB);
    public long Attributed => AttributedRxB + AttributedTxB;
    public long Unattributed => UnRxB + UnTxB;
}
public sealed record NetTotals(long RxB, long TxB, double RxMaxMbit, double TxMaxMbit, long RxMaxUtcMs, long TxMaxUtcMs, long CovMs);
public sealed record NetSeriesRequest(long AppId, long FromUtcMs, int StepS, int Count);
/// <summary>Mbit/s de um aplicativo na grade pedida. Nulo é ausência de leitura; zero é leitura sem tráfego dele.</summary>
/// <param name="ResolutionS">Menor trecho medido. A grade pode ser mais fina que ele.</param>
public sealed record NetSeriesReply(int ResolutionS, float?[] Rx, float?[] Tx);
public sealed record NetNowRow(long Id, double RxBps, double TxBps);
/// <param name="Ok">Falso: não há velocidade confiável, e <paramref name="Why"/> diz por quê.</param>
public sealed record NetNowReply(long UtcMs, bool Ok, string? Why, NetNowRow[] Rows, bool Vpn);
/// <param name="Count">Repetições juntadas nesta linha (mesmo evento a até 10 min um do outro). FirstUtcMs é a primeira.</param>
/// <summary>Programas que rodam a serviço de outro: contam para quem os abriu, e o nome deles não diz qual aplicativo é.</summary>
public static class SharedRuntimes
{
    public static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
        { "node.exe", "python.exe", "pythonw.exe", "java.exe", "javaw.exe", "bash.exe", "sh.exe", "git.exe", "rg.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "OpenConsole.exe", "msedgewebview2.exe", "crashpad_handler.exe", "uv.exe", "dotnet.exe" };
}

public sealed record EventRow(long Id, long UtcMs, string Kind, int Severity, string Title, string Detail, bool Imported, long? IncidentId, int Count = 1, long? FirstUtcMs = null);
public sealed record EventContextRequest(long UtcMs, string Kind);
/// <summary>Aviso automático do Lastro. Regra fixa sobre o que foi gravado; diz o que viu e onde olhar, não a causa.</summary>
/// <param name="Go">Tela onde olhar.</param>
/// <param name="Vote">1 útil, -1 não útil, nulo sem voto.</param>
public sealed record InsightRow(long Id, string Rule, long UtcMs, int Severity, string Title, string Text, string Go, int? Vote);
public sealed record InsightVote(long Id, int Vote);
/// <summary>Tráfego de um aplicativo para um domínio no período.</summary>
/// <param name="Kind">0 confirmado (o próprio programa pediu o nome), 1 inferido, 2 sem nome conhecido (Domain vazio).</param>
public sealed record DestRow(long AppId, string App, string Domain, int Kind, long RxB, long TxB);
/// <param name="On">Histórico de destinos ligado nas configurações.</param>
/// <param name="Why">Por que não está lendo, quando ligado e parado.</param>
/// <param name="Skipped">Aplicativos fora do histórico, com o nome.</param>
public sealed record DestReply(bool On, string? Why, DestRow[] Rows, AppName[] Skipped, long? SinceUtcMs);
public sealed record AppName(long Id, string Name);
public sealed record DestSkipRequest(long AppId, bool Skip);
/// <summary>O que estava acontecendo no instante de um evento. Só o que foi medido; o resto fica nulo.</summary>
/// <param name="Game">Partida em andamento, com o FPS quando medido.</param>
/// <param name="SameKind30d">Quantas vezes o mesmo tipo de evento apareceu nos 30 dias antes.</param>
/// <param name="Hint">O que costuma causar esse tipo de evento. Não é a causa deste caso.</param>
public sealed record EventContext(string? FgApp, GameRow? Game, double? GpuC, double? GpuW, double? CpuW, double? CpuPct, ChangeRow[] RecentChanges, int SameKind30d, string? Hint);
public sealed record ChangeRow(long UtcLo, long UtcHi, string Component, string? Old, string? New, bool Imported);
public sealed record IncidentRequest(long Id);
public sealed record IncidentRow(string Measure, string Unit, double? S30, double? M2, double? M10);
public sealed record IncidentReply(long Id, long UtcLo, long UtcHi, string Kind, string? Answer, bool HasContext, IncidentRow[] Rows, AppRow[] Apps);
public sealed record AnswerRequest(long Id, string Answer);
public sealed record AppPrivateRequest(long Id, bool EraseHistory);
public sealed record PauseRequest(int Minutes);
public sealed record SourceState(string Name, bool Ok, string Detail);
/// <param name="WrittenMbDay">E/S de escrita do processo estimada em MiB por dia, inclui pipes; não representa gravação física no disco.</param>
public sealed record StatusReply(SourceState[] Sources, long DbBytes, long? LastBackupUtcMs, string? BackupNote, double CpuPercent, double PrivateMib, double LateMsMax, double CommitMsMax, bool Paused, long? PausedUntilUtcMs, long? PendingIncident, double? WrittenMbDay = null);

public sealed record AgentState(long IdleMs, bool Locked, bool FullScreen, int Pid, long CreateTime);
/// <param name="Key">Chave de agrupamento. Vira hash no serviço e não é gravada.</param>
public sealed record ProcessLabel(int Pid, long CreateTime, string Key, string Image, string Name, string Kind);
public sealed record AgentIdentity(ProcessLabel[] Labels);

public enum GroundKind : byte { On, Off, Lost, Void, Future, Before }

/// <summary>Colunas alinhadas a uma grade de tempo civil. NaN é ausência.</summary>
public sealed class SeriesReply(long fromUtcMs, int stepS, int n)
{
    public const int Columns = 19;
    public readonly long FromUtcMs = fromUtcMs;
    public readonly int StepS = stepS, N = n;
    public readonly byte[] Ground = new byte[n], Use = new byte[n];
    public readonly float[][] C = [.. Enumerable.Range(0, Columns).Select(_ => { var a = new float[n]; Array.Fill(a, float.NaN); return a; })];
    /// <summary>A mesma curva sem os primeiros <paramref name="skip"/> pontos.</summary>
    public SeriesReply From(int skip)
    {
        var s = new SeriesReply(FromUtcMs + skip * (long)StepS * 1000, StepS, N - skip);
        Array.Copy(Ground, skip, s.Ground, 0, s.N); Array.Copy(Use, skip, s.Use, 0, s.N);
        for (var i = 0; i < C.Length; i++) Array.Copy(C[i], skip, s.C[i], 0, s.N);
        return s;
    }
    public float[] SumW => C[0];
    public float[] SumLo => C[1];
    public float[] SumHi => C[2];
    public float[] CpuW => C[3];
    public float[] GpuW => C[4];
    public float[] Rx => C[5];
    public float[] Tx => C[6];
    public float[] GpuC => C[7];
    public float[] NvmeC => C[8];
    public float[] CpuPct => C[9];
    public float[] GpuPct => C[10];
    public float[] RamGb => C[11];
    public float[] VramGb => C[12];
    public float[] FanPct => C[13];
    public float[] DiskReadMb => C[14];
    public float[] DiskWriteMb => C[15];
    /// <summary>Maior janela de 2 s dentro do passo.</summary>
    public float[] RxPeak => C[16];
    public float[] TxPeak => C[17];
    /// <summary>De 0 a 1, a parte do passo com leitura da placa de rede.</summary>
    public float[] NetPart => C[18];

    public byte[] ToBytes()
    {
        var b = new byte[16 + N * (2 + 4 * Columns)];
        BinaryPrimitives.WriteInt64LittleEndian(b, FromUtcMs);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), StepS);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), N);
        Ground.CopyTo(b, 16);
        Use.CopyTo(b, 16 + N);
        for (var c = 0; c < Columns; c++) MemoryMarshal.AsBytes<float>(C[c]).CopyTo(b.AsSpan(16 + N * (2 + 4 * c)));
        return b;
    }

    public static SeriesReply FromBytes(ReadOnlySpan<byte> b)
    {
        var n = b.Length < 16 ? -1 : BinaryPrimitives.ReadInt32LittleEndian(b[12..]);
        if (n < 0 || b.Length != 16 + (long)n * (2 + 4 * Columns)) throw new InvalidDataException("Série com tamanho errado.");
        var s = new SeriesReply(BinaryPrimitives.ReadInt64LittleEndian(b), BinaryPrimitives.ReadInt32LittleEndian(b[8..]), n);
        b.Slice(16, n).CopyTo(s.Ground);
        b.Slice(16 + n, n).CopyTo(s.Use);
        for (var c = 0; c < Columns; c++) b.Slice(16 + n * (2 + 4 * c), 4 * n).CopyTo(MemoryMarshal.AsBytes(s.C[c].AsSpan()));
        return s;
    }
}

public readonly record struct Frame(Op Op, uint Id, byte[] Body)
{
    public const ushort Version = 4;
    public const int MaxRequest = 64 * 1024, MaxReply = 16 * 1024 * 1024;

    public static byte[] Encode<T>(T v) => JsonSerializer.SerializeToUtf8Bytes(v);
    public T Read<T>() => JsonSerializer.Deserialize<T>(Body) ?? throw new InvalidDataException("Corpo vazio.");

    // u32 tamanho do corpo | u16 versão | u16 tipo | u32 id | corpo
    public static async Task WriteAsync(Stream s, Op op, uint id, byte[] body, CancellationToken ct)
    {
        var b = new byte[12 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(b, body.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), Version);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), (ushort)op);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), id);
        body.CopyTo(b, 12);
        await s.WriteAsync(b, ct);
    }

    public static async Task<Frame?> ReadAsync(Stream s, int max, CancellationToken ct)
    {
        var h = new byte[12];
        if (await s.ReadAtLeastAsync(h, 12, false, ct) < 12) return null;
        var len = BinaryPrimitives.ReadInt32LittleEndian(h);
        if (len < 0 || len > max) throw new InvalidDataException("Quadro grande demais.");
        if (BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(4)) != Version) throw new InvalidDataException("Versão do protocolo diferente. Atualize a interface.");
        var body = new byte[len];
        await s.ReadExactlyAsync(body, ct);
        return new((Op)BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(6)), BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(8)), body);
    }
}

public sealed class ServiceError(string m) : Exception(m);

/// <summary>Um pedido por vez. Reconecta sozinho.</summary>
public sealed class PipeClient(string pipe) : IDisposable
{
    public const string Installed = "Lastro", Development = "Lastro.dev";

    /// <summary>`--dev` fala com o gravador de desenvolvimento, que roda como a própria pessoa.</summary>
    public static PipeClient FromArgs(string[] args) => new(args.Contains("--dev") ? Development : Installed);

    // GENERIC_WRITE inclui FILE_CREATE_PIPE_INSTANCE. O cliente só precisa dos direitos individuais de I/O.
    internal static NamedPipeClientStream OpenLocal(string pipe) =>
        new(".", pipe, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private NamedPipeClientStream? _s;
    private uint _id;

    public async Task<Frame> AskAsync(Op op, byte[] body, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(15_000);
            if (_s is not { IsConnected: true })
            {
                _s?.Dispose();
                // Identification: o servidor sabe quem somos, mas não age em nosso nome
                _s = OpenLocal(pipe);
                await _s.ConnectAsync(1500, limit.Token);
                if (pipe == Installed && !ServerIsService(_s)) throw new IOException("Outro programa está usando o nome do Lastro.");
            }
            var id = ++_id;
            await Frame.WriteAsync(_s, op, id, body, limit.Token);
            var r = await Frame.ReadAsync(_s, Frame.MaxReply, limit.Token) ?? throw new IOException("O serviço fechou a conexão.");
            if (r.Id != id) throw new InvalidDataException("Resposta fora de ordem.");
            return r.Op == Op.Error ? throw new ServiceError(r.Read<string>()) : r;
        }
        catch (Exception e) when (e is not ServiceError)
        {
            _s?.Dispose();
            _s = null;
            throw;
        }
        finally { _gate.Release(); }
    }

    public async Task<T> AskAsync<T>(Op op, object? request = null, CancellationToken ct = default) =>
        (await AskAsync(op, request is null ? [] : JsonSerializer.SerializeToUtf8Bytes(request, request.GetType()), ct)).Read<T>();

    public async Task<SeriesReply> SeriesAsync(SeriesRequest r, CancellationToken ct = default) => SeriesReply.FromBytes((await AskAsync(Op.Series, Frame.Encode(r), ct)).Body);

    public void Dispose() { _s?.Dispose(); _gate.Dispose(); }

    private static bool ServerIsService(NamedPipeClientStream s)
    {
        if (!GetNamedPipeServerProcessId(s.SafePipeHandle.DangerousGetHandle(), out var pid)) return false;
        var scm = OpenSCManagerW(null, null, 1);
        if (scm == 0) return false;
        var svc = OpenServiceW(scm, "Lastro", 4);
        try
        {
            var st = new int[9];
            return svc != 0 && QueryServiceStatusEx(svc, 0, st, 36, out _) && st[7] == pid;
        }
        finally
        {
            if (svc != 0) CloseServiceHandle(svc);
            CloseServiceHandle(scm);
        }
    }

    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetNamedPipeServerProcessId(nint h, out int pid);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenSCManagerW(string? machine, string? db, uint access);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenServiceW(nint scm, string name, uint access);
    [DllImport("advapi32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceStatusEx(nint svc, int level, int[] buf, int len, out int needed);
    [DllImport("advapi32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseServiceHandle(nint h);
}
