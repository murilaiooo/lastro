using System.Text;
using Lastro.Core.Thermal;

namespace Lastro.Core.Tests;

/// <summary>Curvas, comando, proteção e calibração, sempre com a placa simulada. Valores esperados feitos à mão.</summary>
public sealed class ThermalTests
{
    private const string Cpu = "sim:/amdcpu/0/temperature/2", Gpu = "sim:/gpu/0/temperature/0", CpuFan = "sim:/lpc/it8689e/control/0", Front = "sim:/lpc/it8689e/control/1", Rear = "sim:/lpc/it8689e/control/2", Blind = "sim:/lpc/it8689e/control/3";
    private static readonly Hold Off = new(0, 0, 0, 0);

    /// <summary>Motor e placa andando juntos, de segundo em segundo.</summary>
    private sealed class Rig
    {
        public readonly FakeBoard Board = new() { CadenceMs = 1000 }; public readonly ControlEngine Engine; public long Now = 1000; public readonly List<ControlEvent> Events = []; private long _seq; public Inventory Inv; public bool Blackout; public readonly HashSet<string> Mute = [];
        public Rig() { Board.Load = _ => (.1, .05); Engine = new(Board); Inv = Board.Discover() with { Epoch = 1 }; Engine.SetInventory(Inv, Now, _ => null); }
        public void Run(int seconds, Action? each = null)
        {
            for (var i = 0; i < seconds; i++)
            {
                Now += 1000; each?.Invoke();
                var (s, c) = Board.Read(Now);
                if (Mute.Count > 0) s = [.. s.Select(x => Mute.Contains(x.Key) ? x with { Value = null, Why = Quality.Timeout } : x)]; if (Blackout) s = [.. s.Select(x => x with { Value = null, Why = Quality.Timeout })];
                Engine.Tick(new(++_seq, Inv.Epoch, Now, s.ToDictionary(x => x.Key), c.ToDictionary(x => x.Key)), Now, _ => Value.None("sem arquivo"));
                Events.AddRange(Engine.TakeEvents());
            }
        }
        public ChannelState State(string c) => Engine.Channels.First(x => x.D.Key == c).State;
        public ThermalProfile Flat(string control, double y, Func<Channel, Channel>? more = null) { var ch = new Channel(control, ChannelMode.Curve, "c", UpPerS: 0, DownPerS: 0); return new("p", "Teste", [new GraphCurve("c", "Curva", Cpu, [new(0, y), new(120, y)])], [more?.Invoke(ch) ?? ch]); }
    }
    private static Value Run1(CurveRunner r, long now, double? t) => r.Run(now, _ => t is { } x ? new(x) : Value.None("mudo"), _ => Value.None("sem arquivo"), (_, v) => v)["c"];

    // Curvas ------------------------------------------------------------------------------------
    [Theory]
    [InlineData(20, 30)] [InlineData(40, 30)] [InlineData(60, 65)] [InlineData(80, 100)] [InlineData(95, 100)]
    public void Linear_prende_nas_pontas(double t, double y) => Assert.Equal(y, CurveMath.Linear(new("a", "a", "x", 40, 30, 80, 100), t), 9);

    [Theory]
    [InlineData(10, 25)] [InlineData(42.5, 30)] [InlineData(50, 35)] [InlineData(57.5, 47.5)] [InlineData(99, 100)]
    public void Grafico_interpola_entre_pontos(double t, double y) => Assert.Equal(y, CurveMath.Graph([new(35, 25), new(50, 35), new(65, 60), new(80, 100)], t), 9);

    [Fact]
    public void Versao_silenciosa_desce_o_meio_e_nunca_mexe_no_topo()
    {
        // A curva do processador que o dono usa
        CurvePoint[] cpu = [new(20, 22), new(50, 22), new(55, 30), new(60, 40), new(65, 51), new(72.4, 62.3), new(78.5, 78.3), new(84.8, 94.8), new(85, 100)];
        CurvePoint[] gpu = [new(40, 0), new(49.4, 0), new(50, 30), new(55, 45), new(60, 55), new(65, 65), new(66.8, 100)];
        CurvePoint[] odd = [new(30, 50), new(50, 40), new(80, 100)];
        var p = new ThermalProfile("a", "Base", [new GraphCurve("c", "CPU", "s", cpu), new GraphCurve("g", "GPU", "s", gpu), new GraphCurve("o", "Desce", "s", odd), new LinearCurve("l", "Reta", "s", 40, 30, 80, 100)],
            [new("x", ChannelMode.Curve, "c")]);
        var quiet = Quieter.Of(p, Quieter.Silent, "b", "Silencioso"); var mid = Quieter.Of(p, Quieter.Balanced, "d", "Equilibrado");
        CurvePoint[] Of(ThermalProfile x, int i) => ((GraphCurve)x.Nodes[i]).Points;

        // 60 °C: 25 graus abaixo do topo, metade da subida de 22 a 40. 65 °C: 20 abaixo, contas à mão: 12/17 do caminho
        Assert.Equal(31, Of(quiet, 0)[3].Y);
        Assert.Equal(Math.Round(22 + 29 * (1 - 0.5 * 12 / 17), 1), Of(quiet, 0)[4].Y);
        Assert.Equal(35.5, Of(mid, 0)[3].Y);
        Assert.Equal(cpu[^3..], Of(quiet, 0)[^3..]);
        Assert.Equal(gpu[..3], Of(quiet, 1)[..3]); // parada até 49,4 °C e 30 % aos 50 °C continuam
        Assert.Equal(odd, Of(quiet, 2));
        Assert.Equal(new(80, 100), Of(quiet, 3)[^1]); Assert.Equal(new(72, 86), Of(quiet, 3)[^2]);
        foreach (var x in new[] { quiet, mid })
            for (var n = 0; n < 4; n++)
                if (n != 2) { var c = Of(x, n); for (var i = 1; i < c.Length; i++) Assert.True(c[i].Y >= c[i - 1].Y && c[i].C > c[i - 1].C); }
        for (var i = 0; i < cpu.Length; i++) Assert.True(Of(quiet, 0)[i].Y <= Of(mid, 0)[i].Y && Of(mid, 0)[i].Y <= cpu[i].Y);
        Assert.Equal((p.Channels, "Silencioso"), (quiet.Channels, quiet.Name));
    }

    [Fact]
    public void Contas_entre_fontes()
    {
        double[] v = [70, 50, 5];
        Assert.Equal((70, 5, 125, 15), (CurveMath.Mix(MixOp.Max, v), CurveMath.Mix(MixOp.Min, v), CurveMath.Mix(MixOp.Sum, v), CurveMath.Mix(MixOp.Subtract, v)));
        Assert.Equal(125 / 3.0, CurveMath.Mix(MixOp.Average, v), 9);
    }

