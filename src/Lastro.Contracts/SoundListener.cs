using System.Diagnostics;
using System.Runtime.InteropServices;
using Lastro.Core.Machine;

namespace Lastro.Contracts;

/// <summary>
/// Ouve o que sai das caixas do PC, e só para mover as luzes. Não abre o microfone. Cada pedaço de som vira meia dúzia de números na hora
/// e some: nada é gravado nem enviado. Só existe enquanto o efeito Música está em uso. Uma linha de execução por objeto.
/// </summary>
public sealed unsafe class SoundListener : IDisposable
{
    private readonly SoundSense _sense = new(); private readonly AutoResetEvent _ready = new(false); private IAudioClient? _client; private IAudioCaptureClient? _take; private int _channels, _rate; private string _id = "";
    private long _look, _heard = Stopwatch.GetTimestamp(), _idle = Stopwatch.GetTimestamp();

    /// <summary>Espera o próximo pedaço de som, no máximo este tempo, e diz como está a música.</summary>
    public SoundFrame Wait(int ms)
    {
        var now = Environment.TickCount64;
        try
        {
            if (now >= _look) { _look = now + 2000; if (Default(out var id) is { } d) { try { if (_client is null || id != _id) Open(d, id); } finally { Marshal.ReleaseComObject(d); } } else Close(); } // a pessoa pode trocar de caixa para fone
            _ready.WaitOne(ms); Drain();
        }
        catch (Exception x) when (x is COMException or InvalidCastException) { Close(); }
        // Sem nada tocando, nada chega: o tempo anda pelo relógio
        var at = Stopwatch.GetTimestamp(); if (Stopwatch.GetElapsedTime(_heard, at).TotalSeconds > .08) _sense.Idle(Stopwatch.GetElapsedTime(_idle, at).TotalSeconds); _idle = at;
        return _sense.Now();
    }
    private void Drain()
    {
        if (_take is null) return; Span<float> none = stackalloc float[256]; none.Clear();
        while (true)
        {
            Check(_take.GetNextPacketSize(out var n)); if (n == 0) return;
            Check(_take.GetBuffer(out var p, out n, out var flags, 0, 0));
            try { var size = (int)n * _channels; if ((flags & 2) != 0) { for (var left = size; left > 0; left -= 256 / _channels * _channels) _sense.Feed(none[..(Math.Min(left, 256) / _channels * _channels)], _channels, _rate); } else _sense.Feed(new ReadOnlySpan<float>((void*)p, size), _channels, _rate); }
            finally { _take.ReleaseBuffer(n); }
            _heard = Stopwatch.GetTimestamp();
        }
    }
    private static IMMDevice? Default(out string id)
    {
        id = ""; var e = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;
        try { if (e.GetDefaultAudioEndpoint(0, 1, out var d) != 0) return null; if (d.GetId(out var p) == 0) { id = Marshal.PtrToStringUni(p) ?? ""; Marshal.FreeCoTaskMem(p); } return d; } finally { Marshal.ReleaseComObject(e); }
    }
    private void Open(IMMDevice d, string id)
    {
        Close(); var iid = typeof(IAudioClient).GUID; Check(d.Activate(ref iid, 23, 0, out var o)); _client = (IAudioClient)o; Check(_client.GetMixFormat(out var f));
        try
        {
            // O Windows mistura em ponto flutuante de 32 bits. Outra coisa seria desconhecida, e aí as luzes só respiram
            int tag = (ushort)Marshal.ReadInt16(f), bits = Marshal.ReadInt16(f, 14); (_channels, _rate) = (Marshal.ReadInt16(f, 2), Marshal.ReadInt32(f, 4));
            if (bits != 32 || _channels is < 1 or > 32 || !(tag == 3 || tag == 0xFFFE && Marshal.ReadInt32(f, 24) == 3)) { Close(); _id = id; return; }
            Check(_client.Initialize(0, 0x20000 | 0x40000, 1_000_000, 0, f, 0)); // o que sai, avisando a cada pedaço
        }
        finally { Marshal.FreeCoTaskMem(f); }
        Check(_client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle())); iid = typeof(IAudioCaptureClient).GUID; Check(_client.GetService(ref iid, out o)); _take = (IAudioCaptureClient)o; Check(_client.Start()); _id = id;
    }
    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr, -1);
    private void Close() { if (_take is not null) Marshal.ReleaseComObject(_take); if (_client is not null) { _client.Stop(); Marshal.ReleaseComObject(_client); } (_take, _client, _id) = (null, null, ""); }
    public void Dispose() { Close(); _ready.Dispose(); }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int state, out nint l); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice { [PreserveSig] int Activate(ref Guid id, int context, nint p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int access, out nint s); [PreserveSig] int GetId(out nint id); }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, nint format, nint session); [PreserveSig] int GetBufferSize(out uint n); [PreserveSig] int GetStreamLatency(out long t); [PreserveSig] int GetCurrentPadding(out uint n);
        [PreserveSig] int IsFormatSupported(int mode, nint format, nint closest); [PreserveSig] int GetMixFormat(out nint format); [PreserveSig] int GetDevicePeriod(out long usual, out long least); [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(nint e); [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient { [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, nint position, nint time); [PreserveSig] int ReleaseBuffer(uint frames); [PreserveSig] int GetNextPacketSize(out uint frames); }
}
