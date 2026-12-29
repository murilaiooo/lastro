using Lastro.Core.Thermal;
using Xunit;

namespace Lastro.Core.Tests;

/// <summary>Os chips das outras marcas, contra registros de mentira: só o que está no mapa pode ser escrito, e a devolução tem de deixar tudo como a placa deixou.</summary>
public class BoardChipTests
{
    /// <summary>Um chip de registros simples. Escrever fora da lista permitida derruba o teste.</summary>
    private sealed class Regs(params int[] writable) : IEcBus
    {
        public readonly byte[] R = new byte[65536]; public int Depth, Reopened; public bool Locked, Busy; public Func<ushort, byte, byte>? Twist; public long Clock;
        public bool Enter(int ms) { if (Busy) return false; Depth++; return true; }
        public void Leave() => Depth--;
        public void Pause(int ms) => Clock += ms;
        public long Ms => Clock;
        public byte Read(ushort a) { Assert.Equal(1, Depth); return Locked ? (byte)0xFF : R[a]; }
        public void Write(ushort a, byte v) { Assert.Equal(1, Depth); Assert.Contains(a, writable); R[a] = Twist?.Invoke(a, v) ?? v; }
        public bool Reopen() { Reopened++; if (!Locked) return false; Locked = false; return true; }
        public byte[] Copy() => [.. R];
    }
    private static readonly int[] NctWrites = [0x102, 0x202, 0x302, 0x802, 0x902, 0xA02, 0xB02, 0x109, 0x209, 0x309, 0x809, 0x909, 0xA09, 0xB09];
    private static Regs Nct()
    {
        var b = new Regs(NctWrites); (b.R[0x804F], b.R[0x004F]) = (0x5C, 0xA3);
        for (var i = 0; i < 7; i++) (b.R[NctWrites[i]], b.R[NctWrites[i + 7]]) = ((byte)(0x40 | i), (byte)(100 + i));
        (b.R[0x490], b.R[0x491]) = (34, 0x80); // o soquete solto lê −128
        (b.R[0x4B0], b.R[0x4B1]) = (1350 >> 5, 1350 & 0x1F); (b.R[0x4B2], b.R[0x4B3]) = (0xFF, 0x1F);
        b.R[0x001] = 77;
        return b;
    }
    private static readonly int[] IteWrites = [0x15, 0x16, 0x17, 0x7F, 0xA7, 0xAF, 0x63, 0x6B, 0x73, 0x7B, 0xA3, 0xAB, 0x13, 0x06];
    private static Regs Ite()
    {
        var b = new Regs(IteWrites); (b.R[0x58], b.R[0x00], b.R[0x13], b.R[0x0C]) = (0x90, 0x11, 0x77, 0x30);
        for (var i = 0; i < 6; i++) (b.R[IteWrites[i]], b.R[IteWrites[i + 6]]) = ((byte)(0x80 | i), (byte)(60 + i));
        (b.R[0x18], b.R[0x0D], b.R[0x19], b.R[0x0E]) = (675 >> 8, 675 & 0xFF, 0xFF, 0xFF); b.R[0x29] = 41;
        return b;
    }
    private static IBoardChip Open(int id, IEcBus b, string maker = "ASUS", string board = "PRIME") => BoardChips.Open(BoardChips.Of(id)!, b, maker, board);

    [Fact]
    public void Nuvoton_le_sem_escrever_nada()
    {
        var b = Nct(); var before = b.Copy(); var r = Open(0xD42B, b).Read();
        Assert.Equal(before, b.R);
        Assert.Equal((34.0, 1000, 0, 77, (byte)0), (r.Temps[0], r.Rpm[0], r.Rpm[1], r.Duty[0], r.Manual));
        Assert.True(double.IsNaN(r.Temps[1]));
    }

    [Theory]
    [InlineData(0xD42B, 7), InlineData(0xC911, 6), InlineData(0xC562, 5), InlineData(0x8689, 6), InlineData(0x8628, 6), InlineData(0x8728, 3)]
    public void Comanda_e_devolve_exatamente_como_a_placa_deixou(int id, int channels)
    {
        var b = id >> 8 == 0x86 || id == 0x8728 ? Ite() : Nct(); var before = b.Copy(); var chip = Open(id, b);
        Assert.Equal(channels, chip.Channels); Assert.False(chip.Proven); Assert.Null(chip.ReadOnly);
        for (var i = 0; i < channels; i++) { var held = b.Copy(); Assert.False(chip.Set(i, 200)); Assert.Equal(held, b.R); Assert.True(chip.Remember(i)); Assert.True(chip.Set(i, 200)); Assert.Equal(1 << i, chip.Manual() & 1 << i); }
        Assert.Equal((1 << channels) - 1, chip.Manual());
        // Quem devolve pode ser outro processo, que só tem a anotação do disco
        var other = Open(id, b); other.Undo = chip.Undo;
        Assert.True(other.Release((byte)((1 << channels) - 1)));
        Assert.Equal(before, b.R); Assert.Equal("", other.Undo);
    }

