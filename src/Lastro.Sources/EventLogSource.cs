using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;
using Lastro.Core;

namespace Lastro.Sources;

/// <summary>Lê só os eventos do catálogo, nos canais System e Application, por campos. A mensagem traduzida nunca é lida.</summary>
public static class EventLogSource
{
    public const string Channel = "System";
    public const string AppChannel = "Application";

    public static (List<WinEvent> Events, long LastRecord) ReadAfter(long record) => ReadAfter(Channel, record);

    public static (List<WinEvent> Events, long LastRecord) ReadAfter(string channel, long record)
    {
        var list = new List<WinEvent>();
        long newest;
        using (var tail = new EventLogReader(new EventLogQuery(channel, PathType.LogName) { ReverseDirection = true }))
        using (var e = tail.ReadEvent()) newest = e?.RecordId ?? 0;
        if (newest < record) record = 0; // o log foi limpo
        if (newest == record) return (list, record);

        // O Windows limita o tamanho da consulta: em lotes
        foreach (var defs in EventCatalog.Of(channel).Chunk(6))
        {
            using var reader = new EventLogReader(new EventLogQuery(channel, PathType.LogName, Query(channel, defs, record)));
            while (reader.ReadEvent() is { } ev)
                using (ev)
                    if (ev.RecordId is { } id && id <= newest && Try(ev, id) is { } w) list.Add(w);
        }
        list.Sort((a, b) => a.RecordId.CompareTo(b.RecordId));
        return (list, newest);
    }

    // Um evento malformado, de driver ou de outro programa, é pulado: não pode impedir os outros de entrar nem o gravador de abrir
    private static WinEvent? Try(EventRecord ev, long id)
    {
        try { return Parse(ev, id); }
        catch (Exception e) when (e is System.Xml.XmlException or FormatException or EventLogException or NullReferenceException or InvalidOperationException) { return null; }
    }

    /// <summary>O Windows devolve o texto do evento como o driver escreveu, às vezes com caracteres que o XML proíbe.</summary>
    public static XElement Xml(string raw)
    {
        var clean = new System.Text.StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
            if (System.Xml.XmlConvert.IsXmlChar(raw[i])) clean.Append(raw[i]);
            else if (i + 1 < raw.Length && char.IsSurrogatePair(raw[i], raw[i + 1])) clean.Append(raw[i]).Append(raw[++i]);
        using var r = System.Xml.XmlReader.Create(new StringReader(clean.ToString()), new() { CheckCharacters = false, DtdProcessing = System.Xml.DtdProcessing.Prohibit });
        return XDocument.Load(r).Root!;
    }

    private static WinEvent? Parse(EventRecord ev, long id)
    {
        var x = Xml(ev.ToXml());
        var ns = x.Name.Namespace;
        var data = x.Descendants(ns + "Data").Select(d => ((string?)d.Attribute("Name"), d.Value)).ToList();
        foreach (var u in x.Element(ns + "UserData")?.Descendants().Where(d => !d.HasElements) ?? []) data.Add((u.Name.LocalName, u.Value));
        var bin = x.Descendants(ns + "Binary").FirstOrDefault()?.Value;
        var utc = DateTimeOffset.Parse((string)x.Element(ns + "System")!.Element(ns + "TimeCreated")!.Attribute("SystemTime")!, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
        return EventCatalog.Filter(ev.ProviderName, ev.Id, id, utc, ev.Level ?? 4, data, bin is null ? null : Convert.FromHexString(bin));
    }

    private static string Query(string channel, EventCatalog.Def[] defs, long after)
    {
        var sel = defs.Select(d =>
        {
            var ids = d.Ids.Length == 0 ? "" : " and (" + string.Join(" or ", d.Ids.Select(i => $"EventID={i}")) + ")";
            return $"<Select Path=\"{channel}\">*[System[Provider[@Name='{d.Provider}']{ids} and EventRecordID&gt;{after}]]</Select>";
        });
        return $"<QueryList><Query Id=\"0\" Path=\"{channel}\">{string.Concat(sel)}</Query></QueryList>";
    }
}

/// <summary>
/// Uma thread por fornecedor. Se o driver travar, a leitura fica ausente e o laço segue.
/// Depois de uma falha, tenta abrir de novo após 60 s.
/// </summary>
internal static class Opening { public static readonly long At = Environment.TickCount64; }

public sealed class Isolated<TDevice, TReading> : IDisposable where TDevice : class where TReading : class
{
    private readonly Func<TDevice> _open;
    private readonly Func<TDevice, TReading?> _read;
    private readonly Action<TDevice> _dispose;
    private readonly SemaphoreSlim _go = new(0), _done = new(0);
    private bool _busy;
    private volatile bool _stop;
    private TReading? _result;
    private long _retryAt; private int _wait;

    public Isolated(string name, Func<TDevice> open, Func<TDevice, TReading?> read, Action<TDevice>? dispose = null)
    {
        (_open, _read) = (open, read);
        _dispose = dispose ?? (d => (d as IDisposable)?.Dispose());
        new Thread(Run) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal }.Start();
    }
    public TDevice? Device { get; private set; }
    /// <summary>Motivo da última falha. Nulo quando a fonte está bem.</summary>
    public string? Error { get; private set; } = "Ainda não leu";
    /// <summary>Quantas vezes abriu. Se mudou, o driver reiniciou e a conta recomeça.</summary>
    public int Opened { get; private set; }

    public TReading? Read(int timeoutMs) => TryBeginRead() ? EndRead(timeoutMs) : null;

    // O mesmo consumidor inicia e termina a leitura. Um resultado atrasado pertence ao ciclo anterior.
    public bool TryBeginRead()
    {
        if (_busy)
        {
            if (!_done.Wait(0)) { Error = "O driver não respondeu"; return false; }
            _busy = false; // resposta atrasada: é de outro instante, não serve
        }
        if (Environment.TickCount64 < Interlocked.Read(ref _retryAt)) return false;
        _busy = true;
        _go.Release();
        return true;
    }

    public TReading? EndRead(int timeoutMs)
    {
        if (!_done.Wait(timeoutMs)) { Error = "O driver não respondeu"; return null; }
        _busy = false;
        return _result;
    }

    private void Run()
    {
        while (true)
        {
            _go.Wait();
            if (_stop) { Close(); return; }
            try
            {
                if (Device is null) { Device = _open(); Opened++; }
                _result = _read(Device);
                Error = _result is null ? "Sem leitura" : null;
                _wait = 0;
            }
            catch (Exception e)
            {
                _result = null;
                Error = e.Message;
                Close();
                // Reabrir logo cobre um componente que reiniciou. Se insistir em falhar, espaça até um minuto
                // Ao ligar o PC, drivers e o componente de sensores ainda estão chegando: no primeiro minuto tenta a cada segundo
                var now = Environment.TickCount64;
                Interlocked.Exchange(ref _retryAt, now + (now - Opening.At < 60_000 ? 1000 : _wait = Math.Min(60_000, _wait == 0 ? 3000 : _wait * 2)));
            }
            _done.Release();
        }
    }
    private void Close()
    {
        var device = Device;
        Device = null;
        if (device is null) return;
        try { _dispose(device); } catch (Exception e) { Error ??= e.Message; }
    }
    public void Dispose() { _stop = true; _go.Release(); }
}
