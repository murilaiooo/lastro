using Lastro.Core.Thermal;
using Xunit;

namespace Lastro.Core.Tests;

/// <summary>Cada família de notebook contra um firmware de mentira. O que mais importa: sempre dá para devolver, até sem lembrança nenhuma do que foi pedido.</summary>
public class LaptopChipTests
{
    private sealed class Ec : IEcBus
    {
        public readonly byte[] R = new byte[256]; public readonly List<(byte Fan, byte Value)> Sent = []; public bool Busy, Deaf; public int Held;
        public Ec() { R[0x2F] = 0x84; R[0x84] = 0x10; R[0x85] = 0x0E; }
        public bool Enter(int ms) { if (Busy) return false; Held++; return true; }
        public void Leave() => Held--;
        public byte Read(ushort a) { Assert.Equal(1, Held); return R[a]; }
        public void Write(ushort a, byte v) { Assert.Equal(1, Held); if (a == 0x2F) Sent.Add(((byte)(R[0x31] & 1), v)); if (!Deaf) R[a] = v; }
        public void Pause(int ms) { }
        public long Ms => 0;
    }
    private sealed class Port : ILaptopPort
    {
        public Func<string, uint, uint, ulong?> OnAsk = (_, _, _) => null; public Func<string, byte[], byte[]?> OnTalk = (_, _) => null; public readonly List<string> Log = [];
        public ulong? Ask(string m, uint a, uint b = 0) { Log.Add($"{m} {a:X} {b:X}"); return OnAsk(m, a, b); }
        public byte[]? Talk(string m, byte[] d) { Log.Add($"{m} {Convert.ToHexString(d)}"); return OnTalk(m, d); }
        public long Ms { get; set; } = 1000;
    }

    [Theory]
    [InlineData("R19ET55W", true)] [InlineData("N2WET30W", true)] [InlineData("R1FET10W", false)] [InlineData("N1OET10W", false)] [InlineData("8FET12", false)] [InlineData("", false)] [InlineData(null, false)]
    public void ThinkPad_so_entra_quando_os_enderecos_sao_os_conhecidos(string? bios, bool known) => Assert.Equal(known, ThinkPadFan.Known(bios));

    [Fact]
    public void ThinkPad_le_comanda_e_devolve()
    {
        var ec = new Ec(); var c = new ThinkPadFan(ec, "R19ET55W");
        var r = c.Read(); Assert.Equal((3600, 0), (r.Rpm[0], r.Manual)); Assert.True(c.Remember(0)); Assert.Null(c.ReadOnly); Assert.False(c.Proven);
        Assert.True(c.Set(0, Nct6687.ToByte(50))); Assert.Equal(4, ec.R[0x2F]);
        r = c.Read(); Assert.Equal((1, Nct6687.ToByte(50), Nct6687.ToByte(50)), (r.Manual, r.Duty[0], r.Command[0])); // o degrau não vira divergência
        ec.R[0x2F] = 0x40; Assert.Equal(255, c.Read().Duty[0]);
        Assert.True(c.Release(1)); Assert.Equal(0x84, ec.R[0x2F]); Assert.Equal(0, c.Manual()); Assert.Equal(0, ec.Held);
    }

    [Fact]
    public void ThinkPad_nunca_para_a_ventoinha_e_avisa_quando_nao_obedece()
    {
        for (var v = 0; v <= 255; v++) Assert.InRange(ThinkPadFan.Level((byte)v), 1, 7);
        Assert.Equal(7, ThinkPadFan.Level(255)); Assert.Equal(1, ThinkPadFan.Level(Nct6687.ToByte(14)));
        var ec = new Ec { Deaf = true }; var c = new ThinkPadFan(ec, "R19ET55W"); Assert.False(c.Set(0, 200)); Assert.Equal(0, c.Manual());
        ec.R[0x2F] = 3; Assert.False(new ThinkPadFan(ec, "R19").Release(1));
        ec.R[0x2F] = 0xFF; Assert.Throws<InvalidDataException>(() => c.Read()); Assert.Equal(0, ec.Held);
        ec.Busy = true; Assert.Throws<TimeoutException>(() => c.Read());
    }

