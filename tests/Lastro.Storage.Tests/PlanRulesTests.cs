using Lastro.Contracts;

namespace Lastro.Storage.Tests;

public class PlanRulesTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();
    private static readonly PlanRule[] Rules = [new("x.exe", B), new("y.exe", C)];

    [Fact]
    public void Troca_ao_abrir_e_devolve_ao_fechar()
    {
        var (set, held) = PlanRules.Step(Rules, e => e == "x.exe", A, null); Assert.Equal(B, set);
        (set, held) = PlanRules.Step(Rules, e => e == "x.exe", B, held); Assert.Null(set);
        (set, held) = PlanRules.Step(Rules, _ => false, B, held); Assert.Equal(A, set); Assert.Null(held);
        Assert.Equal((null, null), PlanRules.Step(Rules, _ => false, A, held));
    }
    [Fact]
    public void Escolha_da_pessoa_no_meio_vale_ate_o_programa_fechar()
    {
        var (_, held) = PlanRules.Step(Rules, e => e == "x.exe", A, null); Guid? set;
        (set, held) = PlanRules.Step(Rules, e => e == "x.exe", C, held); Assert.Null(set); Assert.True(held!.Left);
        (set, held) = PlanRules.Step(Rules, e => e == "x.exe", B, held); Assert.Null(set);
        (set, held) = PlanRules.Step(Rules, _ => false, B, held); Assert.Null(set); Assert.Null(held);
    }
    [Fact]
    public void De_um_programa_para_outro_ainda_devolve_o_primeiro_plano()
    {
        var (_, held) = PlanRules.Step(Rules, _ => true, A, null); Guid? set;
        (set, held) = PlanRules.Step(Rules, e => e == "y.exe", B, held); Assert.Equal(C, set);
        Assert.Equal(A, PlanRules.Step(Rules, _ => false, C, held).Set);
    }
    [Fact]
    public void Regra_apagada_ou_icone_fechado_devolve() => Assert.Equal(A, PlanRules.Step([], _ => true, B, new(A, B)).Set);
    [Theory, InlineData("a.exe", true), InlineData(@"c\a.exe", false), InlineData(".exe", false), InlineData("a.dll", false)]
    public void So_nome_de_arquivo(string s, bool ok) => Assert.Equal(ok, PlanRules.Valid(s));
    [Theory]
    [InlineData(0u, 0u, "Com o PC parado, este plano não apaga a tela nem suspende.")]
    [InlineData(300u, 900u, "Atenção: na tomada, este plano apaga a tela após 5 min sem uso e suspende o PC após 15 min sem uso. Se o PC já estiver parado há mais tempo, isso pode acontecer logo na troca.")]
    [InlineData(300u, 0u, "Atenção: na tomada, este plano apaga a tela após 5 min sem uso e não suspende o PC. Se o PC já estiver parado há mais tempo, isso pode acontecer logo na troca.")]
    public void Diz_o_que_o_plano_faz_com_o_pc_parado(uint tela, uint suspender, string frase) => Assert.Equal(frase, PowerPlans.Tell(tela, suspender));
    [Fact]
    public void Tempo_que_nao_deu_para_ler_nunca_vira_nunca() => Assert.StartsWith("Não deu para ler", PowerPlans.Tell(null, 0));

    [Fact]
    public void Metade_dos_nucleos()
    {
        Assert.Equal(0xFFFFUL, ProgramTuner.Mask(1, 32)); Assert.Equal(0xFFFF0000UL, ProgramTuner.Mask(2, 32)); Assert.Equal(0xFFFFFFFF00000000UL, ProgramTuner.Mask(2, 64));
        Assert.Null(ProgramTuner.Mask(0, 32)); Assert.Null(ProgramTuner.Mask(1, 2)); Assert.Null(ProgramTuner.Mask(1, 96));
    }

    [Fact]
    public void Regra_sem_plano_nao_troca_o_plano()
    {
        var now = Guid.NewGuid(); var (set, held) = PlanRules.Step([new("jogo.exe", Guid.Empty, 2)], _ => true, now, null);
        Assert.Null(set); Assert.Null(held);
    }

    [Fact]
    public void Prioridade_e_nucleos_valem_uma_vez_e_voltam_sem_a_regra()
    {
        // Um programa parado, com nome só dele, para nunca tocar em outro
        var dir = Directory.CreateTempSubdirectory("lastro-regra"); var exe = Path.Combine(dir.FullName, $"lastroteste{Guid.NewGuid():N}.exe"); File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var (was, cores) = (p.PriorityClass, p.ProcessorAffinity); var t = new ProgramTuner(); var rule = new PlanRule(Path.GetFileName(exe), Guid.Empty, 1, ProgramTuner.Halves ? 1 : 0);
            t.Step([rule]); p.Refresh(); Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, p.PriorityClass); if (ProgramTuner.Halves) Assert.NotEqual(cores, p.ProcessorAffinity);
            p.PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal; t.Step([rule]); p.Refresh(); Assert.Equal(System.Diagnostics.ProcessPriorityClass.AboveNormal, p.PriorityClass); // a pessoa mudou: fica
            t.Step([]); p.Refresh(); Assert.Equal(was, p.PriorityClass); Assert.Equal(cores, p.ProcessorAffinity);
        }
        finally { p.Kill(); p.WaitForExit(); try { dir.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }
}