    [Theory]
    [InlineData(0xD42B), InlineData(0x8689)]
    public void Sem_a_anotacao_a_ventoinha_volta_ao_automatico_mesmo_assim(int id)
    {
        var b = id == 0x8689 ? Ite() : Nct(); var chip = Open(id, b); Assert.True(chip.Remember(1)); Assert.True(chip.Set(1, 90));
        var other = Open(id, b); other.Undo = "lixo 9=00 1=ZZ 1=1"; Assert.Equal("", other.Undo);
        Assert.True(other.Release(2)); Assert.Equal(0, other.Manual());
    }

    [Theory]
    [InlineData(0xD42B), InlineData(0x8628)]
    public void Ventoinha_ja_fixa_na_BIOS_nao_e_tocada(int id)
    {
        var b = id == 0x8628 ? Ite() : Nct(); b.R[id == 0x8628 ? 0x16 : 0x202] = 0x01; var before = b.Copy(); var chip = Open(id, b);
        Assert.False(chip.Remember(1)); Assert.False(chip.Set(1, 128)); Assert.Equal(before, b.R); Assert.Equal(2, chip.Manual());
    }

    [Fact]
    public void Reiniciar_com_ventoinha_emprestada_nao_escreve_por_cima_da_BIOS()
    {
        var b = Nct(); var chip = Open(0xD42B, b); chip.Remember(0); chip.Set(0, 90); var undo = chip.Undo;
        b.R[0x102] = 0x52; b.R[0x109] = 140; var before = b.Copy(); // a BIOS mudou e já manda
        var other = Open(0xD42B, b); other.Undo = undo; Assert.True(other.Release(1)); Assert.Equal(before, b.R);
    }

    [Fact]
    public void Chip_que_nao_solta_diz_que_nao_soltou_e_lembra_como_era()
    {
        var b = Nct(); var chip = Open(0xD42B, b); chip.Remember(0); chip.Set(0, 90); var undo = chip.Undo;
        b.Twist = (a, v) => a == 0x102 ? (byte)0 : v;
        Assert.False(chip.Release(1)); Assert.Equal(undo, chip.Undo);
        b.Twist = null; Assert.True(chip.Release(1)); Assert.Equal(0x40, b.R[0x102]);
    }

    [Fact]
    public void Janela_trancada_depois_de_dormir_e_aberta_de_novo_e_chip_mudo_nao_vira_numero()
    {
        var b = Nct(); var chip = Open(0xD42B, b); b.Locked = true; Assert.Equal(1000, chip.Read().Rpm[0]); Assert.Equal(1, b.Reopened);
        b.R[0x004F] = 0; Assert.Throws<InvalidDataException>(() => chip.Read()); Assert.Equal(0, b.Depth);
        b.Busy = true; Assert.Throws<TimeoutException>(() => chip.Read());
    }

    [Fact]
    public void Ite_nao_diz_a_velocidade_quando_a_placa_manda()
    {
        var b = Ite(); var r = Open(0x8689, b).Read();
        Assert.Equal((41.0, 1000, 0, false), (r.Temps[0], r.Rpm[0], r.Rpm[1], r.DutyInAuto));
        b.R[0x00] = 0; Assert.Throws<InvalidDataException>(() => Open(0x8689, b).Read());
    }

    [Fact]
    public void Cada_placa_recebe_o_mapa_certo()
    {
        var b = new Regs(); const string msi = "Micro-Star International Co., Ltd.";
        Assert.Equal((true, "nct6687d", null), (Open(0xD592, b, msi, "MAG B650 TOMAHAWK WIFI (MS-7D75)") is var a ? (a.Proven, a.Id, a.ReadOnly) : default));
        Assert.Equal(("nct6687d", false, null), Open(0xD592, b, msi, "PRO Z790-A WIFI (MS-7E07)") is var c ? (c.Id, c.Proven, c.ReadOnly) : default);
        Assert.Equal(("nct6687dr", false, null), Open(0xD592, b, msi, "MAG X870 TOMAHAWK WIFI (MS-7E51)") is var d ? (d.Id, d.Proven, d.ReadOnly) : default);
        Assert.NotNull(Open(0xC732, b, "ASRock", "Z690").ReadOnly); Assert.NotNull(Open(0xD592, b, "Intel", "NUC").ReadOnly);
        Assert.Null(BoardChips.Of(0x1234)); Assert.Null(BoardChips.Of(0x8883)); Assert.Null(BoardChips.Of(0xFFFF));
    }