    [Fact]
    public void ThinkPad_com_duas_ventoinhas_manda_nas_duas_e_quem_socorre_devolve_as_duas()
    {
        var ec = new Ec(); Assert.True(new ThinkPadFan(ec, "N2CET10W").Set(0, 255)); Assert.Equal([(1, 7), (0, 7)], ec.Sent.Select(s => ((int)s.Fan, (int)s.Value)));
        ec.Sent.Clear(); Assert.True(new ThinkPadFan(ec, "N2CET10W").Release(1)); Assert.Equal([(1, 0x84), (0, 0x84)], ec.Sent.Select(s => ((int)s.Fan, (int)s.Value)));
    }

    [Fact]
    public void Lenovo_respeita_os_limites_e_so_usa_o_que_o_firmware_diz_aceitar()
    {
        uint? Can(uint k) => k == LenovoGaming.Key(1) ? 7u : k == LenovoGaming.Key(2) ? 3u : null;
        var fan = Assert.Single(LenovoGaming.Fans(Can, [1, 2, 3], [1600, 1600, 1600], [5000, 5000, 5000])); Assert.Equal(new(1, 1600, 5000), fan);
        Assert.Empty(LenovoGaming.Fans(Can, null, [1], [2])); Assert.Empty(LenovoGaming.Fans(Can, [1], [0], [0]));
        Assert.Equal((1600, 2500, 5000), (LenovoGaming.Rpm(fan, 1), LenovoGaming.Rpm(fan, 128), LenovoGaming.Rpm(fan, 255)));
        var speed = 0u; var p = new Port { OnAsk = (m, a, b) => m == "SetFeatureValue" ? (speed = b) * 0 + 1 : 2400 }; var c = new LenovoGaming(p, [fan]);
        Assert.Equal((0, 2400), (c.Read().Manual, c.Read().Rpm[0])); Assert.True(c.Set(0, 255)); Assert.Equal((5000u, (byte)1), (speed, c.Read().Manual));
        speed = 0; p.Ms += 40_000; c.Read(); Assert.Equal(5000u, speed); // trocar o modo pelo teclado apaga: pede de novo
        Assert.True(c.Release(1)); Assert.Equal((0u, (byte)0), (speed, c.Manual())); p.Log.Clear(); Assert.True(new LenovoGaming(p, [fan]).Release(1)); Assert.Contains("SetFeatureValue 4030001 0", p.Log);
        p.OnAsk = (_, _, _) => null; Assert.False(c.Set(0, 100)); Assert.Equal(0, c.Manual());
    }

    [Fact]
    public void Asus_manda_a_curva_com_a_subida_de_seguranca_e_devolve_o_modo_que_estava()
    {
        var f = AsusGaming.Flat(Nct6687.ToByte(40)); Assert.Equal(16, f.Length); Assert.Equal([40, 40, 40, 40, 40, 40, 80, 100], f[8..].Select(b => (int)b));
        for (var v = 0; v < 256; v++) { var x = AsusGaming.Flat((byte)v); Assert.True(x[8] >= 1 && x[15] == 100); for (var i = 9; i < 16; i++) Assert.True(x[i] >= x[i - 1]); }
        byte mode = 1; byte[] stock = [30, 40, 50, 60, 70, 80, 90, 100, 1, 5, 10, 20, 35, 55, 65, 75]; var curves = new Dictionary<uint, byte[]>();
        var p = new Port();
        p.OnAsk = (m, a, _) => m == "DSTS" ? a == AsusGaming.Mode ? 0x10000u | mode : a is 0x00110013 or 0x00110014 ? 0x10018 : 0xFFFFFFFE : null;
        p.OnTalk = (m, d) => { var id = BitConverter.ToUInt32(d); if (m == "DSTS") return id is 0x00110024 or 0x00110025 ? stock : new byte[16]; if (id == AsusGaming.Mode) { mode = d[4]; curves.Clear(); } else curves[id] = d[4..]; return [1, 0, 0, 0]; };
        Assert.Equal([0, 1], AsusGaming.Fans(p)); var c = new AsusGaming(p, [0, 1]);
        Assert.True(c.Remember(0)); Assert.Equal("01", c.Undo); Assert.True(c.Set(0, 200)); Assert.True(c.Set(1, 200)); Assert.Equal(2, curves.Count); Assert.Equal(3, c.Read().Manual); Assert.Equal(2400, c.Read().Rpm[1]);
        Assert.True(c.Release(1)); Assert.Equal([0x00110025u], curves.Keys); Assert.Equal(2, c.Manual()); // a outra continua
        mode = 2; curves.Clear(); p.Ms += 6000; c.Read(); Assert.Single(curves); Assert.Equal("02", c.Undo); // a pessoa trocou o modo: a curva volta e o modo dela fica
        var rescue = new AsusGaming(p, [0, 1]) { Undo = "02" }; Assert.True(rescue.Release(3)); Assert.Empty(curves); Assert.Equal(2, mode);
        p.OnAsk = (_, _, _) => 0xFFFFFFFE; Assert.Empty(AsusGaming.Fans(p));
    }

