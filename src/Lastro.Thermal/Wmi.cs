using System.Runtime.InteropServices;

namespace Lastro.Thermal;

/// <summary>
/// O mínimo do WMI para perguntar algo ao firmware do notebook. Chama as interfaces do Windows direto pela tabela de funções,
/// porque este componente é compilado sem as peças que o System.Management precisa. Só na thread que o abriu.
/// </summary>
internal sealed unsafe partial class Wmi : IDisposable
{
    private nint _svc;
    private static readonly Guid Locator = new("4590f811-1d3a-11d0-891f-00aa004b2e24"), ILocator = new("dc12a687-737f-11cf-884d-00aa004b2e24");

    public Wmi(string space)
    {
        _ = CoInitializeEx(0, 0);
        Check(CoCreateInstance(Locator, 0, 1, ILocator, out var l));
        try
        {
            var name = Marshal.StringToBSTR(space);
            // Sem limite, um WMI doente prenderia esta thread para sempre: 0x80 desiste depois de dois minutos
            try { nint s; Check(((delegate* unmanaged<nint, nint, nint, nint, nint, int, nint, nint, nint*, int>)Slot(l, 3))(l, name, 0, 0, 0, 0x80, 0, 0, &s)); _svc = s; }
            finally { Marshal.FreeBSTR(name); }
        }
        finally { Marshal.Release(l); }
        Check(CoSetProxyBlanket(_svc, 10, 0, 0, 3, 3, 0, 0));
    }

    private static void* Slot(nint o, int i) => (*(void***)o)[i];
    private static void Check(int hr) { if (hr < 0) throw new IOException($"O Windows recusou a consulta ({hr:X8})"); }

    /// <summary>Um objeto do WMI: instância, parâmetros de entrada ou resposta.</summary>
    public sealed class Item(nint p) : IDisposable
    {
        public nint Pointer { get; } = p;
        public void Dispose() => Marshal.Release(Pointer);
        private T Take<T>(string name, Func<nint, ushort, long, T> read)
        {
            var v = stackalloc long[3];
            fixed (char* n = name) if (((delegate* unmanaged<nint, char*, int, long*, int*, int*, int>)Slot(Pointer, 4))(Pointer, n, 0, v, null, null) < 0) return default!;
            try { return read((nint)v, (ushort)v[0], v[1]); } finally { _ = VariantClear((nint)v); }
        }
        public string? Text(string name) => Take(name, (_, t, x) => t == 8 ? Marshal.PtrToStringBSTR((nint)x) : null);
        /// <summary>O WMI manda uint32 como inteiro com sinal e uint64 como texto.</summary>
        public ulong? Number(string name) => Take<ulong?>(name, (_, t, x) => t switch { 3 => (uint)x, 2 => (ushort)x, 17 => (byte)x, 8 when ulong.TryParse(Marshal.PtrToStringBSTR((nint)x), out var u) => u, _ => null });
        private T[]? Array<T>(string name, ushort kind) where T : unmanaged => Take(name, (_, t, x) =>
        {
            if (t != (0x2000 | kind) || SafeArrayGetUBound((nint)x, 1, out var top) < 0 || top is < 0 or > 4096 || SafeArrayAccessData((nint)x, out var data) < 0) return null;
            try { return new ReadOnlySpan<T>((void*)data, top + 1).ToArray(); } finally { _ = SafeArrayUnaccessData((nint)x); }
        });
        public byte[]? Bytes(string name) => Array<byte>(name, 17);
        public uint[]? Numbers(string name) => Array<uint>(name, 3);
        public Item? Inner(string name) => Take(name, (_, t, x) =>
        {
            if (t != 13 || x == 0) return null;
            var id = new Guid("dc12a681-737f-11cf-884d-00aa004b2e24");
            return Marshal.QueryInterface((nint)x, in id, out var o) < 0 ? null : new Item(o);
        });
        private void Give(string name, ushort type, long value)
        {
            var v = stackalloc long[3]; (v[0], v[1], v[2]) = (type, value, 0);
            fixed (char* n = name) Check(((delegate* unmanaged<nint, char*, int, long*, int, int>)Slot(Pointer, 5))(Pointer, n, 0, v, 0));
        }
        public Item Put(string name, uint value) { Give(name, 3, value); return this; }
        /// <summary>O WMI recebe uint64 como texto.</summary>
        public Item Put64(string name, ulong value) { var b = Marshal.StringToBSTR(value.ToString(System.Globalization.CultureInfo.InvariantCulture)); try { Give(name, 8, b); } finally { Marshal.FreeBSTR(b); } return this; }
        public Item Put(string name, Item value) { Give(name, 13, value.Pointer); return this; }
        public Item Put(string name, byte[] value)
        {
            var a = SafeArrayCreateVector(17, 0, (uint)value.Length); if (a == 0) throw new OutOfMemoryException();
            try { Check(SafeArrayAccessData(a, out var data)); value.CopyTo(new Span<byte>((void*)data, value.Length)); _ = SafeArrayUnaccessData(a); Give(name, 0x2000 | 17, a); }
            finally { _ = SafeArrayDestroy(a); }
            return this;
        }
        public Item New() { nint o; Check(((delegate* unmanaged<nint, int, nint*, int>)Slot(Pointer, 15))(Pointer, 0, &o)); return new(o); }
        /// <summary>O molde dos parâmetros de entrada de um método.</summary>
        public Item? Method(string name)
        {
            nint i, o;
            fixed (char* n = name) if (((delegate* unmanaged<nint, char*, int, nint*, nint*, int>)Slot(Pointer, 19))(Pointer, n, 0, &i, &o) < 0) return null;
            if (o != 0) Marshal.Release(o);
            return i == 0 ? null : new(i);
        }
    }

