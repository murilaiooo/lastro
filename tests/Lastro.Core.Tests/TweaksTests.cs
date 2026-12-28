using Lastro.Core.Machine;
namespace Lastro.Core.Tests;

public sealed class TweaksTests
{
    private sealed class Reg
    {
        public readonly Dictionary<TweakValue, string> Has = [];
        public string? Read(TweakValue v) => Has.GetValueOrDefault(v);
        public void Do(IEnumerable<TweakWrite> w) { foreach (var x in w) if (x.To is null) Has.Remove(x.Value); else Has[x.Value] = x.To; }
    }
    private static Tweak T(string id) => Tweaks.Find(id)!;

    [Fact] public void Cada_ajuste_liga_e_volta_ao_que_era()
    {
        foreach (var t in Tweaks.All)
            foreach (var before in new Func<TweakValue, string?>[] { _ => null, v => v.Usual, v => v.Text ? "77" : "7" })
            {
                var r = new Reg(); foreach (var v in t.Values) if (before(v) is { } s) r.Has[v] = s;
                var copy = r.Has.ToDictionary(); var was = Tweaks.On(t, r.Read);
                if (was) { Assert.Empty(Tweaks.TurnOn(t, r.Read)); continue; }
                var past = Tweaks.Remember(t, r.Read, DateTime.UnixEpoch);
                r.Do(Tweaks.TurnOn(t, r.Read)); Assert.True(Tweaks.On(t, r.Read), t.Id);
                r.Do(Tweaks.TurnOff(t, past, r.Read)); Assert.Equal(copy, r.Has);
            }
    }
    [Fact] public void Desligar_sem_lembranca_vale_o_jeito_do_Windows()
    {
        foreach (var t in Tweaks.All)
        {
            var r = new Reg(); foreach (var v in t.Values) r.Has[v] = v.On;
            r.Do(Tweaks.TurnOff(t, null, r.Read)); Assert.False(Tweaks.On(t, r.Read), t.Id);
            Assert.DoesNotContain(r.Has.Keys, v => v.Policy); // política não fica para trás
        }
    }
    /// <summary>O defeito da 2.10.0: três ajustes já vêm ligados no Windows, e "desligar" gravava ligado de novo.</summary>
    [Fact] public void Toda_chave_desliga_e_volta_ao_valor_exato_de_antes()
    {
        foreach (var t in Tweaks.All)
            foreach (var before in new Func<TweakValue, string?>[] { v => v.On, v => v.Also?[0] ?? v.On, v => v.Good(null) ? null : v.On })
            {
                var r = new Reg(); foreach (var v in t.Values) if (before(v) is { } s) r.Has[v] = s;
                var copy = r.Has.ToDictionary(); Assert.True(Tweaks.On(t, r.Read), t.Id); var past = Tweaks.Remember(t, r.Read, DateTime.UnixEpoch); Assert.True(Tweaks.Was(t, past));
                r.Do(Tweaks.TurnOff(t, past, r.Read)); Assert.False(Tweaks.On(t, r.Read), t.Id);
                r.Do(Tweaks.TurnBack(t, past, r.Read)); Assert.Equal(copy, r.Has);
            }
    }
    [Fact] public void Os_dois_estados_tem_frase_propria() => Assert.All(Tweaks.All, t => { Assert.NotEqual(t.Text, t.Off); Assert.True(t.Text.Length > 10 && t.Off.Length > 10, t.Id); });
    [Fact] public void O_que_outro_programa_mudou_depois_fica()
    {
        var t = T("em-configuracoes"); var r = new Reg(); var past = Tweaks.Remember(t, r.Read, DateTime.UnixEpoch);
        r.Do(Tweaks.TurnOn(t, r.Read)); r.Has[t.Values[1]] = "5";
        r.Do(Tweaks.TurnOff(t, past, r.Read)); Assert.Equal("5", r.Read(t.Values[1])); Assert.Null(r.Read(t.Values[0]));
    }
    [Fact] public void Valor_mais_forte_ja_serve_e_nao_e_trocado()
    {
        var t = T("diagnostico"); var r = new Reg(); r.Has[t.Values[0]] = "0";
        Assert.True(Tweaks.On(t, r.Read)); Assert.Empty(Tweaks.TurnOn(t, r.Read)); Assert.DoesNotContain(t, Tweaks.Left(r.Read));
    }
    [Fact] public void O_clique_unico_so_leva_o_que_nao_custa_nada()
    {
        Assert.All(Tweaks.All.Where(t => t.Easy), t => { Assert.Null(t.Cost); Assert.False(t.Later); });
        var r = new Reg(); foreach (var t in Tweaks.Left(r.Read)) r.Do(Tweaks.TurnOn(t, r.Read));
        Assert.Empty(Tweaks.Left(r.Read));
    }
    [Fact] public void Nenhum_ajuste_mexe_em_protecao()
    {
        string[] never = ["Defender", "Firewall", "SmartScreen", "EnableLUA", "ConsentPrompt", "DeviceGuard", "WindowsUpdate", "SystemRestore", "SystemCertificates", @"\Services\", "Memory Management", "SecureBoot"];
        foreach (var v in Tweaks.All.SelectMany(t => t.Values)) Assert.DoesNotContain(never, n => (v.Key + @"\" + v.Name).Contains(n, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Tweaks.All.Length, Tweaks.All.Select(t => t.Id).Distinct().Count());
        Assert.All(Tweaks.All, t => Assert.Contains(t.Group, Tweaks.Groups));
    }
    [Fact] public void Pedido_de_administrador_vai_e_volta_igual()
    {
        var r = new Reg(); var work = Tweaks.All.Where(t => t.Values.All(v => v.Admin)).Select(t => (t, Tweaks.TurnOn(t, r.Read))).ToArray();
        var heard = Tweaks.Hear(Tweaks.Ask(work).Split(' ')); Assert.Equal(work.SelectMany(w => w.Item2), heard);
    }
    [Theory]
    [InlineData("nada:0:1")] [InlineData("envio:9:1")] [InlineData("envio:-1:1")] [InlineData("envio:0:")] [InlineData("envio:0:1;calc")] [InlineData("envio:0:9999999999")] [InlineData("envio:0")] [InlineData("iniciar:0:0")] [InlineData("envio:0:1:2")]
    public void Pedido_estranho_e_recusado_inteiro(string s) { Assert.Null(Tweaks.Hear([s])); Assert.Null(Tweaks.Hear(["envio:0:0", s])); }
}