    [Fact]
    public void Acer_troca_o_modo_confere_e_devolve()
    {
        uint cpu = 1, gpu = 1, speed = 0; var p = new Port();
        p.OnAsk = (m, a, _) =>
        {
            switch (m)
            {
                case "GetGamingSysInfo": return 2500u << 8;
                case "GetGamingFanBehavior": return cpu << 8 | gpu << 14;
                case "SetGamingFanBehavior": if ((a & 1) != 0) cpu = a >> 16 & 3; if ((a & 8) != 0) gpu = a >> 22 & 3; return 0;
                case "SetGamingFanSpeed": speed = a >> 8; return 0;
                case "GetGamingFanSpeed": return speed << 8;
                default: return null;
            }
        };
        Assert.True(AcerGaming.Known(p)); var c = new AcerGaming(p); Assert.True(c.Remember(0)); Assert.Equal(0, c.Manual());
        Assert.True(c.Set(0, Nct6687.ToByte(60))); Assert.Equal((3u, 1u, 60u), (cpu, gpu, speed)); var r = c.Read(); Assert.Equal((1, Nct6687.ToByte(60), 2500), (r.Manual, r.Duty[0], r.Rpm[0]));
        Assert.True(new AcerGaming(p).Release(3)); Assert.Equal((1u, 1u), (cpu, gpu));
        cpu = 2; Assert.Equal((1, 255), (c.Manual(), c.Read().Duty[0])); p.OnAsk = (_, _, _) => 1; Assert.False(AcerGaming.Known(p));
    }

    [Fact]
    public void Hp_repete_o_pedido_antes_de_o_firmware_esquecer()
    {
        Assert.True(HpGaming.Known("8BAA")); Assert.False(HpGaming.Known("8A3D")); Assert.False(HpGaming.Known(null));
        Assert.Equal((20, 55), HpGaming.Range([3, 0, 20, 22, 1, 40, 43, 2, 55, 58, 3, 0, 0, 0])); Assert.Null(HpGaming.Range([0, 0, 0, 0, 0])); Assert.Null(HpGaming.Range(null));
        byte[] set = []; var p = new Port { OnTalk = (m, d) => { if (m == "2E") set = d; return m switch { "2F" => [3, 0, 20, 22, 1, 55, 58, 3, 0, 0, 0], "2D" => [24, 26, 0, 0], _ => [] }; } };
        var c = HpGaming.Open(p)!; Assert.Equal([2400, 2600], c.Read().Rpm); Assert.True(c.Set(0, 255)); Assert.Equal([55, 0], set.Select(b => (int)b)); Assert.True(c.Set(1, 10)); Assert.Equal([55, 20], set.Select(b => (int)b));
        set = []; c.Read(); Assert.Empty(set); p.Ms += 61_000; c.Read(); Assert.Equal([55, 20], set.Select(b => (int)b));
        Assert.True(c.Release(3)); Assert.Equal([0, 0], set.Select(b => (int)b)); set = [9]; p.Ms += 90_000; c.Read(); Assert.Equal([9], set.Select(b => (int)b)); // devolvida, não insiste
        p.OnTalk = (_, _) => null; Assert.Null(HpGaming.Open(p)); Assert.False(c.Release(1));
    }

