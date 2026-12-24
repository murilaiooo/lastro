using Lastro.Core.Thermal;

namespace Lastro.Core.Tests;

/// <summary>A conversa com o chip de ventoinhas, contra um chip simulado que exige a mesma ordem do verdadeiro e falha a pedido.</summary>
public sealed class Nct6687Tests
{
    private sealed class FakeEc : IEcBus
    {
        private const byte Phase = 8, Invalid = 16, Checked = 32, Locked = 64;
        public readonly byte[] R = new byte[4096]; public byte ShadowMode; public readonly byte[] Shadow = new byte[8];
        public long Clock; public int Entered, Depth, Writes, Transactions; public bool Busy;
        public bool Stuck, NeverOpens, Rejects, IgnoresMode, Dead; public int OpenDelay = 3; private long _openAt = -1;
        public FakeEc() { R[0x180] = 0x80; R[0xCF8] = Locked | Checked; for (var i = 0; i < 8; i++) R[0x160 + i] = 90; Temp(0, 48, true); Temp(1, 33, false); Rpm(0, 812); }
        public void Temp(int i, sbyte c, bool half) { R[0x100 + 2 * i] = (byte)c; R[0x101 + 2 * i] = (byte)(half ? 0x80 : 0); }
        public void Rpm(int i, int v) { R[0x140 + 2 * i] = (byte)(v >> 8); R[0x141 + 2 * i] = (byte)v; }
        private bool Open => (R[0xCF8] & (Phase | Locked)) == Phase;
        public bool Enter(int ms) { if (Busy) return false; Depth++; Entered++; return true; }
        public void Leave() => Depth--;
        public void Pause(int ms) { Clock += ms; if (_openAt >= 0 && Clock >= _openAt) { _openAt = -1; if (!NeverOpens) { R[0xCF8] = Phase; ShadowMode = R[0xA00]; Array.Copy(R, 0xA28, Shadow, 0, 8); } } }
        public long Ms => Clock;
        public byte Read(ushort a) { Assert.Equal(1, Depth); return Dead ? (byte)0xFF : R[a]; }
        public void Write(ushort a, byte v)
        {
            Assert.Equal(1, Depth); Writes++;
            if (Dead) return;
            switch (a)
            {
                case 0xA01 when v == 0x80: R[a] = 0x80; _openAt = Clock + OpenDelay; break;
                case 0xA01 when v == 0x40:
                    R[a] = 0;
                    if (!Open) break;
                    Transactions++;
                    R[0xCF8] = (byte)(Locked | (Stuck ? 0 : Checked) | (Rejects ? Invalid : 0));
                    if (Rejects) { R[0xA00] = ShadowMode; Shadow.CopyTo(R, 0xA28); }
                    for (var i = 0; i < 8; i++) if ((R[0xA00] >> i & 1) != 0) R[0x160 + i] = R[0xA28 + i];
                    break;
                case 0xA00: if (IgnoresMode) break; Assert.True(Open || (v & ~R[a]) == 0, "Ligar o modo manual fora da configuração"); R[a] = v; for (var i = 0; i < 8; i++) if ((v >> i & 1) == 0) R[0x160 + i] = 90; break;
                case >= 0xA28 and <= 0xA2F: Assert.True(Open, "Velocidade escrita com os registros trancados"); R[a] = v; break;
                default: Assert.Fail($"Escrita inesperada em {a:X3}"); break;
            }
        }
    }

    [Fact]
    public void Le_temperatura_rotacao_e_modo_sem_escrever_nada()
    {
        var ec = new FakeEc(); ec.Rpm(3, 0xFFFF); ec.Temp(5, -1, false);
        var r = new Nct6687(ec).Read();
        Assert.Equal((48.5, 33.0, 812, -1, (byte)0), (r.Temps[0], r.Temps[1], r.Rpm[0], r.Rpm[3], r.Manual));
        Assert.True(double.IsNaN(r.Temps[5]));
        Assert.Equal((0, 0), (ec.Writes, ec.Depth));
    }

    [Fact]
    public void Assume_troca_e_devolve_um_canal_sem_mexer_nos_outros()
    {
        var ec = new FakeEc(); var chip = new Nct6687(ec);
        Assert.True(chip.Set(2, Nct6687.ToByte(40)));
        Assert.Equal((0b100, 102, 102, 90), ((int)ec.R[0xA00], (int)ec.R[0xA2A], (int)ec.R[0x162], (int)ec.R[0x160]));
        Assert.True(chip.Set(6, 255));
        Assert.Equal(0b1000100, ec.R[0xA00]);
        Assert.True(chip.Release(0b100));
        Assert.Equal((0b1000000, 90, 255), ((int)ec.R[0xA00], (int)ec.R[0x162], (int)ec.R[0x166]));
        Assert.Equal((2, 0), (ec.Transactions, ec.Depth));
    }

