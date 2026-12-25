using System.Runtime.InteropServices;

namespace Lastro.Contracts;

/// <summary>
/// Bateria dos fones da Apple. Eles não a informam ao Windows, mas a anunciam por Bluetooth, de 10 em 10 %, para quem estiver perto.
/// O Lastro só escuta, por alguns segundos, e só com um fone desses conectado ao PC. Formato descrito em pesquisas públicas do protocolo Continuity.
/// </summary>
public static class AppleBuds
{
    /// <param name="Model">O mesmo número de modelo que o Bluetooth do Windows mostra. Separa o fone conectado dos outros por perto.</param>
    /// <param name="Left">0 a 100, ou nulo quando o fone não informou.</param>
    public sealed record Note(int Model, int? Left, int? Right, int? Case, bool LeftCharging, bool RightCharging)
    {
        /// <summary>O que acaba primeiro entre os que estão fora do estojo.</summary>
        public int? Percent => new[] { (Left, LeftCharging), (Right, RightCharging) }.Where(x => x.Item1 is not null).OrderBy(x => x.Item2).ThenBy(x => x.Item1).Select(x => x.Item1).FirstOrDefault();
        public bool Charging => Percent is not null && (Left is null || LeftCharging) && (Right is null || RightCharging);
        public string Detail => string.Join(", ", new[] { One("esquerdo", Left), One("direito", Right), One("estojo", Case) }.Where(x => x is not null));
        private static string? One(string n, int? v) => v is { } p ? $"{n} {p} %" : null;
    }

    public static Note? Decode(ReadOnlySpan<byte> b)
    {
        if (b.Length < 9 || b[0] != 0x07 || b[1] < 7 || b[2] != 0x01) return null;
        static int? Ten(int n) => n <= 10 ? n * 10 : null; // 15 é "não sei"
        int hi = b[6] >> 4, lo = b[6] & 15, flags = b[7] >> 4;
        // Quem anuncia é um dos dois lados, e a ordem dos dois números depende de qual
        var swapped = (b[5] & 0x20) == 0;
        return new(b[3] | b[4] << 8, Ten(swapped ? hi : lo), Ten(swapped ? lo : hi), Ten(b[7] & 15), (flags & (swapped ? 2 : 1)) != 0, (flags & (swapped ? 1 : 2)) != 0);
    }

    /// <summary>Escuta até ouvir o modelo pedido, por no máximo o tempo dado. Entre dois iguais, vale o sinal mais forte.</summary>
    internal static Note? Listen(int model, int ms)
    {
        lock (Gate)
        {
            Heard.Clear();
            if (!Ear.Start()) return null;
            try { for (var t = 0; t < ms; t += 250) { Thread.Sleep(250); lock (Heard) if (Heard.Count(h => h.Note.Model == model) >= 3) break; } }
            finally { Ear.Stop(); }
            lock (Heard) return Heard.Where(h => h.Note.Model == model).OrderByDescending(h => h.Signal).Select(h => h.Note).FirstOrDefault();
        }
    }
    private static readonly Lock Gate = new();
    private static readonly List<(Note Note, int Signal)> Heard = [];

    /// <summary>A escuta de anúncios do Windows, chamada direto: a biblioteca pronta pesaria 25 MB no pacote.</summary>
    private static unsafe class Ear
    {
        private static readonly Guid Watcher = new("a6ac336f-f3d3-4297-8d6c-c81ea6623f40"), Bytes = new("905a0fef-bc53-11df-8c49-001e4fc686da"),
            Handler = new("90eb4eca-d465-5ea0-a61c-033c8c5ecef2"), Unknown = new("00000000-0000-0000-c000-000000000046"), Agile = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");
        private static void* _w; private static long _token; private static void** _me;