    [Fact]
    public void Histerese_so_anda_depois_dos_graus_e_do_tempo()
    {
        var r = new CurveRunner(new("p", "p", [new LinearCurve("c", "c", "x", 0, 0, 100, 100, new Hold(3, 5, 2, 4, false))], []));
        Assert.Equal(50, Run1(r, 0, 50).V);
        Assert.Equal(50, Run1(r, 1000, 52.9).V);   // faltou grau
        Assert.Equal(50, Run1(r, 2000, 54).V);     // começou a contar
        Assert.Equal(50, Run1(r, 3000, 54).V);
        Assert.Equal(54, Run1(r, 4000, 54).V);     // 2 s seguidos
        Assert.Equal(54, Run1(r, 5000, 49.1).V);   // 4,9 a menos: não desce
        Assert.Equal(54, Run1(r, 6000, 48).V);
        Assert.Equal(54, Run1(r, 9000, 48).V);
        Assert.Equal(48, Run1(r, 10_000, 48).V);   // 4 s seguidos
    }

    [Fact]
    public void Gatilho_mantem_o_estado_e_comeca_pelo_lado_seguro()
    {
        var p = new ThermalProfile("p", "p", [new TriggerCurve("c", "c", "x", 45, 65, 30, 70)], []);
        Assert.Equal(70, Run1(new(p), 0, 55).V);
        var r = new CurveRunner(p);
        Assert.Equal([30, 30, 70, 70, 30], new double[] { 40, 64, 65, 46, 45 }.Select((t, i) => Run1(r, i * 1000, t).V!.Value));
    }

    [Fact]
    public void Gatilho_so_troca_depois_do_tempo_de_resposta()
    {
        var r = new CurveRunner(new("p", "p", [new TriggerCurve("c", "c", "x", 45, 65, 30, 70, 3)], []));
        // 66 °C desde 1 s: troca só em 4 s. Um vale de um ponto recomeça a conta
        (int At, double C, double Y)[] steps = [(0, 40, 30), (1, 66, 30), (3, 66, 30), (4, 66, 70), (5, 44, 70), (7, 50, 70), (8, 44, 70), (10, 44, 70), (11, 44, 30)];
        foreach (var (at, c, y) in steps) Assert.Equal(y, Run1(r, at * 1000, c).V);
    }

    [Fact]
    public void Automatica_sobe_por_passos_e_vai_ao_maximo_muito_acima()
    {
        var r = new CurveRunner(new("p", "p", [new AutoCurve("c", "c", "x", 50, 70, 30, 100, 4, 2, 4)], []));
        Assert.Equal(65, Run1(r, 0, 60).V); // meio da faixa
        Assert.Equal(65, Run1(r, 3000, 71).V);
        Assert.Equal(69, Run1(r, 4000, 71).V);
        Assert.Equal(100, Run1(r, 8000, 78).V);
        Assert.Equal(98, Run1(r, 16_000, 60).V);
    }

    [Fact]
    public void Media_pesa_pelo_tempo_e_exige_cobertura()
    {
        var r = new CurveRunner(new("p", "p", [new AverageSensor("c", "c", "x", 10, .5)], []));
        Assert.Null(Run1(r, 0, 40).V);
        Assert.Null(Run1(r, 2000, 40).V);
        Assert.Equal(40, Run1(r, 5000, 40).V);      // 5 s de 10
        Assert.Equal(48, Run1(r, 10_000, 48 + 8).V!.Value, 9); // 5 s a 40 e 5 s a 56
    }

    [Fact]
    public void Sensor_mudo_nao_vira_numero()
    {
        var all = new CurveRunner(new("p", "p", [new MixSensor("c", "c", ["a", "b"], MixOp.Max)], []));
        var some = new CurveRunner(new("p", "p", [new MixSensor("c", "c", ["a", "b"], MixOp.Max, true)], []));
        Value S(string k) => k == "a" ? new(50) : Value.None("mudo");
        Assert.Null(all.Run(0, S, _ => default, (_, v) => v)["c"].V);
        Assert.Equal(50, some.Run(0, S, _ => default, (_, v) => v)["c"].V);
    }

    [Fact]
    public void Circulo_entre_curvas_e_achado()
    {
        var p = new ThermalProfile("p", "p", [new MixCurve("a", "a", ["b"], MixOp.Max), new MixCurve("b", "b", ["a"], MixOp.Max)], []);
        Assert.Null(p.Order());
        Assert.Contains(p.Check(new FakeBoard().Discover(), new HashSet<string>()), i => i.Fatal && i.Text.Contains("círculo"));
        // Controle que copia quem o copia também é círculo
        var q = new ThermalProfile("p", "p", [new SyncCurve("a", "a", Front), new SyncCurve("b", "b", Rear)], [new(Front, ChannelMode.Curve, "b"), new(Rear, ChannelMode.Curve, "a")]);
        Assert.Null(q.Order());
    }

    [Fact]
    public void Perfil_vai_e_volta_em_texto_e_recusa_o_que_nao_conhece()
    {
        var p = new ThermalProfile("p", "Todos", [new MixSensor("1", "a", [Cpu], MixOp.Subtract), new AverageSensor("2", "b", Cpu, 30), new OffsetSensor("3", "c", Cpu, -4), new FileSensor("4", "d", "a.sensor"), new LinearCurve("5", "e", "1", 1, 2, 3, 4, new()), new GraphCurve("6", "f", "2", [new(1, 2), new(3, 4)]),
            new MixCurve("7", "g", ["5"], MixOp.Min), new TriggerCurve("8", "h", Cpu, 1, 2, 3, 4), new FlatCurve("9", "i", 5), new SyncCurve("10", "j", Front, 3, true), new AutoCurve("11", "k", Cpu, 1, 2, 3, 4)], [new(Front, ChannelMode.Curve, "5", Avoid: [new(40, 45)], Guard: [Cpu])]);
        Assert.Equal(p.ToJson(), ThermalProfile.FromJson(p.ToJson()).ToJson());
        Assert.Throws<InvalidDataException>(() => ThermalProfile.FromJson(p.ToJson().Replace("\"Format\":1", "\"Format\":1,\"Virus\":2")));
        Assert.Throws<InvalidDataException>(() => ThermalProfile.FromJson(p.ToJson().Replace("\"fixa\"", "\"outra\"")));
        Assert.Throws<InvalidDataException>(() => ThermalProfile.FromJson("{}"));
    }

    [Theory]
    [InlineData("a.sensor", true)] [InlineData("..\\a.sensor", false)] [InlineData("c:\\a.sensor", false)] [InlineData("a..sensor", false)] [InlineData("a.sensor:b.sensor", false)] [InlineData("a.txt", false)] [InlineData("\\\\pc\\a.sensor", false)]
    public void Arquivo_sensor_so_com_nome_simples(string f, bool ok) => Assert.Equal(ok, ThermalProfile.SafeFile(f));

    // Do valor ao comando ---------------------------------------------------------------------------
    private static ControlDescriptor D(bool zero = true, bool critical = false, double min = 0) => new("x", "", "", "x", null, min, 100, zero, critical, null, "");