    [Fact]
    public void Chip_que_nao_responde_como_devia_nunca_conta_como_feito()
    {
        foreach (var break_ in new Action<FakeEc>[] { e => e.NeverOpens = true, e => e.Stuck = true, e => e.Rejects = true, e => e.IgnoresMode = true, e => e.R[0xA01] = 0x80 })
        {
            var ec = new FakeEc(); break_(ec); var began = ec.Clock;
            Assert.False(new Nct6687(ec).Set(0, 128));
            Assert.InRange(ec.Clock - began, 0, 3 * Nct6687.WaitMs + 50);
            Assert.Equal(0, ec.Depth);
            Assert.True(ec.R[0xA01] != 0x80 || ec.Writes == 0); // nenhum pedido nosso ficou aberto
        }
    }

    [Fact]
    public void Devolucao_so_vale_quando_o_modo_volta()
    {
        var ec = new FakeEc(); var chip = new Nct6687(ec);
        Assert.True(chip.Set(0, 128));
        ec.IgnoresMode = true; Assert.False(chip.Release(1)); Assert.Equal(1, ec.R[0xA00]);
        ec.IgnoresMode = false; Assert.True(chip.Release(1)); Assert.Equal(0, ec.R[0xA00]);
        // Outro processo, sem memória do primeiro, devolve do mesmo jeito
        Assert.True(chip.Set(3, 128)); Assert.True(new Nct6687(ec).Release(0xFF)); Assert.Equal(0, ec.R[0xA00]);
    }

    [Fact]
    public void Barramento_ocupado_ou_solto_vira_erro_e_nao_numero()
    {
        Assert.Throws<TimeoutException>(() => new Nct6687(new FakeEc { Busy = true }).Read());
        Assert.Throws<InvalidDataException>(() => new Nct6687(new FakeEc { Dead = true }).Read());
        Assert.False(new Nct6687(new FakeEc { Dead = true }).Release(1));
        Assert.False(new Nct6687(new FakeEc { Dead = true }).Set(1, 100));
    }

    [Fact]
    public void Dono_do_canal_sai_do_chip()
    {
        Assert.Equal(ControlOwner.Firmware, EcOwner.Of(false, 100, 100));
        Assert.Equal(ControlOwner.Lastro, EcOwner.Of(true, 100, 100));
        Assert.Equal(ControlOwner.Other, EcOwner.Of(true, 101, 100));
        Assert.Equal(ControlOwner.Other, EcOwner.Of(true, 100, null));
    }

    [Theory]
    [InlineData("Micro-Star International Co., Ltd.", "MAG B650 TOMAHAWK WIFI (MS-7D75)", true)]
    [InlineData("Micro-Star International Co., Ltd.", "MAG B850 TOMAHAWK MAX WIFI (MS-7E62)", false)]
    [InlineData("Micro-Star International Co., Ltd.", "MPG B650 CARBON WIFI (MS-7D74)", false)]
    [InlineData("ASRock", "B650M PG Riptide", false)]
    [InlineData(null, null, false)]
    public void So_escreve_em_placa_com_o_mapa_conhecido(string? maker, string? board, bool ok) => Assert.Equal(ok, Nct6687.Supported(maker, board));

    [Fact]
    public void Porcentagem_vai_e_volta() { for (var p = 0; p <= 100; p++) Assert.InRange(Nct6687.ToPct(Nct6687.ToByte(p)) - p, -.3, .3); }

    [Fact]
    public void Vigia_so_age_com_ventoinha_emprestada()
    {
        var w = new WatchRule(0);
        Assert.Equal(WatchVerdict.Wait, w.Decide(60_000, false));
        Assert.Equal(WatchVerdict.Leave, w.Decide(60_000, true));
        w.Beat(new(0b101, 0b11), 100_000);
        Assert.Equal(WatchVerdict.Wait, w.Decide(105_999, false));
        Assert.Equal(WatchVerdict.Rescue, w.Decide(106_000, false));
        Assert.Equal(WatchVerdict.Rescue, w.Decide(100_001, true));
        w.Beat(default, 107_000);
        Assert.Equal(WatchVerdict.Leave, w.Decide(107_001, true));
        Assert.Equal(new Held(0xA5, 3), Held.Parse(new Held(0xA5, 3).Text));
        Assert.Null(Held.Parse("zz")); Assert.Null(Held.Parse("GG00"));
    }

    [Fact]
    public void Tensoes_leem_doze_bits_e_escondem_o_que_nao_faz_sentido()
    {
        var ec = new FakeEc(); void Put(int at, int raw) { ec.R[at] = (byte)(raw >> 4); ec.R[at + 1] = (byte)(raw << 4); }
        Put(0x120, 1010); Put(0x122, 1000); Put(0x130, 3320); Put(0x128, 1100); Put(0x124, 1200); Put(0x126, 0);
        var v = new Nct6687(ec).Volts();
        Assert.Equal(new[] { 12.12, 5, 3.32, 1.1, 1.2 }, v[..5].Select(x => Math.Round(x, 3))); Assert.True(double.IsNaN(v[5]));
        Assert.Equal(0, ec.Writes); Assert.Equal(0, ec.Depth);
        ec.Dead = true; Assert.Throws<InvalidDataException>(() => new Nct6687(ec).Volts()); Assert.Equal(0, ec.Depth);
    }
}
