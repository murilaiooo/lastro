using System.Threading.Channels;
using Lastro.Contracts;
using Lastro.Core.Thermal;
using Xunit;

namespace Lastro.Storage.Tests;

/// <summary>Receptor e aparelhos de mentira, que respondem como o HID++ 2.0 documenta. Nenhum MX de verdade passou por aqui.</summary>
public class LogitechTests
{
    private sealed record Toy(string Name, byte Type, int Battery, byte[] Status) { public bool Awake = true; public byte As; }
    private sealed class FakePort(Dictionary<byte, Toy> toys) : Stream
    {
        private readonly Channel<byte[]> _out = System.Threading.Channels.Channel.CreateUnbounded<byte[]>(); public readonly List<byte> Asked = [];
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> q, CancellationToken ct = default)
        {
            var b = q.ToArray(); Assert.Equal((20, 0x11), (b.Length, b[0])); Asked.Add(b[1]);
            _out.Writer.TryWrite([0x11, b[1], 9, 0, 1, .. new byte[15]]); // aviso de outra conversa no meio
            if (!toys.TryGetValue(b[1], out var t) || !t.Awake) return default; // o erro do receptor sai por outra porta: aqui é silêncio
            var a = new byte[20]; (a[0], a[1], a[2], a[3]) = (0x11, t.As == 0 ? b[1] : (byte)(t.As - 1), b[2], b[3]);
            switch (b[2], b[3] >> 4)
            {
                case (0, 0): var code = b[4] << 8 | b[5]; a[4] = (byte)(code == t.Battery ? 8 : code == 5 ? 3 : 0); break;
                case (3, 0): a[4] = (byte)t.Name.Length; break;
                case (3, 1): System.Text.Encoding.ASCII.GetBytes(t.Name).Skip(b[4]).Take(16).ToArray().CopyTo(a, 4); break;
                case (3, 2): a[4] = t.Type; break;
                case (8, var f) when f == (t.Battery == 0x1004 ? 1 : 0): t.Status.CopyTo(a, 4); break;
                default: (a[2], a[3], a[4], a[5]) = (0xFF, b[2], b[3], 7); break;
            }
            _out.Writer.TryWrite(a); return default;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> to, CancellationToken ct = default) { var b = await _out.Reader.ReadAsync(ct); b.CopyTo(to); return b.Length; }
        public override bool CanRead => true; public override bool CanWrite => true; public override bool CanSeek => false; public override long Length => 0; public override long Position { get; set; }
        public override void Flush() { } public override int Read(byte[] b, int o, int n) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int n) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin s) => 0; public override void SetLength(long v) { }
    }

    private const string Ble = @"\\?\hid#{00001812-0000-1000-8000-00805f9b34fb}_dev_vid&02046d_pid&b35b_rev&0012_d1a2b3c4d5e6&col05#a&33c6b2e8&0&0004#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string Old = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002046d_pid&b013&col03#8&2a1b&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string Bolt = @"\\?\hid#vid_046d&pid_c548&mi_02&col02#8&1f&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}", Unifying = @"\\?\hid#vid_046d&pid_c52b&mi_02&col02#8&1f&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";

    [Fact]
    public void Acha_a_porta_no_Bluetooth_no_receptor_e_no_cabo()
    {
        Assert.All([Ble, Old, Bolt, Unifying], p => Assert.True(HidPp.Ours(p))); Assert.False(HidPp.Ours(@"\\?\hid#vid_1532&pid_00b7&mi_00"));
        Assert.Equal([0xFF], HidPp.Slots(Ble)); Assert.Equal([0xFF], HidPp.Slots(Old)); Assert.Equal([1, 2, 3, 4, 5, 6], HidPp.Slots(Bolt)); Assert.Equal([1, 2, 3, 4, 5, 6], HidPp.Slots(Unifying)); Assert.Equal(7, HidPp.Slots(@"\\?\hid#vid_046d&pid_4082&mi_02&col02#8").Length);
        Assert.Equal(@"hid\{00001812-0000-1000-8000-00805f9b34fb}_dev_vid&02046d_pid&b35b_rev&0012_d1a2b3c4d5e6&col05\a&33c6b2e8&0&0004", HidPp.Instance(Ble));
    }

    [Theory] [InlineData(0)] [InlineData(1)]
    public void Bluetooth_responde_como_FF_ou_como_00(byte with)
    {
        using var t = new HidPpTalk(new FakePort(new() { [0xFF] = new("MX Keys", 0, 0x1004, [85, 8, 0]) { As = with } }), 80);
        var f = Assert.Single(t.Find(HidPp.Slots(Ble))); Assert.Equal(("MX Keys", "teclado"), (f.Name, f.Kind)); Assert.Equal((85, "cheia", false), t.Battery(f));
    }

    [Theory] [InlineData(0x1004)] [InlineData(0x1000)]
    public void Receptor_com_mouse_e_teclado_e_quem_dormia_aparece_depois(int battery)
    {
        var keys = new Toy("MX Keys for Business", 0, battery, [60, 4, 0]) { Awake = false }; var port = new FakePort(new() { [1] = new("MX Master 3S", 3, battery, [40, 4, 0]), [2] = keys });
        using var t = new HidPpTalk(port, 80); var slots = HidPp.Slots(Bolt);
        var f = Assert.Single(t.Find(slots)); Assert.Equal((1, "MX Master 3S", "mouse"), (f.Device, f.Name, f.Kind)); Assert.Equal(40, t.Battery(f)!.Value.Percent); Assert.DoesNotContain((byte)0xFF, port.Asked);
        keys.Awake = true; f = Assert.Single(t.Find([.. slots.Except([(byte)1])])); Assert.Equal((2, "MX Keys for Business", "teclado"), (f.Device, f.Name, f.Kind)); Assert.Equal(60, t.Battery(f)!.Value.Percent);
    }

    [Fact]
    public void Carregando_sem_numero_nao_inventa_e_cheio_diz_cem()
    {
        var toy = new Toy("MX Keys", 0, 0x1000, [0, 0, 1]); using var t = new HidPpTalk(new FakePort(new() { [0xFF] = toy }), 80); var f = Assert.Single(t.Find([0xFF]));
        Assert.Equal((null, null, true), t.Battery(f)); toy.Status[2] = 3; Assert.Equal((100, null, true), t.Battery(f)); toy.Status[2] = 0; Assert.Null(t.Battery(f));
    }

    [Fact]
    public void O_mesmo_aparelho_no_Windows_e_no_Lastro_fica_um_so()
    {
        WirelessBattery W(string id, string name, string kind, int? pct, int age = 0) => new(id, name, kind, pct, null, false, age);
        var l = Wireless.Join([W("bt1", "Meu teclado", "mouse", 70), W("bt2", "Fone", "fone", 30)], [W("bt1", "MX Keys", "teclado", 72), W("lg9", "MX Master 3S", "mouse", 50)]);
        Assert.Equal(["Meu teclado teclado 72", "Fone fone 30", "MX Master 3S mouse 50"], l.Select(b => $"{b.Name} {b.Kind} {b.Percent}"));
        Assert.Equal(70, Assert.Single(Wireless.Join([W("bt1", "a", "teclado", 70)], [W("bt1", "b", "teclado", 72, 9)])).Percent); Assert.Equal(72, Assert.Single(Wireless.Join([W("bt1", "a", "teclado", null)], [W("bt1", "b", "teclado", 72)])).Percent);
    }

    [Theory]
    [InlineData(0x5A020C, "{0000111F-0000", "MEDIA", "iPhone", null)] [InlineData(null, "{0000111F-0000", "MEDIA", "Galaxy", null)] [InlineData(null, "{0000110A-0000", "MEDIA", "Celular", null)] [InlineData(null, "{0000180F-0000", "", "Relógio", null)]
    [InlineData(0x1F0704, "{0000180F-0000", "", "Watch", null)] [InlineData(0x2A010C, "{0000110A-0000", "MEDIA", "Notebook", null)] [InlineData(0x240404, "{0000111E-0000", "MEDIA", "WH-1000XM5", "fone")] [InlineData(null, "{0000110B-0000", "MEDIA", "Buds", "fone")]
    [InlineData(null, @"HID\{00001812-0000", "Mouse,Keyboard", "MX Master 3S", "mouse")] [InlineData(null, @"HID\{00001812-0000", "Keyboard,Mouse", "MX Keys", "teclado")] [InlineData(null, @"HID\{00001812-0000", "Keyboard", "K380", "teclado")] [InlineData(null, @"HID\{00001812-0000", "HIDClass", "Caneta", "outro")]
    public void So_entrada_e_som_entram_na_lista(int? sort, string id, string classes, string name, string? kind) =>
        Assert.Equal(kind, Wireless.Kind([id.StartsWith("HID") ? id : @"BTHENUM\" + id], [], classes.Split(','), name, sort));

    private static SensorRow S(string key, string name, double? v, Quality why = Quality.Good, long age = 1000) => new(1, key, SensorKind.Temperature, "", "", name, null, false, false, v, why, age, 3000, true);
    private static ThermalLive H(params SensorRow[] s) => new(1, 1, 0, s, [], null, false, null, [], [], []);
    [Fact]
    public void Overlay_mostra_a_mesma_temperatura_das_telas()
    {
        SensorRow amd = S("lhm:/amdcpu/0/temperature/2", "Processador (Tctl)", 71), intel = S("lastro:/intelcpu/0/temperature/0", "Processador", 66), board = S("lhm:/lpc/nct6687d/temperature/0", Nct6687.CpuName, 64);
        string Cpu(ThermalLive h, bool f = false) => Assert.Single(OverlayText.Rows(new(true, 1, "Jogo", 60, 50, 16, [], null, null, 1), null, new(Items: ["cputemp"]), h, f)).Value;
        Assert.Equal("71 °C", Cpu(H(board, amd))); Assert.Equal("66 °C", Cpu(H(intel))); Assert.Equal("160 °F", Cpu(H(amd), true));
        Assert.Equal("71 °C", Cpu(H(amd with { AgeMs = 8000 }))); Assert.Equal("-", Cpu(H(amd with { AgeMs = 9500 }))); // o prazo do serviço é 9 s
        var lost = amd with { Value = null, Why = Quality.Timeout }; Assert.Equal("64 °C", Cpu(H(lost, board))); Assert.Equal("64 °C", Cpu(H(board))); Assert.True(OverlayText.HasCpu(H(board))); Assert.Equal("-", Cpu(H(lost)));
        Assert.False(OverlayText.Replaces(H(lost), H(amd), 3000)); Assert.True(OverlayText.Replaces(H(lost), H(amd), 6500)); Assert.True(OverlayText.Replaces(H(amd), H(intel), 100)); Assert.True(OverlayText.Replaces(H(lost), null, 0));
    }
}
