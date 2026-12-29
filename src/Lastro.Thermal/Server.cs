using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.Thermal;

internal sealed class Diary(string? folder)
{
    public void Say(string message)
    {
        if (folder is null) return;
        try
        {
            var f = Path.Combine(folder, "sensores.log");
            if (File.Exists(f) && new FileInfo(f).Length > 500_000) File.Move(f, f + ".1", true);
            File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class Server(bool fake, SecurityIdentifier owner, SecurityIdentifier client, string pipe, string folder, bool authorized, Diary diary, string watcherArguments = "") : IDisposable
{
    private sealed record Work(Func<bool> Action, long Until, TaskCompletionSource<bool> Result);
    private const string NotAuthorized = "O controle de ventoinhas ainda não foi autorizado neste PC";
    private readonly ConcurrentQueue<Work> _work = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly ManualResetEventSlim _parked = new(false);
    private readonly CancellationTokenSource _stop = new();
    private readonly LeaseTable _leases = new();
    private readonly bool _fake = fake;
    private readonly Notes? _notes = fake ? null : new(folder);
    // Só a thread das peças mexe nestes
    private IThermalProvider? _board; private WatcherLink? _watcher; private Held _noted; private string _undo = ""; private byte _seen; private string? _refused; private long _refusedUntil;
    private volatile BrokerReadReply _now = new(0, Inventory.Empty, [], [], null);
    private long _alive = Environment.TickCount64, _fast = long.MinValue / 2;
    private int _suspended;
    private int _powerChanged;
    private int _hardwareError;
    private volatile string? _rival, _guarded;

    public static int Fail(string message, int code) { Console.Error.WriteLine(message); return code; }
    private void Log(string message) => diary.Say(message);
    private string? Blocked => _fake ? null : !authorized ? NotAuthorized : _rival is { } r ? $"O {r} está aberto" : _refused;

    public int Run(string[] args)
    {
        if (!_fake) Look();
        var hardware = new Thread(Hardware) { Name = "Peças", IsBackground = true };
        var listener = Task.Run(Listen);
        hardware.Start();
        EventHandler exit = (_, _) => { Stop(); hardware.Join(5000); };
        AppDomain.CurrentDomain.ProcessExit += exit;
        var callback = new PowerCall(OnPower);
        var how = new PowerCallback { Call = callback };
        var registered = PowerRegisterSuspendResumeNotification(2, ref how, out var handle) == 0;
        if (!registered) Log("Aviso de suspensão indisponível");
        var until = args.Length > 1 && int.TryParse(args[1], out var seconds) && seconds > 0 ? Environment.TickCount64 + seconds * 1000L : long.MaxValue;
        var nextCheck = Environment.TickCount64 + 5000;
        var code = 0;
        try
        {
            while (!_stop.IsCancellationRequested && Environment.TickCount64 < until)
            {
                if (_stop.Token.WaitHandle.WaitOne(500)) break;
                var now = Environment.TickCount64;
                if (now >= nextCheck)
                {
                    nextCheck = now + 5000;
                    if (!_fake) Look();
                }
                if (Volatile.Read(ref _suspended) == 0 && now - Interlocked.Read(ref _alive) > 20_000)
                {
                    Log("A leitura travou. Encerrando para o agendamento tentar reabrir.");
                    code = 6;
                    break;
                }
                if (listener.IsCompleted) { code = 7; break; }
            }
        }
        finally
        {
            if (registered) _ = PowerUnregisterSuspendResumeNotification(handle);
            GC.KeepAlive(callback);
            AppDomain.CurrentDomain.ProcessExit -= exit;
            Stop();
        }

        if (!hardware.Join(3000)) return 6;
        try { listener.GetAwaiter().GetResult(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log("Canal: " + e.Message); return 7; }
        return _hardwareError != 0 ? _hardwareError : code;
    }

    /// <summary>Outro controlador de ventoinhas ou um anti-trapaça aberto. Com o primeiro, o Lastro solta as ventoinhas. Com o segundo, fecha o driver até ele sair.</summary>
    private void Look()
    {
        var (rival, guarded) = _programs.Look();
        if (rival != _rival || guarded != _guarded)
        {
            if (rival is not null) Log($"{rival} está aberto. O Lastro não comanda ventoinhas junto com ele");
            if (guarded != _guarded) Log(guarded is null ? "Anti-trapaça fechado. Voltando a ler" : $"{guarded} está aberto. O driver fica fechado até ele sair");
            (_rival, _guarded) = (rival, guarded);
            _wake.Set();
        }
    }
    private readonly Programs _programs = new();

    private uint OnPower(nint context, uint kind, nint setting)
    {
        if (kind is 4 or 18)
        {
            Volatile.Write(ref _suspended, kind == 4 ? 1 : 0);
            Interlocked.Exchange(ref _alive, Environment.TickCount64);
            if (kind == 4) _parked.Reset();
            Interlocked.Exchange(ref _powerChanged, 1);
            _wake.Set();
            // O Windows espera este retorno para suspender: as ventoinhas já dormem com a placa
            if (kind == 4) _parked.Wait(3500);
        }
        return 0;
    }

    private delegate uint PowerCall(nint context, uint kind, nint setting);
    [StructLayout(LayoutKind.Sequential)] private struct PowerCallback { public PowerCall Call; public nint Context; }
    [DllImport("powrprof")] private static extern uint PowerRegisterSuspendResumeNotification(uint flags, ref PowerCallback how, out nint handle);
    [DllImport("powrprof")] private static extern uint PowerUnregisterSuspendResumeNotification(nint handle);
    [DllImport("kernelbase")] private static extern void QueryInterruptTimePrecise(out ulong t);
    private static long Ms() { QueryInterruptTimePrecise(out var i); return (long)(i / 10_000); }
    private void Stop() { _stop.Cancel(); _wake.Set(); }

    private async Task<bool> Do(Func<bool> action, int ms, CancellationToken token)
    {
        var work = new Work(action, Ms() + ms, new(TaskCreationOptions.RunContinuationsAsynchronously));
        _work.Enqueue(work);
        _wake.Set();
        try { return await work.Result.Task.WaitAsync(TimeSpan.FromMilliseconds(ms), token); }
        finally { work.Result.TrySetCanceled(); }
    }

    private void Hardware()
    {
        var epoch = 0;
        try
        {
            if (_notes is not null)
            {
                (_noted, _seen, _undo) = _notes.Read();
                if (_noted.None) _noted = default;
            }
            var inv = Inventory.Empty;
            long next = 0, discover = 0, open = 0; string? blocked = null;
            while (!_stop.IsCancellationRequested)
            {
                var now = Ms();
                var suspended = Volatile.Read(ref _suspended) != 0;
                if (Interlocked.Exchange(ref _powerChanged, 0) != 0)
                {
                    ReleaseAll();
                    inv = inv with { Epoch = ++epoch };
                    _now = new(epoch, inv, [], [], Blocked);
                    next = discover = 0;
                    if (suspended) _parked.Set();
                }
                if (_guarded is not null && _board is not null) { ReleaseAll(); if (_leases.Held.Length == 0) { Close(); inv = Inventory.Empty with { Epoch = ++epoch }; _now = new(epoch, inv, [], [], $"{_guarded} está aberto"); } }
                if (_board is null && _guarded is null && !suspended && now >= open)
                    try { Open(); next = discover = 0; }
                    catch (Exception e) when (!_fake) { Log("Não abriu os sensores: " + e.Message); open = now + 30_000; }
                if (_rival is not null && _leases.Held.Length > 0) ReleaseAll();
                foreach (var c in _leases.Expired(now)) if (Release(c)) Log($"O serviço parou de renovar. {c} voltou à placa");
                Pulse(now);
                while (_work.TryDequeue(out var work))
                {
                    if (work.Result.Task.IsCompleted || Ms() >= work.Until || suspended || _board is null || _stop.IsCancellationRequested)
                        work.Result.TrySetCanceled();
                    else
                        try { work.Result.TrySetResult(work.Action()); }
                        catch (Exception e) { work.Result.TrySetException(e); }
                }
                if (!suspended && _board is not null && now >= next)
                {
                    next = now + (_fake || now - Interlocked.Read(ref _fast) < 5000 || _leases.Held.Length > 0 ? HardwareBoard.Active - 20 : HardwareBoard.Idle);
                    try
                    {
                        if (_board is HardwareBoard real) real.Blocked = Blocked;
                        var (sensors, controls) = _board.Read(now);
                        if (now >= discover || _board is HardwareBoard h && (h.Seen != _seen || h.Blocked != blocked))
                        {
                            discover = now + 60_000; blocked = (_board as HardwareBoard)?.Blocked;
                            if (_board is HardwareBoard seen && seen.Seen != _seen) { _seen = seen.Seen; Note(_noted); }
                            var found = _board.Discover();
                            if (!inv.Sensors.SequenceEqual(found.Sensors) || !inv.Controls.SequenceEqual(found.Controls))
                                inv = found with { Epoch = ++epoch };
                        }
                        _now = new(epoch, inv, [.. sensors], [.. controls], Blocked);
                    }
                    catch (Exception e)
                    {
                        Log("Leitura: " + e.Message);
                        _now = new(epoch, inv, [.. inv.Sensors.Select(s => new SensorReading(s.Key, null, Quality.Timeout, now))], [], Blocked);
                        discover = 0;
                        next = now + 5000;
                    }
                }
                Interlocked.Exchange(ref _alive, Environment.TickCount64);
                _wake.WaitOne(_fake ? 100 : (int)Math.Clamp(next - Ms(), 20, 1000));
            }
        }
        catch (Exception e) { _hardwareError = 4; Log("A thread das peças parou: " + e.Message); Stop(); }
        finally
        {
            for (var i = 0; i < 3 && _leases.Held.Length > 0; i++) { ReleaseAll(); if (_leases.Held.Length > 0) Thread.Sleep(200); }
            Close(); // se algo ainda ficou emprestado, fechar o canal faz o vigia devolver
            _parked.Set();
        }
    }

    private void Open()
    {
        if (_fake) { _board = new FakeBoard(); return; }
        var board = new HardwareBoard(_seen, Log, Ms);
        _board = board;
        // Um encerramento anterior deixou canais presos: limpa antes de qualquer outra coisa.
        // Com outro controlador aberto, os canais agora são dele
        if (!_noted.None && _rival is not null) Note(default);
        if (!_noted.None)
        {
            board.Undo = _undo;
            Held left = _noted, stuck = default;
            foreach (var c in board.Discover().Controls)
                if (board.Bit(c.Key) is var b && ((b.Board & left.Board) != 0 || (b.Gpu & left.Gpu) != 0) && !board.Release(c.Key)) stuck = new((byte)(stuck.Board | b.Board), (byte)(stuck.Gpu | b.Gpu));
            // Bits de conectores que não existem nesta placa não têm o que devolver
            Log($"Encerramento anterior deixou ventoinhas emprestadas ({_noted.Text}). {(stuck.None ? "Devolvidas à placa" : "Uma delas não voltou, e a anotação fica para a próxima abertura")}");
            Note(stuck);
        }
    }
    private void Close()
    {
        _watcher?.Dispose(); _watcher = null;
        try { _board?.Dispose(); } catch (Exception e) { Log("Fechar: " + e.Message); }
        _board = null;
    }
    private void Note(Held held)
    {
        if (_notes is null) return;
        // Depois da queda, a anotação antiga vale até ser usada
        var undo = held.None ? "" : (_board as HardwareBoard)?.Undo is { Length: > 0 } now ? now : _undo;
        try { _notes.Write(held, _seen, undo); (_noted, _undo) = (held, undo); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log("Anotação: " + e.Message); }
    }
    private Held Holding(string? also = null)
    {
        byte b = 0, g = 0;
        if (_board is HardwareBoard real) foreach (var c in also is null ? _leases.Held : [.. _leases.Held, also]) { var x = real.Bit(c); b |= x.Board; g |= x.Gpu; }
        return new(b, g);
    }

    /// <summary>Mantém o vigia informado. Sem vigia não há comando: solta tudo.</summary>
    private void Pulse(long now)
    {
        if (_refused is not null && now >= _refusedUntil) _refused = null;
        if (_watcher is null) return;
        var held = Holding();
        if (held.None) { if (!_noted.None) Note(default); _watcher.Beat(default, now); _watcher.Dispose(); _watcher = null; return; }
        if (_watcher.Beat(held, now)) return;
        Log("O vigia parou. Devolvendo as ventoinhas à placa");
        _watcher.Dispose(); _watcher = null;
        (_refused, _refusedUntil) = ("O processo vigia parou", now + 30_000);
        ReleaseAll();
    }

    /// <summary>Antes do primeiro comando de um canal: vigia de pé, avisado, e a anotação no disco.</summary>
    private bool Prepare(string control)
    {
        if (_fake) return true;
        var all = Holding(control);
        if (_watcher is null)
            try
            {
                _watcher = WatcherLink.Start(watcherArguments);
                Log("Vigia aberto" + (_watcher.Shared ? ", no mesmo grupo do agendador" : ""));
            }
            catch (Exception e) { Log("Vigia: " + e.Message); (_refused, _refusedUntil) = ("O processo vigia não abriu", Ms() + 30_000); return false; }
        if (_board is HardwareBoard real && !real.Remember(control)) throw new InvalidOperationException("Esta ventoinha está em velocidade fixa na BIOS");
        if (_noted != all || _board is HardwareBoard { Undo: { Length: > 0 } undo } && undo != _undo) { Note(all); if (_noted != all) return false; }
        return _watcher.Beat(all, Ms());
    }

    private bool Apply(BrokerSetRequest q)
    {
        if (Blocked is { } why) throw new InvalidOperationException(why);
        var d = _now.Inventory?.Controls.FirstOrDefault(c => c.Key == q.Control);
        var zero = q.Pct == 0 && d is { CanZero: true, Critical: false };
        if (d is null || !double.IsFinite(q.Pct) || !zero && (q.Pct < d.MinPct || q.Pct > d.MaxPct || q.Pct == 0))
            throw new ArgumentException("Fora do limite da peça ou controle desconhecido");
        var writer = (IControlWriter)_board!;
        var mine = _leases.Held.Contains(q.Control, StringComparer.Ordinal);
        if (!mine && !Prepare(q.Control)) return false;
        WriteOutcome wrote;
        // Um erro no meio da conversa também pode ter mudado a peça: conta como comando pela metade
        try { wrote = writer.Set(q.Control, q.Pct, q.LeaseMs); }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException) { Log("Comando: " + e.Message); wrote = WriteOutcome.Failed; }
        switch (wrote)
        {
            case WriteOutcome.Done:
                _leases.Renew(q.Control, Ms(), q.LeaseMs);
                return true;
            case WriteOutcome.Rejected: throw new InvalidOperationException("Outro programa já comanda esta ventoinha");
            default:
                // Pode ter ficado pela metade: conta como emprestado e vencido, e a próxima volta devolve
                if (!mine) _leases.Renew(q.Control, Ms() - 10_000, 500);
                return false;
        }
    }

    private bool Release(string control)
    {
        if (!_leases.Held.Contains(control, StringComparer.Ordinal)) return false;
        try { if (_board is not IControlWriter w || !w.Release(control)) return false; }
        catch (Exception e) { Log("Devolver: " + e.Message); return false; }
        _leases.Drop(control);
        return true;
    }

    private void ReleaseAll()
    {
        foreach (var control in _leases.Held) if (!Release(control)) Log($"{control} não confirmou a devolução");
    }

    private async Task Listen()
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.SetOwner(owner);
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new(owner, PipeAccessRights.FullControl, AccessControlType.Allow));
        if (!client.Equals(owner)) acl.AddAccessRule(new(client, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        // O mesmo handle guarda o nome durante toda a execução, inclusive entre conexões.
        using var stream = NamedPipeServerStreamAcl.Create(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.WriteThrough | PipeOptions.FirstPipeInstance, 16_384, 65_536, acl);
        while (!_stop.IsCancellationRequested)
        {
            var accepted = false;
            try
            {
                await stream.WaitForConnectionAsync(_stop.Token);
                accepted = true;
                while (!_stop.IsCancellationRequested)
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    limit.CancelAfter(15_000);
                    if (await Frame.ReadAsync(stream, 4096, limit.Token) is not { } frame) break;
                    var op = Op.Ok;
                    byte[] body;
                    try { body = await Answer(frame, limit.Token); }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        op = Op.Error;
                        body = BrokerJson.Encode(e is ArgumentException or InvalidOperationException or TimeoutException ? e.Message : "O pedido falhou");
                    }
                    await Frame.WriteAsync(stream, op, frame.Id, body, limit.Token);
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException) { }
            finally
            {
                if (accepted)
                    try { stream.Disconnect(); } catch (IOException) { }
            }
        }
    }

    private async Task<byte[]> Answer(Frame frame, CancellationToken token)
    {
        switch (frame.Op)
        {
            case Op.BrokerHello:
                return BrokerJson.Encode(new BrokerHello(_fake ? "Placa simulada" : "Lastro com PawnIO e NVML", _fake, Blocked));
            case Op.BrokerRead:
                var ask = BrokerJson.Read<BrokerReadRequest>(frame);
                if (ask.Fast && Ms() - Interlocked.Exchange(ref _fast, Ms()) > 3000) _wake.Set();
                var snapshot = _now;
                return BrokerJson.Encode(ask.Epoch == snapshot.Epoch ? snapshot with { Inventory = null } : snapshot);
            case Op.BrokerSet:
                var request = BrokerJson.Read<BrokerSetRequest>(frame);
                return BrokerJson.Encode(await Do(() => Apply(request), 3500, token));
            case Op.BrokerRelease:
                var control = BrokerJson.Read<BrokerReleaseRequest>(frame).Control;
                return BrokerJson.Encode(await Do(() => Release(control), 3000, token));
            case Op.BrokerQuit:
                Log("O Lastro foi fechado por completo. Devolvendo e saindo");
                var free = false;
                // Se algo ficar preso aqui, sair tenta de novo e o vigia confere
                try { free = await Do(() => { ReleaseAll(); return _leases.Held.Length == 0; }, 3000, token); } catch (Exception e) when (e is TimeoutException or OperationCanceledException) { }
                if (!_fake) try { File.WriteAllText(Path.Combine(folder, Awake.Marker), ""); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log("Anotação: " + e.Message); }
                _ = Task.Delay(300, CancellationToken.None).ContinueWith(_ => Stop(), TaskScheduler.Default);
                return BrokerJson.Encode(free);
            default: throw new ArgumentException("Pedido desconhecido");
        }
    }

    public void Dispose() => Stop();
}
