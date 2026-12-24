using System.IO.MemoryMappedFiles;
using System.Text;

namespace Lastro.Overlay;

/// <summary>
/// Camada opcional: escreve o texto do overlay num espaço de outro programa de sobreposição, que desenha dentro do jogo.
/// Serve à tela cheia exclusiva, onde janela nenhuma fica por cima. O Lastro não depende do outro programa:
/// sem ele aberto, isto não faz nada. O formato é o da memória compartilhada v2 que esses programas publicam.
/// </summary>
internal sealed class ScreenBridge : IDisposable
{
    private const string Owner = "Lastro";
    private const uint Signature = 0x52545353;
    private static readonly Encoding Ansi = Encoding.Latin1;
    private string? _last;
    private long _nextTry;

    public void Write(string text)
    {
        if (text == _last || Environment.TickCount64 < _nextTry) return;
        if (Update(text)) _last = text; else _nextTry = Environment.TickCount64 + 5000; // Programa fechado: tenta de novo depois
    }

    /// <returns>Falso se o outro programa não está aberto ou não há espaço livre.</returns>
    private static bool Update(string? text)
    {
        try
        {
            using var map = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.ReadWrite);
            using var v = map.CreateViewAccessor();
            if (v.ReadUInt32(0) != Signature || v.ReadUInt32(4) < 0x00020000) return false;
            var version = v.ReadUInt32(4);
            uint entrySize = v.ReadUInt32(20), arrOffset = v.ReadUInt32(24), count = v.ReadUInt32(28);
            var busy = version >= 0x0002000E;
            if (busy && !Lock(v)) return false;
            try
            {
                // Primeira volta: o espaço que já é nosso. Segunda: um livre. O 0 é do próprio outro programa
                for (var pass = 0; pass < 2; pass++)
                    for (uint i = 1; i < count; i++)
                    {
                        long e = arrOffset + i * entrySize;
                        var owner = ReadString(v, e + 256, 256);
                        if (pass == 0 ? owner != Owner : owner.Length != 0) continue;
                        if (text is null) { if (pass == 0) { Clear(v, e, version); Bump(v); } return true; }
                        if (pass == 1) WriteString(v, e + 256, Owner, 256);
                        if (version >= 0x00020007) { WriteString(v, e + 512, text, 4096); WriteString(v, e, "", 256); }
                        else WriteString(v, e, text, 256);
                        Bump(v);
                        return true;
                    }
                return false;
            }
            finally { if (busy) v.Write(36, 0); }
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool Lock(MemoryMappedViewAccessor v)
    {
        // Bit 0 de dwBusy. Quem escreve espera o outro soltar; desiste em 50 ms
        for (var tries = 0; tries < 50; tries++)
        {
            if ((v.ReadInt32(36) & 1) == 0) { v.Write(36, 1); return true; }
            Thread.Sleep(1);
        }
        return false;
    }

    private static void Bump(MemoryMappedViewAccessor v) => v.Write(32, v.ReadUInt32(32) + 1);

    private static void Clear(MemoryMappedViewAccessor v, long e, uint version)
    {
        WriteString(v, e, "", 256); WriteString(v, e + 256, "", 256);
        if (version >= 0x00020007) WriteString(v, e + 512, "", 4096);
    }

    private static string ReadString(MemoryMappedViewAccessor v, long at, int max)
    {
        var b = new byte[max]; v.ReadArray(at, b, 0, max);
        var n = Array.IndexOf(b, (byte)0);
        return Ansi.GetString(b, 0, n < 0 ? max : n);
    }

    private static void WriteString(MemoryMappedViewAccessor v, long at, string s, int max)
    {
        var b = new byte[max];
        Ansi.GetBytes(s.Length >= max ? s[..(max - 1)] : s, 0, Math.Min(s.Length, max - 1), b, 0);
        v.WriteArray(at, b, 0, max);
    }

    /// <summary>Devolve o espaço ao outro programa.</summary>
    public void Dispose() { if (_last is not null) Update(null); _last = null; }
}
