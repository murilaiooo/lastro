using Lastro.Contracts;

namespace Lastro.App;

/// <summary>O período escolhido. <paramref name="Back"/> conta passos para trás: 0 é o atual.</summary>
internal sealed record Period(string Kind, int Back = 0, DateTime A = default, DateTime B = default)
{
    public static readonly string[] Names = ["Ao vivo", "Últimos 5 minutos", "Última hora", "Últimas 24 horas", "Hoje", "Ontem", "Últimos 7 dias", "Últimos 30 dias", "Esta semana", "Este mês", "Este ano", "Todo o histórico", "Personalizado…"];
    public const string Custom = "Personalizado";
    /// <summary>Trecho ampliado a partir do gráfico, com hora de início e de fim.</summary>
    public const string Stretch = "Trecho";
    public static Period Between(DateTime a, DateTime b) => new(Stretch, 0, a, b);
    /// <summary>Anda com o relógio: duração e passo, em segundos.</summary>
    private static (int Length, int Step)? Window(string kind) => kind switch { "Ao vivo" => (900, 2), "Últimos 5 minutos" => (300, 2), "Última hora" => (3600, 5), "Últimas 24 horas" => (86_400, 120), _ => null };
    public bool Rolling => Window(Kind) is not null;
    public bool Short => Rolling || Kind == Stretch;
    /// <param name="a">Primeiro dia.</param>
    /// <param name="b">Último dia, incluído.</param>
    public static Period Days(DateTime a, DateTime b) => new(Custom, 0, a.Date, b.Date);
    public static Period Of(string name) => name == "Ontem" ? new("Hoje", 1) : new(name);

    /// <returns>Início e fim inteiros, sem cortar no agora.</returns>
    public (DateTime From, DateTime To) Range(DateTime now, DateTime first)
    {
        var d = now.Date;
        switch (Kind)
        {
            case var k when Window(k) is var (length, step):
            {
                // O fim cai sempre na mesma grade: os pontos andam, mas não mudam de valor. Acima de 2 s, o último ainda está se formando
                var tick = step * TimeSpan.TicksPerSecond;
                var end = new DateTime(now.Ticks / tick * tick + (step > 2 ? tick : 0)).AddSeconds(-(double)length * Back);
                return (end.AddSeconds(-length), end);
            }
            case Stretch: return (A - (B - A) * Back, B - (B - A) * Back);
            case "Últimos 7 dias": return (d.AddDays(-6 - 7 * Back), d.AddDays(1 - 7 * Back));
            case "Últimos 30 dias": return (d.AddDays(-29 - 30 * Back), d.AddDays(1 - 30 * Back));
            case "Esta semana": { var m = d.AddDays(-(((int)d.DayOfWeek + 6) % 7) - 7 * Back); return (m, m.AddDays(7)); }
            case "Este mês": { var m = new DateTime(d.Year, d.Month, 1).AddMonths(-Back); return (m, m.AddMonths(1)); }
            case "Este ano": { var y = new DateTime(d.Year - Back, 1, 1); return (y, y.AddYears(1)); }
            case Custom: { var n = (B - A).Days + 1; return (A.AddDays(-n * Back), B.AddDays(1 - n * Back)); }
            case "Todo o histórico": return (first.Date, d.AddDays(1));
            default: return (d.AddDays(-Back), d.AddDays(1 - Back));
        }
    }

    public string Label(DateTime now, DateTime first)
    {
        var (a, b) = Range(now, first);
        return (Kind, Back) switch
        {
            (Custom, _) => a == b.AddDays(-1) ? a.ToString(Time.F("d MMM yyyy"), Time.Pt) : $"{a.ToString(a.Year == b.AddDays(-1).Year ? Time.F("d MMM") : Time.F("d MMM yyyy"), Time.Pt)} a {b.AddDays(-1).ToString(Time.F("d MMM yyyy"), Time.Pt)}",
            (Stretch, _) => a.Date == b.Date || b == a.Date.AddDays(1) ? $"{(a.Date == now.Date ? "" : a.ToString(Time.F("d MMM, "), Time.Pt))}{Hour(a, b)} a {Hour(b, a)}" : $"{a.ToString(Time.F("d MMM, HH:mm"), Time.Pt)} a {b.ToString(Time.F("d MMM, HH:mm"), Time.Pt)}",
            (_, 0) => Kind,
            ("Hoje", 1) => "Ontem",
            ("Hoje", _) => a.ToString(Time.F("ddd, d MMM"), Time.Pt),
            _ when Rolling => a.Date == now.Date ? $"{a:HH:mm} a {b:HH:mm}" : $"{a.ToString(Time.F("d MMM, HH:mm"), Time.Pt)} a {b.ToString(a.Date == b.Date ? "HH:mm" : Time.F("d MMM, HH:mm"), Time.Pt)}",
            ("Este mês", _) => a.ToString("MMMM yyyy", Time.Pt),
            ("Este ano", _) => a.ToString("yyyy"),
            _ => $"{a.ToString(Time.F("d MMM"), Time.Pt)} a {b.AddDays(-1).ToString(Time.F("d MMM"), Time.Pt)}",
        };
    }

    private static string Hour(DateTime x, DateTime other) => x.ToString((other - x).Duration().TotalMinutes < 10 ? "HH:mm:ss" : "HH:mm");

    public string BeforeName => Kind switch { "Hoje" => Back == 0 ? "Ontem" : "Dia anterior", "Esta semana" => "Semana anterior", "Este mês" => "Mês anterior", "Este ano" => "Ano anterior", _ => "Período anterior" };