    [Fact]
    public void Rampa_respeita_os_pontos_por_segundo()
    {
        var s = new OutputShaper(); var c = new Channel("x", ChannelMode.Curve, UpPerS: 8, DownPerS: 4); s.StartFrom(40, 0);
        Assert.Equal(48, s.Next(c, D(), 90, null, 1000, false));
        Assert.Equal(56, s.Next(c, D(), 90, null, 2000, false));
        Assert.Equal(52, s.Next(c, D(), 30, null, 3000, false));
        Assert.Equal(100, s.Next(c, D(), 30, null, 4000, true)); // emergência não espera rampa
    }

    [Fact]
    public void Parar_e_voltar_com_empurrao()
    {
        var s = new OutputShaper(); var c = new Channel("x", ChannelMode.Curve, MinPct: 0, AllowZero: true, StopPct: 20, StartPct: 45, KickMs: 1500, UpPerS: 0, DownPerS: 0); s.StartFrom(30, 0);
        Assert.Equal(0, s.Next(c, D(), 15, null, 1000, false));
        Assert.Equal(45, s.Next(c, D(), 25, null, 2000, false)); // saiu do zero: empurrão
        Assert.Equal(45, s.Next(c, D(), 25, null, 3000, false));
        Assert.Equal(25, s.Next(c, D(), 25, null, 4000, false));
        // Quem não pode parar fica no piso, mesmo com o perfil pedindo
        Assert.Equal(20, new OutputShaper().Next(c with { MinPct = 0 }, D(true, true, 20), 0, null, 0, false));
    }

    [Fact]
    public void Faixa_evitada_e_pulada_tambem_no_meio_da_rampa()
    {
        var s = new OutputShaper(); var c = new Channel("x", ChannelMode.Curve, UpPerS: 5, DownPerS: 5, Avoid: [new(40, 50)]); s.StartFrom(38, 0);
        var seen = new List<double>();
        for (var i = 1; i < 30; i++) seen.Add(s.Next(c, D(), i < 15 ? 70 : 25, null, i * 1000, false)!.Value);
        Assert.DoesNotContain(seen, v => v is > 40 and < 50);
        Assert.Equal(70, seen[13]); Assert.Equal(OutputShaper.UnknownFloor, seen[^1]); // pediu 25, e sem calibração 30 é o piso
    }

    [Fact]
    public void Curva_em_rpm_usa_a_calibracao_e_sem_ela_nao_decide()
    {
        var cal = new CalibrationResult("x", "", [new(20, 400), new(50, 1000), new(100, 2000)], null, null, 2000, 0, 0); var c = new Channel("x", ChannelMode.Curve, Rpm: true, UpPerS: 0);
        Assert.Equal(35, new OutputShaper().Next(c, D(), 700, cal, 0, false));
        Assert.Equal(100, new OutputShaper().Next(c, D(), 9000, cal, 0, false));
        Assert.Null(new OutputShaper().Next(c, D(), 700, null, 0, false));
    }

    [Fact]
    public void Comando_nunca_sai_do_que_a_peca_aceita()
    {
        var r = new Random(7); var s = new OutputShaper();
        for (var i = 0; i < 20_000; i++)
        {
            var d = D(r.Next(2) == 0, r.Next(2) == 0, r.Next(0, 40)); double a = r.Next(0, 100), b = r.Next(0, 100);
            var c = new Channel("x", ChannelMode.Curve, OffsetPct: r.Next(-100, 100), MinPct: Math.Min(a, b), MaxPct: Math.Max(a, b), AllowZero: r.Next(2) == 0, StopPct: r.Next(0, 50), StartPct: r.Next(0, 100), UpPerS: r.Next(0, 20), DownPerS: r.Next(0, 20), Avoid: [new(40, 50)]);
            var v = s.Next(c, d, r.Next(-500, 900), null, i * 700, r.Next(20) == 0)!.Value;
            Assert.True(v >= d.MinPct && v <= 100 || v == 0 && d is { CanZero: true, Critical: false } && c.AllowZero, $"{v} {d} {c}");
        }
    }

    // Motor -------------------------------------------------------------------------------------------
    [Fact]
    public void Sem_perfil_nada_e_escrito()
    {
        var r = new Rig(); r.Run(120);
        Assert.Equal((0, 0), (r.Board.Writes, r.Board.Releases));
        Assert.All(r.Engine.Channels, c => Assert.Equal(ChannelState.Firmware, c.State));
    }

