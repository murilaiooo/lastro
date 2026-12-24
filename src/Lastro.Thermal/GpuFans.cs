using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Lastro.Core.Thermal;

namespace Lastro.Thermal;

/// <summary>
/// Ventoinhas NVIDIA pela NVML, a biblioteca oficial do driver. Mudar a velocidade exige administrador.
/// Pedir zero não força parada: devolve à política automática da placa, que decide quando parar. É o "repouso automático".
/// </summary>
internal sealed partial class GpuFans : IDisposable
{
    internal sealed record Fan(nint Dev, uint Index, string Key, string Card, string Name, string Rpm, string Print, double Min, double Max);
    public Fan[] Fans { get; }
    /// <summary>O que o Lastro pediu a cada uma. Nulo: não está conosco. Zero: conosco, em repouso automático.</summary>
    private readonly int?[] _wrote;

    public GpuFans()
    {
        Check(nvmlInit_v2());
        var fans = new List<Fan>();
        Check(nvmlDeviceGetCount_v2(out var cards));
        var b = new byte[96];
        for (uint i = 0; i < cards && fans.Count < 8; i++)
        {
            if (nvmlDeviceGetHandleByIndex_v2(i, out var dev) != 0 || nvmlDeviceGetUUID(dev, b, 96) != 0) continue;
            // Mesma identidade curta que o serviço usa na leitura sem elevação
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(Text(b))))[..8];
            var name = nvmlDeviceGetName(dev, b, 96) == 0 ? Text(b) : "Placa NVIDIA";
            var bios = nvmlDeviceGetVbiosVersion(dev, b, 96) == 0 ? Text(b) : "";
            if (nvmlDeviceGetNumFans(dev, out var n) != 0 || nvmlDeviceGetMinMaxFanSpeed(dev, out var min, out var max) != 0 || max is 0 or > 100 || min >= max) continue;
            for (uint f = 0; f < n && fans.Count < 8; f++)
                fans.Add(new(dev, f, $"nvml:{id}/control/{f}", name, n == 1 ? "Ventoinha" : $"Ventoinha {f + 1}", $"nvml:{id}/fan/{f}", $"{name}/{bios}/{id}", min, max));
        }
        Fans = [.. fans];
        _wrote = new int?[Fans.Length];
    }

    private static int? Policy(Fan f) => nvmlDeviceGetFanControlPolicy_v2(f.Dev, f.Index, out var p) == 0 ? (int)p : null;
    public ControlReading Read(int i, long now)
    {
        var f = Fans[i];
        double? duty = nvmlDeviceGetFanSpeed_v2(f.Dev, f.Index, out var pct) == 0 && pct <= 100 ? pct : null;
        var owner = (Policy(f), _wrote[i]) switch
        {
            (null, _) => ControlOwner.Unknown,
            (0, 0) => ControlOwner.Lastro,
            (0, _) => ControlOwner.Firmware,
            (_, > 0 and var w) => nvmlDeviceGetTargetFanSpeed(f.Dev, f.Index, out var target) == 0 && Math.Abs((int)target - w) > 1 ? ControlOwner.Other : ControlOwner.Lastro,
            _ => ControlOwner.Other,
        };
        // Em repouso automático quem escolhe a velocidade é a placa: não há pedido para comparar
        return new(f.Key, _wrote[i] == 0 ? null : duty, owner, duty is null ? Quality.Missing : Quality.Good, now);
    }

    public bool Set(int i, double pct)
    {
        var f = Fans[i]; var v = (int)Math.Round(pct);
        if (v == 0)
        {
            if ((_wrote[i] != 0 || Policy(f) != 0) && !Default(f)) return false;
            _wrote[i] = 0;
            return true;
        }
        if (_wrote[i] == v && Policy(f) == 1) return true;
        if (nvmlDeviceSetFanSpeed_v2(f.Dev, f.Index, (uint)v) != 0) return false;
        _wrote[i] = v;
        return Policy(f) == 1;
    }

    private static bool Default(Fan f)
    {
        for (var i = 0; i < 5; i++)
        {
            if (nvmlDeviceSetDefaultFanSpeed_v2(f.Dev, f.Index) == 0 && Policy(f) == 0) return true;
            Thread.Sleep(20);
        }
        return false;
    }
    public bool Release(int i) { if (!Default(Fans[i])) return false; _wrote[i] = null; return true; }
    public void Dispose() => _ = nvmlShutdown();

    private static string Text(byte[] b) => Encoding.ASCII.GetString(b, 0, Math.Max(0, Array.IndexOf(b, (byte)0)));
    private static void Check(int rc) { if (rc != 0) throw new InvalidOperationException($"A NVML devolveu o código {rc}"); }
    private const string Lib = "nvml";
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlInit_v2();
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlShutdown();
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetCount_v2(out uint n);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetHandleByIndex_v2(uint i, out nint dev);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetUUID(nint dev, [Out] byte[] uuid, uint len);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetName(nint dev, [Out] byte[] name, uint len);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetVbiosVersion(nint dev, [Out] byte[] v, uint len);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetNumFans(nint dev, out uint n);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetMinMaxFanSpeed(nint dev, out uint min, out uint max);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetFanSpeed_v2(nint dev, uint fan, out uint pct);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetTargetFanSpeed(nint dev, uint fan, out uint pct);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetFanControlPolicy_v2(nint dev, uint fan, out uint policy);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceSetFanSpeed_v2(nint dev, uint fan, uint pct);
    [LibraryImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceSetDefaultFanSpeed_v2(nint dev, uint fan);
}