    [Fact]
    public void Alienware_so_reforca_e_devolve_com_reforco_zero()
    {
        var boost = new byte[256]; var p = new Port();
        p.OnAsk = (m, a, _) => (m, a & 0xFF) switch { ("Thermal_Information", 2) => 0x0402, ("Thermal_Information", 3) => 0x32 + (a >> 8), ("Thermal_Information", 5) => 2100, ("Thermal_Information", 0x0C) => boost[a >> 8 & 0xFF], ("Thermal_Control", 2) => (boost[a >> 8 & 0xFF] = (byte)(a >> 16)) * 0u, _ => 0xFFFFFFFF };
        Assert.Equal([0x32, 0x33], DellGaming.Fans(p).Select(b => (int)b)); var c = new DellGaming(p, [0x32, 0x33]); Assert.Equal(["Processador", "Placa de vídeo"], c.FanNames);
        Assert.Equal(0, c.Manual()); Assert.True(c.Set(1, 128)); Assert.Equal((0, 128), (boost[0x32], boost[0x33])); Assert.Equal((2, 128), (c.Read().Manual, c.Read().Duty[1]));
        Assert.True(new DellGaming(p, [0x32, 0x33]).Release(3)); Assert.Equal(0, boost[0x33]); p.OnAsk = (_, _, _) => 0xFFFFFFFF; Assert.Empty(DellGaming.Fans(p));
        Assert.Equal(["Processador", "Processador 2"], new DellGaming(p, [0x32, 0x3B]).FanNames);
    }

    [Fact]
    public void Dell_em_degraus_so_nos_modelos_conhecidos()
    {
        Assert.True(DellSteps.Known("Latitude 7320 ")); Assert.False(DellSteps.Known("Latitude 7330")); Assert.False(DellSteps.Known(null));
        uint state = 1, auto = 1; var p = new Port();
        p.OnAsk = (_, c, b) => { switch (c) { case 0x02A3: return b == 0 ? 90u : 0xFFFF; case 0x00A3: return state; case 0x04A3: return b >> 8 <= 2 ? 80u : 0xFFFF; case 0x30A3: auto = 0; return 0; case 0x31A3: auto = 1; return 0; case 0x01A3: state = b >> 8; return 0; default: return 0xFFFF; } };
        var c = DellSteps.Open(p, "Latitude 7320")!; Assert.Equal(2700, c.Read().Rpm[0]); Assert.Equal(1, c.Channels);
        Assert.True(c.Set(0, 200)); Assert.Equal((2u, 0u, (byte)200), (state, auto, c.Read().Duty[0])); Assert.True(c.Set(0, 60)); Assert.Equal(1u, state);
        Assert.True(new DellSteps(p, 0x31A3, [0], [2], 30).Release(1)); Assert.Equal(1u, auto); p.OnAsk = (_, _, _) => null; Assert.Null(DellSteps.Open(p, "Latitude 7320"));
    }