    /// <returns>Nulo quando a classe não existe neste PC.</returns>
    public Item? Class(string name)
    {
        var b = Marshal.StringToBSTR(name);
        try { nint o; return ((delegate* unmanaged<nint, nint, int, nint, nint*, nint*, int>)Slot(_svc, 6))(_svc, b, 0, 0, &o, null) < 0 ? null : new(o); }
        finally { Marshal.FreeBSTR(b); }
    }

    public Item[] Query(string text)
    {
        nint l = Marshal.StringToBSTR("WQL"), q = Marshal.StringToBSTR(text), e;
        // 0x30: só para a frente e sem esperar por tudo
        try { if (((delegate* unmanaged<nint, nint, nint, int, nint, nint*, int>)Slot(_svc, 20))(_svc, l, q, 0x30, 0, &e) < 0) return []; }
        finally { Marshal.FreeBSTR(l); Marshal.FreeBSTR(q); }
        var all = new List<Item>();
        try
        {
            _ = CoSetProxyBlanket(e, 10, 0, 0, 3, 3, 0, 0);
            while (all.Count < 64) { nint o; uint n; if (((delegate* unmanaged<nint, int, uint, nint*, uint*, int>)Slot(e, 4))(e, 5000, 1, &o, &n) != 0 || n == 0) break; all.Add(new(o)); }
        }
        finally { Marshal.Release(e); }
        return [.. all];
    }

    /// <returns>A resposta do método, ou nulo se o firmware recusou.</returns>
    public Item? Run(string path, string method, Item? input) => Run(path, method, input, out var o) ? o : null;
    /// <param name="answer">Nulo também quando o método não tem o que responder.</param>
    public bool Run(string path, string method, Item? input, out Item? answer)
    {
        nint p = Marshal.StringToBSTR(path), m = Marshal.StringToBSTR(method), o = 0;
        try
        {
            var ok = ((delegate* unmanaged<nint, nint, nint, int, nint, nint, nint*, nint*, int>)Slot(_svc, 24))(_svc, p, m, 0, 0, input?.Pointer ?? 0, &o, null) >= 0;
            answer = o == 0 ? null : new(o); return ok;
        }
        finally { Marshal.FreeBSTR(p); Marshal.FreeBSTR(m); }
    }

    public void Dispose() { if (_svc != 0) Marshal.Release(_svc); _svc = 0; }

    [LibraryImport("ole32")] private static partial int CoInitializeEx(nint reserved, uint how);
    [LibraryImport("ole32")] private static partial int CoCreateInstance(in Guid type, nint outer, uint context, in Guid face, out nint o);
    [LibraryImport("ole32")] private static partial int CoSetProxyBlanket(nint proxy, uint authentication, uint authorization, nint principal, uint level, uint impersonation, nint identity, uint capabilities);
    [LibraryImport("oleaut32")] private static partial int VariantClear(nint v);
    [LibraryImport("oleaut32")] private static partial nint SafeArrayCreateVector(ushort type, int low, uint count);
    [LibraryImport("oleaut32")] private static partial int SafeArrayDestroy(nint a);
    [LibraryImport("oleaut32")] private static partial int SafeArrayAccessData(nint a, out nint data);
    [LibraryImport("oleaut32")] private static partial int SafeArrayUnaccessData(nint a);
    [LibraryImport("oleaut32")] private static partial int SafeArrayGetUBound(nint a, uint dimension, out int top);
}
