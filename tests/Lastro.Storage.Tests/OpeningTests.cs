using Lastro.Core.Thermal;
using Lastro.Service;

namespace Lastro.Storage.Tests;

/// <summary>Na partida, o componente de sensores responde antes de achar as peças. O serviço não pode guardar essa lista vazia por um minuto.</summary>
public sealed class OpeningTests
{
    private sealed class Late(int empty) : IThermalProvider
    {
        private readonly FakeBoard _board = new(); private int _asked;
        public string Name => "Atrasada";
        public string? WhyNoWrite => null;
        public Inventory Discover() => ++_asked <= empty ? Inventory.Empty : _board.Discover();
        public (IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls) Read(long nowMs) => _asked <= empty ? ([], []) : _board.Read(nowMs);
        public void Dispose() { }
    }

    [Fact]
    public async Task PecasQueChegamDepoisAparecemEmSegundos()
    {
        var dir = Directory.CreateTempSubdirectory("lastro-partida").FullName;
        try
        {
            using var host = new ThermalHost([("Atrasada", () => new Late(2))], dir, () => Environment.TickCount64, true);
            host.Start([], []); host.Watched();
            for (var i = 0; i < 100 && host.Now.Inv.Controls.Count == 0; i++) await Task.Delay(100);
            Assert.NotEmpty(host.Now.Inv.Controls);
        }
        finally { Directory.Delete(dir, true); }
    }
}