        public static bool Start()
        {
            const string name = "Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher";
            nint s = 0; void* o = null;
            try
            {
                _ = RoInitialize(1);
                if (WindowsCreateString(name, name.Length, out s) < 0 || RoActivateInstance(s, &o) < 0) return false;
                _w = Ask(o, Watcher); if (_w == null) return false;
                long t = 0;
                if (((delegate* unmanaged<void*, void*, long*, int>)Slot(_w, 19))(_w, Me(), &t) < 0) { Drop(ref _w); return false; }
                _token = t;
                if (((delegate* unmanaged<void*, int>)Slot(_w, 17))(_w) >= 0) return true;
                Stop(); return false;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
            finally { Drop(ref o); if (s != 0) _ = WindowsDeleteString(s); }
        }
        public static void Stop()
        {
            if (_w == null) return;
            ((delegate* unmanaged<void*, int>)Slot(_w, 18))(_w); ((delegate* unmanaged<void*, long, int>)Slot(_w, 20))(_w, _token);
            Drop(ref _w);
        }

        // Quem recebe os anúncios. Vive enquanto o processo viver: um aviso atrasado nunca encontra memória solta
        private static void* Me()
        {
            if (_me != null) return _me;
            var v = (void**)NativeMemory.Alloc(4, (nuint)sizeof(void*));
            v[0] = (delegate* unmanaged<void*, Guid*, void**, int>)&Query; v[1] = (delegate* unmanaged<void*, uint>)&Hold; v[2] = (delegate* unmanaged<void*, uint>)&Hold;
            v[3] = (delegate* unmanaged<void*, void*, void*, int>)&Got;
            var m = (void**)NativeMemory.Alloc(1, (nuint)sizeof(void*)); m[0] = v; return _me = m;
        }
        [UnmanagedCallersOnly] private static int Query(void* me, Guid* id, void** o) { var ok = *id == Handler || *id == Unknown || *id == Agile; *o = ok ? me : null; return ok ? 0 : unchecked((int)0x80004002); }
        [UnmanagedCallersOnly] private static uint Hold(void* me) => 1;
        [UnmanagedCallersOnly]
        private static int Got(void* me, void* sender, void* args)
        {
            void* ad = null, list = null, item = null, data = null, raw = null;
            try
            {
                short signal; int n;
                if (((delegate* unmanaged<void*, short*, int>)Slot(args, 6))(args, &signal) < 0 || ((delegate* unmanaged<void*, void**, int>)Slot(args, 10))(args, &ad) < 0 || ad == null) return 0;
                if (((delegate* unmanaged<void*, ushort, void**, int>)Slot(ad, 13))(ad, 0x004C, &list) < 0 || list == null) return 0;
                if (((delegate* unmanaged<void*, int*, int>)Slot(list, 7))(list, &n) < 0 || n < 1) return 0;
                if (((delegate* unmanaged<void*, int, void**, int>)Slot(list, 6))(list, 0, &item) < 0 || item == null) return 0;
                if (((delegate* unmanaged<void*, void**, int>)Slot(item, 8))(item, &data) < 0 || data == null) return 0;
                byte* p; int size;
                if (((delegate* unmanaged<void*, int*, int>)Slot(data, 7))(data, &size) < 0 || (raw = Ask(data, Bytes)) == null) return 0;
                if (((delegate* unmanaged<void*, byte**, int>)Slot(raw, 3))(raw, &p) < 0 || Decode(new(p, size)) is not { } note) return 0;
                lock (Heard) if (Heard.Count < 200) Heard.Add((note, signal));
            }
            catch (Exception) { /* uma exceção aqui derrubaria o processo; um anúncio perdido não faz falta */ }
            finally { Drop(ref raw); Drop(ref data); Drop(ref item); Drop(ref list); Drop(ref ad); }
            return 0;
        }
        private static void* Slot(void* o, int i) => (*(void***)o)[i];
        private static void* Ask(void* o, Guid id) { void* r = null; return ((delegate* unmanaged<void*, Guid*, void**, int>)Slot(o, 0))(o, &id, &r) < 0 ? null : r; }
        private static void Drop(ref void* o) { if (o != null) ((delegate* unmanaged<void*, uint>)Slot(o, 2))(o); o = null; }

        [DllImport("combase")] private static extern int RoInitialize(int kind);
        [DllImport("combase")] private static extern int RoActivateInstance(nint name, void** o);
        [DllImport("combase", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string s, int n, out nint h);
        [DllImport("combase")] private static extern int WindowsDeleteString(nint h);
    }
}