    [Fact]
    public void Msi_guarda_a_tabela_de_fabrica_e_repoe_inteira()
    {
        byte[] Stock(byte last) { var b = new byte[32]; new byte[] { 1, 0, 40, 48, 60, 70, last }.CopyTo(b, 0); return b; }
        byte flags = 0x05; var t = new[] { Stock(75), Stock(80) }; var fan = new byte[32]; (fan[0], fan[2], fan[4]) = (1, 200, 160); var p = new Port();
        p.OnTalk = (m, d) =>
        {
            var ok = new byte[32]; ok[0] = 1;
            switch (m)
            {
                case "Get_WMI": ok[1] = 2; return ok;
                case "Get_AP": ok[1] = flags; return ok;
                case "Set_AP": flags = d[1]; return ok;
                case "Get_Fan": if (d[0] == 0) return fan; var r = (byte[])t[d[0] - 1].Clone(); r[0] = 1; return r;
                case "Set_Fan": t[d[0] - 1] = (byte[])d.Clone(); return ok;
                default: return null;
            }
        };
        Assert.True(MsiLaptop.Known(p)); var c = new MsiLaptop(p); Assert.Equal([2400, 3000], c.Read().Rpm); Assert.True(c.Remember(0)); var undo = c.Undo;
        Assert.True(c.Set(0, Nct6687.ToByte(30))); Assert.Equal([30, 30, 30, 30, 30, 75], t[0][1..7].Select(b => (int)b)); Assert.Equal((0x85, 1), (flags, c.Manual()));
        // O programa caiu: quem socorre só tem o papel
        var rescue = new MsiLaptop(p) { Undo = undo }; Assert.True(rescue.Release(3)); Assert.Equal(0x05, flags); Assert.Equal([0, 40, 48, 60, 70, 75], t[0][1..7].Select(b => (int)b)); Assert.Equal(0, rescue.Manual());
        flags = 0x85; Assert.False(new MsiLaptop(p).Remember(0)); // outra pessoa já mandava: não é tabela de fábrica
        var none = new MsiLaptop(p) { Undo = "lixo" }; Assert.Equal("", none.Undo); Assert.True(none.Release(3)); Assert.Equal(0x05, flags);
    }

    private const string Cpu = "lhm:/amdcpu/0/temperature/2", Gpu = "nvml:aa/temperature/0", Fan = "lhm:/lpc/laptop-thinkpad/control/0";
    private static Inventory Book(bool gpu) => new(1, [new(Cpu, SensorKind.Temperature, "s", "h", "Processador", 1000, 95), .. gpu ? new[] { new SensorDescriptor(Gpu, SensorKind.Temperature, "s", "h", "Núcleo", 1000, 87) } : [], new("f", SensorKind.Rpm, "s", "h", "Ventoinha", 1000)], [new(Fan, "s", "h", "Ventoinha", "f", 14, 100, false, true, null, "p", false)]);
    private sealed class Pen : IControlWriter { public double? Pct; public WriteOutcome Set(string c, double p, int ms) { Pct = p; return WriteOutcome.Done; } public bool Release(string c) { Pct = null; return true; } }

    [Fact]
    public void Placa_de_video_dormindo_nao_tira_a_ventoinha_do_Lastro()
    {
        Assert.True(SensorGroup.Laptop(Fan)); Assert.False(SensorGroup.Laptop("lhm:/lpc/nct6687d/control/0"));
        var inv = Book(true); var p = Starter.Make(inv, StarterKind.Standard, "x", _ => (null, 4500))!; Assert.Equal(14, p.Channels[0].MinPct); // rápida por ser pequena, não por ser bomba
        var pen = new Pen(); var e = new ControlEngine(pen); long now = 1000; e.SetInventory(inv, now, _ => null); e.Activate(p, now);
        for (var i = 1; i <= 60; i++)
        {
            now += 1000; var s = new Dictionary<string, SensorReading> { [Cpu] = new(Cpu, 70_000, Quality.Good, now), [Gpu] = new(Gpu, null, Quality.Asleep, now), ["f"] = new("f", (long)((pen.Pct ?? 30) * 45), Quality.Good, now) };
            e.Tick(new(i, 1, now, s, new Dictionary<string, ControlReading> { [Fan] = new(Fan, pen.Pct, pen.Pct is null ? ControlOwner.Firmware : ControlOwner.Lastro, Quality.Good, now) }), now, _ => default);
        }
        Assert.Equal(ChannelState.Curve, e.Channels[0].State); Assert.InRange(pen.Pct!.Value, 30, 65);
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public void Padrao_de_notebook_e_quieto_frio_e_cheio_antes_do_limite(bool gpu)
    {
        var p = Starter.Make(Book(gpu), StarterKind.Standard, "x")!; var g = p.Nodes.OfType<GraphCurve>().First(n => n.From == Cpu); Assert.Equal((50, 14), (g.Points[0].C, g.Points[0].Y)); Assert.Equal((90, 100), (g.Points[^1].C, g.Points[^1].Y));
        Assert.DoesNotContain(p.Check(Book(gpu), new HashSet<string>()), i => i.Fatal);
    }
}
