using System.Text;
using Lastro.Core.Thermal;

namespace Lastro.Contracts;

/// <summary>O que o PC tem, sem nada que identifique a pessoa ou a máquina.</summary>
/// <param name="Gpus">Nome e versão do driver.</param>
/// <param name="GpuC">Temperatura que o Windows informa da placa de vídeo. É por ela que se lê uma placa integrada, que não tem sensor próprio na lista.</param>
public sealed record CompatFacts(string App, string Windows, string Cpu, string? Maker, string? Model, string? Bios, (string Name, string? Driver)[] Gpus, int Nvme, int Sata, bool Driver, bool Lights, double? GpuC = null);

/// <summary>
/// Relatório para quem quer contar no GitHub como o Lastro se saiu no próprio PC. A pessoa lê antes de copiar, e nada é enviado daqui.
/// Ficam de fora nome da conta, nome do PC, pastas, números de série, chaves, rede, programas, perfis e os nomes que a pessoa deu.
/// </summary>
public static class CompatReport
{
    private static readonly (string Group, string Name)[] Groups = [("cpu", "processador"), ("gpu", "placa de vídeo"), ("nvme", "discos"), ("board", "placa-mãe e outros")];

    public static string Write(CompatFacts f, ThermalLive? h)
    {
        var b = new StringBuilder();
        void Line(string name, string? value) => b.Append("- ").Append(name).Append(": ").Append(Clean(value) is { Length: > 0 } v ? v : "não informado").Append('\n');
        b.Append("### Relatório de compatibilidade do Lastro\n\n");
        Line("Lastro", f.App); Line("Windows", f.Windows); Line("Processador", f.Cpu); Line("Placa-mãe", $"{f.Maker} {f.Model}"); Line("BIOS", f.Bios);
        foreach (var g in f.Gpus) Line("Placa de vídeo", g.Driver is { } d ? $"{g.Name}, driver {d}" : g.Name);
        Line("Discos", $"{f.Nvme} NVMe, {f.Sata} SATA"); Line("Driver PawnIO", f.Driver ? "instalado" : "não instalado"); Line("Luzes da placa-mãe", f.Lights ? "controlador conhecido" : "sem controlador conhecido");
        if (h is null) { b.Append("\nO gravador do Lastro não respondeu.\n"); return b.ToString(); }
        if (h.Simulated) b.Append("\nPlaca simulada: o que vem abaixo não é deste PC.\n");
        b.Append("\n**Temperaturas lidas**\n\n");
        foreach (var (group, name) in Groups)
        {
            var all = h.Sensors.Where(s => s.Kind == SensorKind.Temperature && s.Present && SensorGroup.Of(s.Key) == group).ToArray();
            Line(name, all.Length == 0 ? (group == "gpu" && f.GpuC is not null ? "lida pelo Windows" : "nenhuma") : $"{all.Count(s => s.Value is not null)} de {all.Length} com leitura");
        }
        b.Append("\n**Ventoinhas**\n\n");
        if (h.Controls.Length == 0) b.Append("- nenhuma que aceite comando\n");
        foreach (var c in h.Controls) Line(c.Name, $"{(c.RpmNow is { } r ? $"{r:0} RPM" : "sem medidor de rotação")}, {(c.Blocked is { } why ? "só leitura (" + why + ")" : c.Proven ? "aceita comando" : c.Mode is ChannelState.Curve or ChannelState.Manual && c.Note is null ? "obedece ao Lastro" : "ainda não conferida (" + (c.Note ?? "sem comando agora") + ")")}");
        foreach (var s in h.Sensors.Where(s => s is { Kind: SensorKind.Rpm, Present: true } && h.Controls.All(c => c.Rpm != s.Key))) Line(s.Name, $"{(s.Value is { } r ? $"{r:0} RPM" : "sem leitura agora")}, só leitura");
        if (h.Control is { } no) Line("Comando", no);
        b.Append("\n**Fontes**\n\n");
        foreach (var s in h.Sources) Line(s.Name, s.Ok ? (s.Detail == "Lendo" ? "lendo" : s.Detail) : "não abriu (" + s.Detail + ")");
        return b.ToString();
    }

    /// <summary>Uma mensagem de erro pode trazer pasta, conta ou endereço. Some a palavra inteira.</summary>
    private static string Clean(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w =>
        w.Contains('\\') || w.Contains('@') || w.Contains("://", StringComparison.Ordinal) || w.StartsWith("S-1-", StringComparison.Ordinal) || Guid.TryParse(w.Trim('{', '}', '.', ',', '(', ')'), out _) ? "[removido]" : w));
}