    [Fact]
    public void Assume_so_depois_de_tres_leituras_boas_e_renova()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now);
        r.Run(2); Assert.Equal((ChannelState.Armed, 0), (r.State(Front), r.Board.Writes));
        r.Run(1); Assert.Equal(ChannelState.Curve, r.State(Front)); Assert.Equal(60, r.Board.Asked(Front));
        r.Run(60); Assert.Equal(60, r.Board.Asked(Front)); // renovado: não venceu
        Assert.Null(r.Board.Asked(Rear));
        r.Engine.Release(null, r.Now); Assert.Null(r.Board.Asked(Front)); Assert.Equal(ChannelState.Firmware, r.State(Front));
    }

    [Fact]
    public void Emprestimo_vence_sozinho_se_o_motor_morrer()
    {
        var r = new Rig(); r.Engine.Manual(Front, 60, r.Now); r.Run(5); Assert.Equal(60, r.Board.Asked(Front));
        r.Board.Read(r.Now + 4000); Assert.Equal(60, r.Board.Asked(Front));
        r.Board.Read(r.Now + 7000); Assert.Null(r.Board.Asked(Front));
    }

    [Fact]
    public void Emergencia_vai_a_cem_e_volta_com_folga()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 40, c => c with { EmergencyC = 80, DownPerS = 10 }), r.Now); r.Run(5); Assert.Equal(40, r.Board.Asked(Front));
        r.Board.ForceCpu = 81; r.Run(1); Assert.Equal(100, r.Board.Asked(Front));
        r.Board.ForceCpu = 77; r.Run(30); Assert.Equal(100, r.Board.Asked(Front)); // dentro da folga de 5 °C
        r.Board.ForceCpu = 70; r.Run(9); Assert.Equal(100, r.Board.Asked(Front));
        r.Run(3); Assert.InRange(r.Board.Asked(Front)!.Value, 40, 99);
        r.Run(10); Assert.Equal(40, r.Board.Asked(Front));
        Assert.Equal(2, r.Events.Count(e => e.Kind == "emergencia"));
    }

    [Fact]
    public void Velocidade_fixa_tambem_tem_emergencia_e_exige_leitura()
    {
        var r = new Rig(); r.Engine.Manual(Front, 30, r.Now); r.Run(5); Assert.Equal(30, r.Board.Asked(Front));
        r.Board.ForceCpu = 95; r.Run(1); Assert.Equal(100, r.Board.Asked(Front));
        r.Board.ForceCpu = 50; r.Run(30); Assert.Equal(30, r.Board.Asked(Front)!.Value, 0);
        r.Blackout = true; r.Run(5); Assert.NotNull(r.Board.Asked(Front)); r.Run(4); Assert.Null(r.Board.Asked(Front));
        Assert.Equal(ChannelState.Fault, r.State(Front));
    }

    [Fact]
    public void Leitura_que_some_segura_um_pouco_e_depois_devolve()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Run(5);
        r.Blackout = true; r.Run(6); Assert.Equal(60, r.Board.Asked(Front));
        r.Run(3); Assert.Null(r.Board.Asked(Front)); Assert.Equal(ChannelState.Fault, r.State(Front));
        r.Blackout = false; r.Run(30); Assert.Null(r.Board.Asked(Front)); // não volta sozinho
        Assert.Contains(r.Events, e => e is { Kind: "sensor", Severity: 2 });
    }

    [Fact]
    public void Sensor_secundario_mudo_nao_derruba_mas_a_peca_resfriada_precisa_de_um_vivo()
    {
        const string Ccd = "sim:/amdcpu/0/temperature/3", Hot = "sim:/gpu/0/temperature/2";
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Run(5);
        r.Mute.UnionWith([Ccd, Hot, Gpu]); r.Run(20); Assert.Equal(60, r.Board.Asked(Front)); // a curva só olha o processador
        r.Board.ForceCpu = 93; r.Run(1); Assert.Equal(100, r.Board.Asked(Front));
        r.Board.ForceCpu = null; r.Run(40); r.Mute.Add(Cpu); r.Run(12); Assert.Null(r.Board.Asked(Front));
        // Proteção escolhida pela pessoa é obrigatória
        r = new(); r.Engine.Activate(r.Flat(Front, 60, c => c with { Guard = [Hot] }), r.Now); r.Run(5);
        r.Mute.Add(Hot); r.Run(12); Assert.Null(r.Board.Asked(Front));
    }

    [Fact]
    public void Piso_vem_da_calibracao_ou_de_um_valor_seguro()
    {
        var cal = new CalibrationResult("x", "", [new(26, 500), new(100, 1500)], 26, 30, 1500, 0, 0, 2);
        double At(ControlDescriptor d, CalibrationResult? c, bool zero = false) => new OutputShaper().Next(new("x", ChannelMode.Curve, MinPct: 0, AllowZero: zero), d, 10, c, 0, false)!.Value;
        Assert.Equal((30, 26, 20), (At(D(), null), At(D(), cal), At(D(false, true, 20), null)));
    }

    [Fact]
    public void Perfil_volta_sozinho_com_pausa_crescente_e_desiste()
    {
        var k = new ProfileKeeper(); var p = new ThermalProfile("p", "P", [], []);
        Assert.False(k.Due(0, true, true));
        k.Want(p, 3); var at = new List<long>();
        for (long t = 0; t < 7_200_000 && !k.GaveUp; t += 1000) if (k.Due(t, true, true)) at.Add(t);
        Assert.Equal(ProfileKeeper.MaxTries, at.Count); Assert.Equal(15_000, at[0]); Assert.True(at[1] - at[0] >= 30_000); Assert.True(at[^1] - at[^2] >= 300_000);
        k.Want(p, 3, true); Assert.True(k.Due(8_000_000, true, true));           // depois de reiniciar é na hora
        Assert.False(k.Due(8_001_000, false, true)); Assert.False(k.Due(8_002_000, true, false));
        k.Forget(); Assert.False(k.Due(9_000_000, true, true));
    }

    [Fact]
    public void Leitura_congelada_conta_como_velha()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Run(5);
        r.Board.FreezeReadings = true; r.Run(15); Assert.Null(r.Board.Asked(Front)); Assert.Equal(ChannelState.Fault, r.State(Front));
    }

    [Fact]
    public void Ventoinha_parada_vai_a_cem_e_avisa_uma_vez()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Run(10);
        r.Board.Stalled.Add(Front); r.Run(30); Assert.Equal(100, r.Board.Asked(Front));
        Assert.Single(r.Events, e => e is { Kind: "parada", Severity: 2 });
        r.Board.Stalled.Clear(); r.Run(20); Assert.Equal(60, r.Board.Asked(Front));
    }

    [Fact]
    public void Outro_programa_no_comando_faz_o_lastro_sair()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Run(5);
        r.Board.Taken.Add(Front); r.Run(1); Assert.Equal(ChannelState.Fault, r.State(Front)); Assert.Null(r.Board.Asked(Front));
        var w = r.Board.Writes; r.Run(60); Assert.Equal(w, r.Board.Writes);
    }

    [Fact]
    public void Disputa_com_devolucao_recusada_nao_dispara_comandos_novos()
    {
        var r = new Rig();
        r.Engine.Manual(Front, 45, r.Now);
        r.Run(3);
        r.Board.FailRelease = true;
        r.Board.Taken.Add(Front);
        var writes = r.Board.Writes;
        r.Run(12);
        Assert.Equal(writes, r.Board.Writes);
        Assert.Equal(ChannelState.Fault, r.State(Front));
        Assert.Contains(r.Events, e => e.Kind == "disputa" && e.Text.Contains("sem confirmação"));
    }

    [Fact]
    public void Sensor_virtual_nao_oculta_o_cpu_quente_numa_curva_fixa()
    {
        var r = new Rig();
        r.Engine.Activate(new("p", "Fixa", [new FlatCurve("c", "Fixa", 38)],
            [new(Front, ChannelMode.Curve, "c", Guard: [Gpu], EmergencyC: 80)]), r.Now);
        r.Run(5);
        Assert.Equal(38, r.Board.Asked(Front));
        r.Board.ForceCpu = 91;
        r.Run(1);
        Assert.Equal(100, r.Board.Asked(Front));
    }

    [Fact]
    public void Escrita_recusada_devolve_e_falha_tres_vezes_tambem()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Board.RejectWrites = true; r.Run(3); Assert.Equal(ChannelState.Fault, r.State(Front));
        r = new(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Board.FailWrites = true; r.Run(4); Assert.Equal(ChannelState.Curve, r.State(Front)); r.Run(1); Assert.Equal(ChannelState.Fault, r.State(Front));
    }

    [Fact]
    public void Devolucao_sem_confirmacao_vai_a_cem_ate_confirmar()
    {
        var r = new Rig(); r.Engine.Manual(Front, 40, r.Now); r.Run(3);
        r.Board.FailRelease = true; r.Engine.Release(Front, r.Now); Assert.Equal((ChannelState.Releasing, 100.0), (r.State(Front), r.Board.Asked(Front)!.Value));
        r.Run(20); Assert.Equal(100, r.Board.Asked(Front));
        r.Board.FailRelease = false; r.Run(3); Assert.Null(r.Board.Asked(Front)); Assert.Equal(ChannelState.Firmware, r.State(Front));
    }

    [Fact]
    public void Suspensao_e_peca_trocada_passam_por_conferencia()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Run(5);
        r.Now += 3_600_000; r.Run(1); Assert.Equal((ChannelState.Armed, (double?)null), (r.State(Front), r.Board.Asked(Front)));
        r.Run(4); Assert.Equal(60, r.Board.Asked(Front));
        r.Board.Print = 2; r.Inv = r.Board.Discover() with { Epoch = 2 }; r.Engine.SetInventory(r.Inv, r.Now, _ => null);
        Assert.Null(r.Board.Asked(Front)); r.Run(30); Assert.Equal(ChannelState.Fault, r.State(Front)); Assert.Null(r.Board.Asked(Front));
    }

    [Fact]
    public void Troca_de_perfil_nao_solta_a_ventoinha()
    {
        var r = new Rig(); r.Engine.Activate(r.Flat(Front, 60), r.Now); r.Run(5); var n = r.Board.Releases;
        r.Engine.Activate(r.Flat(Front, 80), r.Now); r.Run(1); Assert.Equal((80.0, n), (r.Board.Asked(Front)!.Value, r.Board.Releases));
        r.Engine.Activate(r.Flat(Rear, 50), r.Now); Assert.Null(r.Board.Asked(Front)); r.Run(4); Assert.Equal(50, r.Board.Asked(Rear));
    }

    [Fact]
    public void Copia_de_controle_segue_o_valor_aplicado()
    {
        var r = new Rig();
        r.Engine.Activate(new("p", "p", [new FlatCurve("c", "c", 95), new SyncCurve("s", "s", Front, -10)], [new(Front, ChannelMode.Curve, "c", MaxPct: 70, UpPerS: 0), new(Rear, ChannelMode.Curve, "s", UpPerS: 0, Guard: [Cpu])]), r.Now);
        r.Run(10); Assert.Equal((70.0, 60.0), (r.Board.Asked(Front)!.Value, r.Board.Asked(Rear)!.Value));
    }

    [Fact]
    public void Falhas_aleatorias_por_um_dia_nunca_deixam_ventoinha_presa()
    {
        var r = new Rig(); var x = new Random(42); r.Engine.Activate(r.Flat(Front, 55, c => c with { AllowZero = true, MinPct = 0, StopPct = 20 }), r.Now);
        for (var i = 0; i < 3000; i++)
        {
            (r.Board.FailWrites, r.Board.RejectWrites, r.Board.FailRelease, r.Board.FreezeReadings, r.Blackout) = (x.Next(8) == 0, x.Next(20) == 0, x.Next(10) == 0, x.Next(15) == 0, x.Next(15) == 0);
            if (x.Next(6) == 0) r.Engine.Activate(r.Flat(Front, x.Next(0, 100)), r.Now);
            if (x.Next(12) == 0) r.Engine.Release(null, r.Now);
            if (x.Next(12) == 0)
            {
                var speed = x.Next(0, 100);
                if (r.State(CpuFan) == ChannelState.Releasing)
                    Assert.Throws<InvalidOperationException>(() => r.Engine.Manual(CpuFan, speed, r.Now));
                else
                    r.Engine.Manual(CpuFan, speed, r.Now);
            }
            r.Run(x.Next(1, 30));
            if (r.Board.Asked(CpuFan) is { } c) Assert.InRange(c, 20, 100);
        }
        (r.Board.FailWrites, r.Board.RejectWrites, r.Board.FailRelease, r.Board.FreezeReadings, r.Blackout) = (false, false, false, false, false);
        r.Engine.Release(null, r.Now); r.Run(10);
        Assert.Null(r.Board.Asked(Front)); Assert.Null(r.Board.Asked(CpuFan)); Assert.False(r.Engine.Holding);
    }

    // Calibração ------------------------------------------------------------------------------------------
    private static (Calibrator C, FakeBoard B, long Ms) Calibrate(string control, Action<FakeBoard, long>? each = null, Func<double?>? hot = null)
    {
        var b = new FakeBoard { CadenceMs = 1000, Load = _ => (.05, .05) }; long now = 1000; b.Read(now);
        var d = b.Discover().Controls.First(c => c.Key == control); var c = new Calibrator(d, b, now);
        while (c.Running && now < 700_000)
        {
            now += 1000; each?.Invoke(b, now); var s = b.Read(now).Sensors;
            c.Tick(now, d.Rpm is { } r ? s.First(x => x.Key == r).Value : null, hot is null ? 45 : hot());
        }
        return (c, b, now);
    }

    [Fact]
    public void Calibracao_acha_parada_partida_e_devolve()
    {
        var (c, b, ms) = Calibrate(Front);
        Assert.Equal(CalibrationPhase.Done, c.Phase); Assert.True(ms < 8 * 60_000);
        var r = c.Result!;
        Assert.InRange(r.StopPct!.Value, 16, 20); Assert.InRange(r.StartPct!.Value, 24, 30); // a placa simulada para abaixo de 16 e parte a 24
        Assert.InRange(r.MaxRpm, 1480, 1500);
        Assert.Equal(r.Points.OrderBy(p => p.C).Select(p => p.Y).Order(), r.Points.Select(p => p.Y));
        Assert.Null(b.Asked(Front));
    }

    [Fact]
    public void Calibracao_do_processador_nunca_passa_do_piso()
    {
        var least = 100.0; var (c, b, _) = Calibrate(CpuFan, (x, _) => least = Math.Min(least, x.Asked(CpuFan) ?? 100));
        Assert.Equal(CalibrationPhase.Done, c.Phase); Assert.True(least >= 20); Assert.Null(c.Result!.StopPct); Assert.Null(b.Asked(CpuFan));
    }

    [Fact]
    public void Calibracao_cancela_por_calor_falta_de_leitura_medidor_e_recusa()
    {
        var n = 0; var hot = Calibrate(Front, null, () => ++n > 20 ? 81 : 50); Assert.Contains("81", hot.C.Error); Assert.Null(hot.B.Asked(Front));
        Assert.Equal(CalibrationPhase.Aborted, Calibrate(Front, null, () => null).C.Phase);
        var blind = Calibrate(Blind); Assert.Equal(CalibrationPhase.Aborted, blind.C.Phase); Assert.Null(blind.B.Asked(Blind));
        var refuse = Calibrate(Front, (b, t) => b.RejectWrites = t > 30_000); Assert.Equal(CalibrationPhase.Aborted, refuse.C.Phase); Assert.Null(refuse.B.Asked(Front));
        var stuck = Calibrate(Front, (b, t) => b.FailRelease = true); Assert.Null(stuck.C.Result); Assert.Equal(100, stuck.B.Asked(Front));
    }

    [Fact]
    public void Tabela_tremida_fica_sem_queda() => Assert.Equal([400, 650, 650, 900], CalibrationResult.Monotone([new(20, 400), new(30, 700), new(40, 600), new(50, 900)]).Select(p => p.Y));

    // Alertas ----------------------------------------------------------------------------------------------
    [Fact]
    public void Alerta_abre_depois_do_tempo_e_nao_repete()
    {
        var a = new AlertEngine(); a.Set([new("r", AlertKind.Above, "x", 80, 5, 10)]); var l = new List<AlertSpan>();
        double?[] t = [.. Enumerable.Repeat<double?>(85, 9), 70, .. Enumerable.Repeat<double?>(85, 30), .. Enumerable.Repeat<double?>(77, 30), null, null, .. Enumerable.Repeat<double?>(74, 15)];
        for (var i = 0; i < t.Length; i++) l.AddRange(a.Tick(i * 1000, _ => (t[i], t[i] is null ? Quality.Timeout : Quality.Good)));
        Assert.Equal(2, l.Count); Assert.Equal((10_000L, null), (l[0].FromMs, l[0].ToMs)); Assert.Equal(72_000, l[1].ToMs); Assert.Equal(85, l[1].Peak);
    }

    // Cota ---------------------------------------------------------------------------------------------------
    private static readonly double[] R = [4e6, .6e6, .1e6, .01e6], Caps = [7, 90, 365, double.PositiveInfinity];
    [Theory]
    [InlineData(30, 69.3)] [InlineData(90, 111.9)] [InlineData(7, 52.97)]
    public void Previsao_da_especificacao(double days, double mb) => Assert.Equal(mb, QuotaMath.Forecast(days, 20e6, R, Caps) / 1e6, 6);
    [Fact]
    public void Recomendacao_e_alcance()
    {
        Assert.Equal((80_000_000L, 130_000_000L), (QuotaMath.Recommend(69.3e6), QuotaMath.Recommend(111.9e6)));
        // 80 MB úteis 72: passa dos 30 dias. Ida e volta: o previsto no alcance é o útil
        var h = QuotaMath.Horizon(80e6, 20e6, R, Caps); Assert.Equal(72e6, QuotaMath.Forecast(h, 20e6, R, Caps), 1.0); Assert.InRange(h, 30, 40);
        Assert.Equal(double.PositiveInfinity, QuotaMath.Horizon(1e9, 20e6, [4e6, 0, 0, 0], Caps));
        Assert.Equal(0, QuotaMath.Horizon(20e6, 20e6, R, Caps));
    }
    [Fact]
    public void Limpeza_poupa_protegido_ultimo_e_o_que_nao_foi_resumido()
    {
        BlockRef B(long id, int tier, bool pin = false) => new(id, tier, id * 10, id * 10 + 5, 100, pin);
        BlockRef[] l = [B(1, 0), B(2, 0, true), B(3, 0), B(4, 0), B(5, 0), B(11, 1), B(12, 1)];
        var p = Evictor.Plan(l, 700, 0, EvictOrder.KeepSummary, [35, 0, 0]); // o minuto só cobre até 35
        Assert.Equal([1, 3], p.Out.Select(b => b.Id)); Assert.True(p.Blocked); Assert.Equal(200, p.Freed);
        Assert.Equal([1], Evictor.Plan(l, 700, 600, EvictOrder.KeepRecent, [999, 999, 999]).Out.Select(b => b.Id));
    }
    [Fact]
    public void Taxa_aprende_do_que_entrou_e_ignora_dia_de_outro_tamanho()
    {
        FlowDay D(long d, long added, double on, int n = 10) => new(d, [added, 0, 0, 0], (long)(on * 86_400_000), n);
        var r = QuotaMath.Learn([D(1, 1000, 1), D(2, 600, .5), D(3, 9999, 1, 99)], 10, [5, 6, 7, 8]);
        Assert.Equal((1100.0, 6.0, .75, Confidence.Provisional), (r.PerDay[0], r.PerDay[1], r.Duty, r.Confidence));
        Assert.Equal(Confidence.Initial, QuotaMath.Learn([], 10, [5, 6, 7, 8]).Confidence);
    }

    // Blocos ---------------------------------------------------------------------------------------------------
    [Fact]
    public void Bloco_vai_e_volta_exato_em_mil_formas()
    {
        var r = new Random(1);
        for (var k = 0; k < 1000; k++)
        {
            int n = r.Next(1, 200), m = r.Next(1, 8); var t = new long[n]; var at = r.NextInt64(1L << 50); for (var i = 0; i < n; i++) t[i] = at += r.Next(1, 6000);
            var why = new byte[m][];
            var cols = Enumerable.Range(0, m).Select(c =>
            {
                why[c] = new byte[n]; var kind = r.Next(6); long v = r.Next(-40_000, 150_000);
                return Enumerable.Range(0, n).Select(i => { if (r.Next(10) == 0 && kind != 0) { why[c][i] = (byte)r.Next(1, 10); return (long?)null; } return kind switch { 0 => v, 1 => v += r.Next(-3, 4) * 125, 2 => r.NextInt64(long.MinValue, long.MaxValue), 3 => i % 20 < 10 ? 0 : 1500, 4 => i % 2 == 0 ? long.MinValue : long.MaxValue, _ => v += r.Next(-500, 500) }; }).ToArray();
            }).ToArray();
            var b = new Block(0, 3, t, cols, why); var d = BlockCodec.Decode(BlockCodec.Encode(b, k % 2 == 0));
            Assert.Equal(t, d.T); for (var c = 0; c < m; c++) { Assert.Equal(cols[c], d.Cols[c]); Assert.Equal(why[c], d.Why![c]); }
        }
    }

    /// <summary>Vetor fixo: se o formato mudar sem querer, os blocos já gravados deixariam de abrir.</summary>
    [Fact]
    public void Formato_do_bloco_nao_muda()
    {
        var b = new Block(0, 1, [1000, 6000, 11_000, 16_000], [[42_000, 42_125, 42_125, 42_250], [null, 900, 900, null]], [[0, 0, 0, 0], [5, 0, 0, 2]]);
        Assert.Equal(Golden, Convert.ToHexString(BlockCodec.Encode(b)));
        Assert.Equal(b.Cols[1], BlockCodec.Decode(Convert.FromHexString(Golden)).Cols[1]);
    }
    private const string Golden = "4C5401000001040201D00F88270102030800A090057D0202220E0101010002010105010201880E008ABB4DC8";

    [Fact]
    public void Bloco_estragado_e_sempre_recusado()
    {
        var b = BlockCodec.Encode(new(0, 1, [.. Enumerable.Range(0, 300).Select(i => i * 5000L)], [[.. Enumerable.Range(0, 300).Select(i => (long?)(i * i % 977))]], null)); var r = new Random(3);
        for (var i = 0; i < b.Length; i++) { var x = (byte[])b.Clone(); x[i] ^= (byte)r.Next(1, 256); Assert.Throws<InvalidDataException>(() => BlockCodec.Decode(x)); }
        for (var i = 0; i < b.Length; i++) Assert.Throws<InvalidDataException>(() => BlockCodec.Decode(b.AsSpan(0, i)));
        // Mesmo com a soma de conferência refeita, lixo só pode dar erro conhecido
        for (var k = 0; k < 20_000; k++)
        {
            var x = (byte[])b.Clone(); for (var j = 0; j < 3; j++) x[r.Next(4, x.Length - 4)] = (byte)r.Next(256); x[3] = 0;
            BitConverter.TryWriteBytes(x.AsSpan(^4), BlockCodec.Crc(x.AsSpan(..^4)));
            try { BlockCodec.Decode(x); } catch (InvalidDataException) { }
        }
    }

    [Fact]
    public void Quadro_por_diferenca_volta_igual_e_sem_partida_nao_inventa()
    {
        var r = new Random(9); var (w, d) = (new FrameDelta(), new FrameDelta()); var v = new long?[25]; var frames = new List<byte[]>(); var truth = new List<long?[]>();
        for (var k = 0; k < 200; k++)
        {
            for (var i = 0; i < v.Length; i++) v[i] = r.Next(12) == 0 ? null : r.Next(3) == 0 ? r.Next(90_000) : v[i] ?? 0;
            var why = v.Select(x => (byte)(x is null ? 4 : 0)).ToArray(); truth.Add((long?[])v.Clone()); frames.Add(w.Encode(v, why));
            Assert.True(d.Decode(frames[^1], v.Length, out var o, out var y)); Assert.Equal(v, o); Assert.Equal(why, y);
        }
        var late = new FrameDelta(); var first = -1;
        for (var k = 5; k < 200; k++) if (late.Decode(frames[k], 25, out var o, out _)) { if (first < 0) first = k; Assert.Equal(truth[k], o); } else Assert.Equal(-1, first);
        Assert.Equal(12, first); // o próximo quadro inteiro
    }

    [Fact]
    public void Resumo_pesa_pelo_tempo_e_junta_igual_a_conta_direta()
    {
        var a = new RollSum(); a.Add(0, 40, 0); a.Add(2000, 50, 2000); a.Add(8000, 60, 6000); a.Add(9000, null, 0); var x = a.Close(0)!.Value;
        Assert.Equal((40L, 60L, 58L, 8000L, 3L, 1L, 8L), (x.Min, x.Max, x.Mean, x.CovMs, x.Count, x.Missing, x.MaxAt)); // (50×2 + 60×6) / 8 = 57,5
        var b = new RollSum(); b.Add(60_000, 20, 8000); var j = Roll.Join(x, b.Close(60_000)!.Value, 60);
        Assert.Equal((20L, 60L, 39L, 60L, 40L, 20L), (j.Min, j.Max, j.Mean, j.MinAt, j.First, j.Last));
    }

    // Importação ------------------------------------------------------------------------------------------------
    private static ImportResult Import(string fan, string version = "\"289\"") => CurveImport.Read(Encoding.UTF8.GetBytes($$"""{"__VERSION__":{{version}},"FanControl":{{fan}}}"""), new FakeBoard().Discover());
    private const string FcCpu = "/amdcpu/0/temperature/2";

    [Fact]
    public void Importa_curvas_e_controles_sem_ligar_nada()
    {
        var r = Import("""
            {"FanCurves":[
              {"Name":"CPU","SelectedTempSource":{"Identifier":"/amdcpu/0/temperature/2"},"Points":["35,25","60,50","80,100"],"HysteresisConfig":{"HysteresisValueUp":2,"HysteresisValueDown":4,"ResponseTimeUp":1,"ResponseTimeDown":3}},
              {"Name":"Reta","SelectedTempSource":{"Identifier":"/amdcpu/0/temperature/2"},"MinimumTemperature":40,"MaximumTemperature":80,"MinimumCommand":30,"MaximumCommand":90,"Novidade":1},
              {"Name":"Maior","SelectedMixFunction":0,"SelectedFanCurves":[{"Name":"CPU"},{"Name":"Reta"}]},
              {"Name":"Estranha","Xis":1}],
             "Controls":[
              {"Name":"Fan #2","NickName":"Frente","Identifier":"/lpc/it8689e/control/1","Enable":true,"SelectedFanCurve":{"Name":"Maior"},"SelectedOffset":5,"MinimumPercent":30,"SelectedCommandStepUp":6,"SelectedCommandStepDown":3},
              {"Name":"Fan #9","Identifier":"/lpc/nct6799d/control/8","Enable":true,"SelectedFanCurve":{"Name":"CPU"}}],
             "FanSensors":[],"TemperatureSensors":[],"CustomSensors":[]}
            """);
        Assert.Equal(3, r.Profile.Nodes.Length);
        var g = Assert.IsType<GraphCurve>(r.Profile.Nodes[0]); Assert.Equal([new(35, 25), new(60, 50), new(80, 100)], g.Points); Assert.Equal(new Hold(2, 4, 1, 3), g.Hold); Assert.Equal("sim:" + FcCpu, g.From);
        var c = Assert.Single(r.Profile.Channels); Assert.Equal((Front, ChannelMode.Curve, 5.0, 30.0, 6.0, 3.0), (c.Control, c.Mode, c.OffsetPct, c.MinPct, c.UpPerS, c.DownPerS));
        Assert.Contains("FanCurves.Novidade", r.Unknown); Assert.Contains(r.Notes, n => n.Contains("Estranha")); Assert.Contains(r.Matches, m => m is { How: MatchKind.Missing, Theirs: "/lpc/nct6799d/control/8" });
        Assert.Equal("Frente", r.Names[Front]);
        Assert.DoesNotContain(r.Profile.Check(new FakeBoard().Discover(), new HashSet<string>()), i => i.Fatal);
    }

    [Fact]
    public void Importa_a_versao_290_sem_trocar_maximo_por_minimo()
    {
        const string Nvml = "nvml:0a1b2c3d/";
        SensorDescriptor T(string k) => new(k, SensorKind.Temperature, "", "", k, 1000);
        ControlDescriptor Ctl(string k, bool crit) => new(k, "", "", k, null, crit ? 20 : 0, 100, !crit, crit, null, "");
        var inv = new Inventory(1, [T("lhm:/amdcpu/0/temperature/2"), T("lhm:/gpu-nvidia/0/temperature/3"), T(Nvml + "temperature/0"), T("lhm:/lpc/nct6687d/temperature/2")],
            [Ctl("lhm:/lpc/nct6687d/control/0", true), Ctl("lhm:/lpc/nct6687d/control/2", false), Ctl(Nvml + "control/0", false), Ctl(Nvml + "control/1", false)]);
        var r = CurveImport.Read(Encoding.UTF8.GetBytes("""
            {"__VERSION__":"290","FanControl":{"CustomSensors":[
              {"NickName":"Indice","Identifier":"Mix/Indice","AllowMissingSensor":true,"SelectedMixFunction":1,"SelectedSensors":[{"Identifier":"/amdcpu/0/temperature/2"},{"Identifier":"NVApiWrapper/0-GB206-A/sensor/0"},{"Identifier":"Offset/RAM"},{"Identifier":"Offset/GPU"}]},
              {"NickName":"Media","Identifier":"Mix/Media","AllowMissingSensor":false,"SelectedMixFunction":0,"SelectedSensors":[{"Identifier":"/amdcpu/0/temperature/2"},{"Identifier":"/lpc/nct6687d/temperature/2"}]},
              {"NickName":"RAM","Identifier":"Offset/RAM","SelectedTempSource":{"Identifier":"/memory/dimm/1/temperature/0"},"Offset":25,"Proportional":false},
              {"NickName":"GPU","Identifier":"Offset/GPU","SelectedTempSource":{"Identifier":"NVApiWrapper/0-GB206-A/sensor/0"},"Offset":8,"Proportional":true}],
             "FanCurves":[{"Name":"Caso","SelectedTempSource":{"Identifier":"Mix/Indice"},"Points":["58,38","84.6,100"]},{"Name":"Min","SelectedMixFunction":3,"SelectedFanCurves":[{"Name":"Caso"}]}],
             "Controls":[{"NickName":"Tras","Identifier":"/lpc/nct6687d/control/2","Enable":true,"SelectedFanCurve":{"Name":"Caso"},"MinimumPercent":38,"MaximumPercent":90,"SelectedStart":38,"SelectedStop":26},
              {"NickName":"Placa 2","Identifier":"NVApiWrapper/0-GB206-A/control/1","Enable":true,"SelectedFanCurve":{"Name":"Caso"},"MinimumPercent":0,"MaximumPercent":100,"SelectedStart":9,"SelectedStop":6}]}}
            """), inv);
        Node N(string name) => r.Profile.Nodes.Single(n => n.Name == name);
        var mix = Assert.IsType<MixSensor>(N("Indice"));
        Assert.Equal((MixOp.Max, true), (mix.Op, mix.AllowPartial));
        Assert.Equal(["lhm:/amdcpu/0/temperature/2", Nvml + "temperature/0", N("GPU").Id], mix.From);
        Assert.Contains(r.Notes, n => n.Contains("Indice") && n.Contains("RAM"));
        Assert.DoesNotContain(r.Profile.Nodes, n => n.Name == "RAM");
        Assert.Equal(MixOp.Average, Assert.IsType<MixSensor>(N("Media")).Op); Assert.Equal(MixOp.Min, Assert.IsType<MixCurve>(N("Min")).Op);
        Assert.True(Assert.IsType<OffsetSensor>(N("GPU")).Proportional);
        Assert.Equal((38.0, 90.0, false), (r.Profile.Channels[0].MinPct, r.Profile.Channels[0].MaxPct, r.Profile.Channels[0].AllowZero));
        Assert.Equal((Nvml + "control/1", true), (r.Profile.Channels[1].Control, r.Profile.Channels[1].AllowZero));
        Assert.Empty(r.Unknown); Assert.DoesNotContain(r.Profile.Check(inv, new HashSet<string>()), i => i.Fatal);
    }

    [Theory]
    [InlineData(194, 31, 190, 35, 31)] // 194 vence 190
    [InlineData(190, 35, 5, 1, 35)]
    [InlineData(9, 40, 12, 40, null)]
    [InlineData(194, 0, 194, 200, null)]
    public void Temperatura_do_disco_vem_do_atributo_certo(int a, int va, int b, int vb, int? expected)
    {
        var page = new byte[512];
        (page[0], page[2], page[7], page[14], page[19]) = (16, (byte)a, (byte)va, (byte)b, (byte)vb);
        page[9] = 18; // mínima guardada ao lado do valor de agora
        page[511] = (byte)(256 - page.Sum(x => x) % 256);
        Assert.Equal(expected, Smart.Temperature(page));
        page[100] ^= 1; Assert.Null(Smart.Temperature(page)); // soma errada
        Assert.Null(Smart.Temperature(new byte[512])); Assert.Null(Smart.Temperature(page.AsSpan(0, 511)));
    }

    [Theory] // calculado à mão a partir de passos de 0,25 °C no bit 2
    [InlineData(0x0000, 0)] [InlineData(0x0004, .25)] [InlineData(0x0190, 25)] [InlineData(0x02D8, 45.5)] [InlineData(0x1FFC, -.25)] [InlineData(0x1F38, -12.5)] [InlineData(0xE193, 25)]
    public void Temperatura_do_pente_de_memoria(int word, double celsius)
    {
        Assert.Equal(celsius, Spd5118.Celsius(word));
        Assert.True(Spd5118.Is(0x1851)); Assert.False(Spd5118.Is(0x5118)); Assert.False(Spd5118.Is(0));
    }

    [Fact]
    public void Importa_discos_pela_ordem_so_quando_a_quantidade_e_igual()
    {
        SensorDescriptor T(string k) => new(k, SensorKind.Temperature, "", "", k, 30_000);
        var file = Encoding.UTF8.GetBytes("""
            {"__VERSION__":"290","FanControl":{"TemperatureSensors":[{"Identifier":"/nvme/3/temperature/0"},{"Identifier":"/nvme/2/temperature/0"},{"Identifier":"/ahci/1/temperature/0"}],"CustomSensors":[],"FanCurves":[],"Controls":[]}}
            """);
        string? Ours(Inventory i, string theirs) => CurveImport.Read(file, i).Matches.Single(m => m.Theirs == theirs).Ours;
        var same = new Inventory(1, [T("nvme:bb/temperature/0"), T("sata:cc/temperature/0"), T("nvme:aa/temperature/0")], []);
        Assert.Equal("nvme:bb/temperature/0", Ours(same, "/nvme/2/temperature/0"));
        Assert.Equal("nvme:aa/temperature/0", Ours(same, "/nvme/3/temperature/0"));
        Assert.Equal("sata:cc/temperature/0", Ours(same, "/ahci/1/temperature/0"));
        var fewer = new Inventory(1, [T("nvme:bb/temperature/0")], []);
        Assert.Null(Ours(fewer, "/nvme/2/temperature/0")); Assert.Null(Ours(fewer, "/ahci/1/temperature/0"));
    }

    [Fact]
    public void Arquivo_hostil_so_da_erro_conhecido()
    {
        Assert.Throws<InvalidDataException>(() => CurveImport.Read([], Inventory.Empty)); Assert.Throws<InvalidDataException>(() => CurveImport.Read(new byte[3_000_000], Inventory.Empty));
        Assert.Throws<InvalidDataException>(() => CurveImport.Read("[[[["u8.ToArray(), Inventory.Empty)); Assert.Throws<InvalidDataException>(() => Import("[]")); Assert.Throws<InvalidDataException>(() => Import("{}", "\"x\""));
        var good = Encoding.UTF8.GetBytes("""{"__VERSION__":"275","FanControl":{"FanCurves":[{"Name":"a","SelectedTempSource":{"Identifier":"b"},"Points":["1,2","3,4"]}],"Controls":[{"Identifier":"/lpc/it8689e/control/1","Enable":true,"SelectedFanCurve":{"Name":"a"}}]}}"""); var r = new Random(5); var inv = new FakeBoard().Discover();
        for (var k = 0; k < 20_000; k++) { var x = (byte[])good.Clone(); for (var j = 0; j < r.Next(1, 4); j++) x[r.Next(x.Length)] = (byte)r.Next(32, 127); try { CurveImport.Read(x, inv); } catch (InvalidDataException) { } }
    }

    [Fact]
    public void Curva_de_fonte_que_nao_existe_nao_pode_ser_ativada()
    {
        var r = Import("""{"FanCurves":[{"Name":"a","SelectedTempSource":{"Identifier":"/outro/temperature/0"},"Points":["1,2","30,40"]}],"Controls":[{"Identifier":"/lpc/it8689e/control/1","Enable":true,"SelectedFanCurve":{"Name":"a"}}]}""");
        Assert.Contains(r.Profile.Check(new FakeBoard().Discover(), new HashSet<string>()), i => i.Fatal);
        _ = Off; _ = Gpu;
    }
}
