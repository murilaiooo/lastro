using Lastro.Core.Thermal;
using Xunit;

namespace Lastro.Core.Tests;

public sealed class ThermalCandidateTests
{
    [Fact]
    public void Ajuste_proporcional_preserva_ausencia_e_o_formato_anterior()
    {
        var p = new ThermalProfile("p", "Ajustes", [new OffsetSensor("a", "Fixo", "cpu", -10), new OffsetSensor("b", "Proporcional", "cpu", -10, true)], []);
        var runner = new CurveRunner(p);
        var set = runner.Run(1, _ => new(70), _ => Value.None(""), (_, _) => Value.None(""));
        Assert.Equal(60, set["a"].V);
        Assert.Equal(63, set["b"].V);
        Assert.Equal("Fonte ausente", runner.Run(2, _ => Value.None("Fonte ausente"), _ => Value.None(""), (_, _) => Value.None(""))["b"].Why);
    }

    [Fact]
    public void Pareamento_exige_resposta_nos_dois_sentidos_e_devolve()
    {
        var writer = new Writer();
        var test = new PairingProbe(TestControl, writer, [new("rpm-a", SensorKind.Rpm, "fake", "Placa", "A", 1000), new("rpm-b", SensorKind.Rpm, "fake", "Placa", "B", 1000)]);
        for (var now = 1000; test.Running && now <= 40_000; now += 1000)
        {
            var (a, b) = writer.Last > 80 ? (1500, 1000 + now / 25) : (1100, 1000 + now / 25);
            test.Tick(now, new Dictionary<string, SensorReading> { ["rpm-a"] = new("rpm-a", a, Quality.Good, now), ["rpm-b"] = new("rpm-b", b, Quality.Good, now) }, 40);
        }
        Assert.Equal("rpm-a", Assert.Single(test.Result!.Candidates).Key);
        Assert.True(writer.Released);
    }

    [Fact]
    public void Pareamento_interrompe_em_temperatura_critica_sem_sugerir_um_sensor()
    {
        var writer = new Writer();
        var test = new PairingProbe(TestControl, writer, [new("rpm-a", SensorKind.Rpm, "fake", "Placa", "A", 1000)]);
        test.Tick(1000, new Dictionary<string, SensorReading>(), 40);
        test.Tick(2000, new Dictionary<string, SensorReading>(), 82);
        Assert.False(test.Running);
        Assert.Null(test.Result);
        Assert.True(writer.Released);
    }

    [Fact]
    public void Uma_amostra_repetida_nao_confirma_um_patamar_de_calibracao()
    {
        var writer = new Writer();
        var cal = new Calibrator(TestControl, writer, 1000, rpmSensor: "rpm-a");
        for (var at = 1000; at <= 14_000 && cal.Running; at += 1000)
            cal.Tick(at, 1400, 40, rpmAt: 4000);
        Assert.Equal(CalibrationPhase.Aborted, cal.Phase);
        Assert.Null(cal.Result);
        Assert.True(writer.Released);
    }

    private static ControlDescriptor TestControl => new("fan", "fake", "Placa", "Gabinete", null, 20, 100, false, false, null, "test");

    private sealed class Writer : IControlWriter
    {
        public double Last { get; private set; }
        public bool Released { get; private set; }
        public WriteOutcome Set(string control, double pct, int leaseMs) { Last = pct; return WriteOutcome.Done; }
        public bool Release(string control) { Released = true; return true; }
    }
}
