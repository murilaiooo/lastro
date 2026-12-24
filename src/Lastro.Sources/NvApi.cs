using System.Runtime.InteropServices;

namespace Lastro.Sources;

/// <summary>
/// Temperatura da memória das placas RTX 40 e 50. A NVML não informa este número, só a NVAPI, por uma função que a NVIDIA não documenta.
/// Falhou, some só esta leitura.
/// </summary>
internal sealed unsafe class NvMemoryTemperature
{
    private readonly delegate* unmanaged[Cdecl]<nint, Block*, int> _read;
    private readonly nint _gpu; private readonly uint _mask; private readonly int _at;
    private struct Block { public uint Version, Mask; public fixed int Reserved[8]; public fixed int Values[32]; }

    private NvMemoryTemperature(delegate* unmanaged[Cdecl]<nint, Block*, int> read, nint gpu, int at)
    {
        _read = read; _gpu = gpu; _at = at;
        // A máscara certa é a maior que a placa ainda aceita
        for (var bit = 1; bit < 32; bit++) { if (Ask((1u << bit) - 1) is null) break; _mask = (1u << bit) - 1; }
    }

    /// <param name="name">Nome da placa, que diz a geração.</param>
    public static NvMemoryTemperature? Open(string name)
    {
        var at = name.Contains("RTX 50", StringComparison.Ordinal) ? 2 : name.Contains("RTX 40", StringComparison.Ordinal) ? 7 : 0;
        if (at == 0 || !NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"), out var lib) || !NativeLibrary.TryGetExport(lib, "nvapi_QueryInterface", out var q)) return null;
        var find = (delegate* unmanaged[Cdecl]<uint, nint>)q;
        var start = (delegate* unmanaged[Cdecl]<int>)find(0x0150E828);
        var list = (delegate* unmanaged[Cdecl]<nint*, int*, int>)find(0xE5AC921F);
        var read = (delegate* unmanaged[Cdecl]<nint, Block*, int>)find(0x65FE3AAD);
        if (start is null || list is null || read is null || start() != 0) return null;
        var gpus = stackalloc nint[64]; int n;
        // Com duas placas NVIDIA não dá para saber qual é qual por aqui
        if (list(gpus, &n) != 0 || n != 1) return null;
        var o = new NvMemoryTemperature(read, gpus[0], at);
        return o.Read() is null ? null : o;
    }

    private int? Ask(uint mask)
    {
        var b = new Block { Version = (uint)sizeof(Block) | 2u << 16, Mask = mask };
        return _read(_gpu, &b) == 0 ? b.Values[_at] : null;
    }
    public double? Read() => _mask != 0 && Ask(_mask) is { } v && v / 256.0 is > 5 and < 130 and var c ? c : null;
}