    /// <summary>MSI das séries 800: as ventoinhas de gabinete têm modo, pedido e saída em outra parte do chip.</summary>
    private sealed class Ec : IEcBus
    {
        public readonly byte[] R = new byte[4096]; private long _t;
        public Ec() { R[0xCF8] = 64 | 32; R[0x180] = 0x80; }
        public bool Enter(int ms) => true; public void Leave() { } public void Pause(int ms) => _t += ms; public long Ms => _t; public byte Read(ushort a) => R[a];
        public void Write(ushort a, byte v)
        {
            if (a == 0xA01) { R[a] = v == 0x80 ? v : (byte)0; R[0xCF8] = v == 0x80 ? (byte)8 : (byte)(64 | 32); return; }
            Assert.True(a is 0xA00 or 0x80F or 0xA28 or 0xA29 or >= 0x260 and <= 0x265, $"Escrita inesperada em {a:X3}"); R[a] = v;
        }
    }
    [Fact]
    public void Series_800_da_MSI_mexem_so_no_canal_pedido()
    {
        var b = new Ec(); b.R[0x80F] = 0x03; (b.R[0x15E], b.R[0x15F], b.R[0xE05]) = (4, 0, 99);
        var chip = Open(0xD592, b, "Micro-Star International Co., Ltd.", "MPG Z890 CARBON");
        Assert.Equal((1024, (byte)99), (chip.Read().Rpm[2], chip.Read().Duty[2]));
        Assert.True(chip.Set(2, 128)); Assert.Equal((0x83, 128, 0, 0x04), (b.R[0x80F], b.R[0x265], b.R[0xA00], chip.Manual()));
        Assert.True(chip.Set(0, 100)); Assert.Equal(0x05, chip.Manual());
        Assert.True(chip.Release(0x05)); Assert.Equal((0x03, 0, 0), (b.R[0x80F], b.R[0xA00], chip.Manual()));
    }

    [Fact]
    public void Rotacao_de_notebook_so_vira_numero_quando_a_resposta_faz_sentido()
    {
        Assert.Equal(0x04030001u, LaptopRpm.LenovoAsk(0)); Assert.Equal(2400, LaptopRpm.Lenovo(2400)); Assert.Null(LaptopRpm.Lenovo(0xFFFFFFFF)); Assert.Null(LaptopRpm.Lenovo(null));
        Assert.Equal(3200, LaptopRpm.Asus(0x10020)); Assert.Null(LaptopRpm.Asus(0xFFFFFFFE)); Assert.Null(LaptopRpm.Asus(0x20)); Assert.Null(LaptopRpm.Asus(0x1FFFF));
        Assert.Equal(2500, LaptopRpm.Acer(2500UL << 8)); Assert.Null(LaptopRpm.Acer(2500UL << 8 | 1));
        Assert.Equal([4800, 0, null, 0], LaptopRpm.Msi([1, 0, 100, 0, 0, 0, 1, 0, 0])); Assert.Empty(LaptopRpm.Msi([0, 0, 100, 0, 0, 0, 1, 0, 0])); Assert.Empty(LaptopRpm.Msi(null));
        Assert.Equal([2000, 1800], LaptopRpm.Dell([0, 0xD0, 0x07, 1, 0x08, 0x07, 0xFF])); Assert.Empty(LaptopRpm.Dell([0xFF])); Assert.Empty(LaptopRpm.Dell(null));
        Assert.Equal(2560, LaptopRpm.Hp([0, 0, 10, 0])); Assert.Null(LaptopRpm.Hp([1]));
    }

    [Theory]
    [InlineData("AMD Ryzen 9 9950X 16-Core Processor", 95), InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", 95), InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", 89), InlineData("AMD Ryzen 9 7945HX3D with Radeon Graphics", 89)]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", 90), InlineData("AMD Ryzen 5 5600 6-Core Processor", 90), InlineData("AMD Ryzen 5 5600X 6-Core Processor", 95), InlineData("AMD Ryzen 7 2700X Eight-Core Processor", 95)]
    [InlineData("AMD Ryzen Threadripper PRO 3995WX 64-Cores", 90), InlineData("AMD Ryzen AI 9 HX 370", 90), InlineData("AMD Eng Sample", 90), InlineData(null, 90)]
    public void Limite_do_AMD_vem_da_pagina_do_fabricante(string? name, double c) => Assert.Equal(c, CpuLimit.Amd(name));
}