    public static int Step(double seconds) => new[] { 2, 5, 10, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14_400, 21_600, 43_200, 86_400 }.First(s => seconds / s <= 760 || s == 86_400);
}

/// <summary>O que cada tela mostra. O resto não é pedido.</summary>
[Flags] internal enum Need { None = 0, Apps = 1, Events = 2, Changes = 4, Before = 8, All = 15, Net = 16 }

/// <summary>Tudo o que uma tela precisa, lido de uma vez. Com trecho selecionado, os totais são do trecho e a curva é do período.</summary>
internal sealed class View
{
    public required long From, To;
    public required Period Period;
    public required string Name;
    public (long From, long To)? Sel;
    public required SeriesReply S;
    public SeriesReply? Before;
    public SummaryReply? BeforeSum;
    public required SummaryReply Sum;
    public required AppRow[] Apps;
    public required EventRow[] Events;
    public required ChangeRow[] Changes;
    public required StatusReply Status;
    public NetAppsReply? Net;
    /// <summary>Instante em que a tela foi pausada.</summary>
    public long? Held;
    /// <summary>Ampliado a partir de um período maior.</summary>
    public bool Zoomed;
    public long Collecting;
    public Need Has;

    /// <summary>Tempo desligado no começo do dia que o gráfico não desenha. A frase das lacunas conta.</summary>
    public long LeadMs;
    /// <summary>Tira do gráfico o começo do dia em que nada estava ligado, nem no período comparado.</summary>
    public void Trim()
    {
        if (Period.Kind != "Hoje") return;
        static bool Off(byte g) => (GroundKind)g == GroundKind.Off;
        int n = 0, each = Math.Max(1, 600 / S.StepS);
        while (n < S.N && Off(S.Ground[n]) && (Before is null || n >= Before.N || (GroundKind)Before.Ground[n] is GroundKind.Off or GroundKind.Before)) n++;
        n = n / each * each; // começa em dezena de minuto
        if (n == 0 || n * 10 < S.N || S.N - n < each) return;
        (LeadMs, From) = (n * S.StepS * 1000L, From + n * S.StepS * 1000L);
        S = S.From(n); Before = Before is { } b && b.N > n ? b.From(n) : Before;
    }

    public bool Empty => Sum.OnMs == 0;
    public double Kwh => Sum.CpuKwh + Sum.GpuKwh;
    public bool HasBefore => Before is not null && BeforeSum is { OnMs: > 0 };
    public string Clock(long utc) => Time.Local(utc).ToString(To - From <= 3_600_000 ? "HH:mm:ss" : To - From <= 2 * 86_400_000L ? "HH:mm" : Time.F("d MMM, HH:mm"), Time.Pt);
    public string Until => Sel is not null ? "no trecho" : Period is { Kind: "Hoje", Back: 0 } ? "até agora" : "no período";
    /// <summary>Comparação pedida sem nada para comparar.</summary>
    public string NoBefore => Before is not null && !HasBefore ? $" · {Period.BeforeName} não tem medidas para comparar" : "";
    /// <summary>Primeira leitura dentro do período, quando ele começa antes do Lastro.</summary>
    public string Since => Sel is null && Array.LastIndexOf(S.Ground, (byte)GroundKind.Before) is >= 0 and var i && i + 1 < S.N ? $"gravado desde {Clock(From + (i + 1L) * S.StepS * 1000)} · " : "";

    /// <param name="noReading">Tempo sem leitura do que a tela mostra. Nulo: o da energia.</param>
    public string Gaps(long? noReading = null)
    {
        long Len(GroundKind k) => S.Ground.Count(g => g == (byte)k) * S.StepS * 1000L;
        var parts = new List<string>();
        if ((noReading ?? Sum.NoReadingMs) is >= 60_000 and var none) parts.Add("sem leitura por " + Time.Ms(none));
        if (Sel is null && LeadMs + Len(GroundKind.Off) + Len(GroundKind.Lost) is >= 60_000 and var off) parts.Add("desligado ou suspenso por " + Time.Ms(off));
        if (Sel is null && Len(GroundKind.Before) >= 60_000) parts.Add("o começo é anterior ao Lastro");
        return parts.Count == 0 ? Empty ? "O Lastro não gravou nada neste período" : "Sem lacunas" : char.ToUpper(parts[0][0]) + string.Join(" · ", parts)[1..];
    }

    public static string Money(double v) => v is > 0 and < .005 ? $"< {UserPrefs.Now.Currency} {Time.N(.01, 2)}" : $"{UserPrefs.Now.Currency} {Time.N(v, 2)}";
    public static string Cost(double kwh) => Money(kwh * UserPrefs.Now.Tariff);

    /// <summary>E6 simplificado: CPU e GPU medidas, mais o resto informado pela pessoa, dividido pela eficiência da fonte. Nulo sem esse número.</summary>
    public double? WholePc => UserPrefs.Now is { RestW: > 0 } p && !Empty ? (Kwh + p.RestW * Sum.OnMs / 3.6e9) / p.Efficiency : null;

    /// <summary>Quanto o mês atual daria no ritmo dos dias já gravados. Só com 3 dias ou mais.</summary>
    public double? MonthPace(double kwh)
    {
        if (Period is not { Kind: "Este mês", Back: 0 } || Sel is not null) return null;
        var a = Math.Max(From, Collecting);
        var days = (Math.Min(To, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) - a) / 86_400_000.0;
        var month = Time.Local(From);
        return days >= 3 ? kwh / days * DateTime.DaysInMonth(month.Year, month.Month) : null;
    }
    public static string Speed(double? v) => Time.N(v, v >= 100 ? 0 : 1);
}
