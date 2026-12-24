using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.Service;

/// <summary>Servidor local. Quem conecta é o dono, mas nada que chega é tratado como confiável.</summary>
public sealed class PipeServer(string name, SecurityIdentifier owner, SecurityIdentifier self, Recorder recorder, Action<string> log, Action? quit = null) : IDisposable
{
    private const int MaxClients = 8, MaxPerProcess = 3;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<int, int> _perProcess = [];
    private readonly SemaphoreSlim _slots = new(MaxClients);

    public void Start() => _ = Task.Run(AcceptAsync);

    private NamedPipeServerStream Create(bool first)
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new(self, PipeAccessRights.FullControl, AccessControlType.Allow));
        // Ler e escrever, sem o direito de criar outra instância: o dono não pode se passar pelo servidor
        if (owner != self) acl.AddAccessRule(new(owner, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, MaxClients, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.WriteThrough | (first ? PipeOptions.FirstPipeInstance : 0), 64 * 1024, 64 * 1024, acl);
    }

    private async Task AcceptAsync()
    {
        var first = true;
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _slots.WaitAsync(_stop.Token);
                NamedPipeServerStream s;
                try { s = Create(first); }
                catch { _slots.Release(); throw; }
                first = false;
                try { await s.WaitForConnectionAsync(_stop.Token); }
                catch { s.Dispose(); _slots.Release(); throw; }
                _ = Task.Run(() => ServeAsync(s));
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                // Nome ocupado: a coleta continua, o pipe tenta de novo
                log("Canal local: " + e.Message);
                first = _slots.CurrentCount == MaxClients;
                try { await Task.Delay(30_000, _stop.Token); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream s)
    {
        var pid = GetNamedPipeClientProcessId(s.SafePipeHandle.DangerousGetHandle(), out var p) ? p : 0;
        bool ok;
        lock (_perProcess) { var n = _perProcess.GetValueOrDefault(pid); ok = n < MaxPerProcess; _perProcess[pid] = n + 1; }
        try
        {
            while (ok && await Frame.ReadAsync(s, Frame.MaxRequest, _stop.Token) is { } f)
            {
                byte[] body;
                var op = Op.Ok;
                try { body = await HandleAsync(f); }
                catch (Exception e) when (e is not OperationCanceledException) { op = Op.Error; body = Frame.Encode(e is ArgumentException or InvalidOperationException or TimeoutException ? e.Message : "O pedido falhou."); log($"Pedido {f.Op}: {(e is ArgumentException or InvalidOperationException ? e.Message : e)}"); }
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(10_000);
                await Frame.WriteAsync(s, op, f.Id, body, limit.Token);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException) { /* cliente saiu ou falou errado: só ele cai */ }
        finally
        {
            lock (_perProcess) if (--_perProcess[pid] <= 0) _perProcess.Remove(pid);
            await s.DisposeAsync();
            _slots.Release();
        }
    }

    private async Task<byte[]> HandleAsync(Frame f)
    {
        var db = recorder.Store;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        static ThermalProfile Profile(string json) { try { return ThermalProfile.FromJson(json); } catch (InvalidDataException e) { throw new ArgumentException(e.Message); } }
        static RangeRequest Range(Frame f) => f.Read<RangeRequest>() is var r && r.ToUtcMs > r.FromUtcMs ? r : throw new ArgumentException("Intervalo vazio.");
        if (f.Op is Op.Series or Op.Summary or Op.Apps or Op.Days or Op.Disks or Op.Games or Op.AppHistory or Op.NetApps or Op.NetSeries or Op.Incident) await recorder.Fresh();
        switch (f.Op)
        {
            case Op.Hello: return Frame.Encode(new HelloReply(Frame.Version, now, db.FirstUtc(), db.CollectingSince(), recorder.Paused, db.RawSince()));
            case Op.Live:
                // O ícone da bandeja pede sem corpo. A tela pede os núcleos
                var live = recorder.Extra(db.Live(now));
                if (f.Body.Length > 0 && recorder.CoresNow() is var (cores, ghz)) live = live with { Cores = cores, CpuGhz = ghz };
                return Frame.Encode(live);
            case Op.Series: return db.Series(f.Read<SeriesRequest>(), now).ToBytes();
            case Op.Summary: return Frame.Encode(db.Summary(Range(f), now));
            case Op.Apps: return Frame.Encode(db.Apps(Range(f)));
            case Op.Events: return Frame.Encode(db.Events(Range(f)));
            case Op.Changes: return Frame.Encode(db.Changes(Range(f)));
            case Op.Incident: return Frame.Encode(db.Incident(f.Read<IncidentRequest>().Id) ?? throw new ArgumentException("Ocorrência não encontrada."));
            case Op.Status: return Frame.Encode(recorder.Status);
            case Op.Days: return Frame.Encode(db.Days(Range(f), now));
            case Op.Disks: return Frame.Encode(db.Disks(Range(f)));
            case Op.Games: return Frame.Encode(db.Games(Range(f)));
            case Op.AppHistory: return Frame.Encode(db.AppHistory(f.Read<AppHistoryRequest>()));
            case Op.Inventory: return Frame.Encode(db.Inventory());
            case Op.NetApps: return Frame.Encode(db.NetApps(Range(f), now));
            case Op.NetSeries: return Frame.Encode(db.NetSeries(f.Read<NetSeriesRequest>(), now));
            case Op.NetNow: return Frame.Encode(recorder.NetNow());
            case Op.GameHints: return Frame.Encode(db.GameHints(now));
            case Op.FramesLive: return Frame.Encode(recorder.FramesLive(f.Read<FramesLiveRequest>().Graph));
            case Op.BenchToggle: return Frame.Encode(recorder.ToggleBench(f.Read<BenchRequest>().Seconds));
            case Op.Benches: return Frame.Encode(db.Benches(Range(f)));
            case Op.EventContext: return Frame.Encode(db.EventContext(f.Read<EventContextRequest>()));
            case Op.Insights: return Frame.Encode(db.Insights(Range(f)));
            case Op.Destinations: return Frame.Encode(recorder.Destinations(db, Range(f)));
            case Op.DestSkip: var ds = f.Read<DestSkipRequest>(); return Frame.Encode(await recorder.WriteAsync(d => d.SkipDest(ds)));
            case Op.DestErase: return Frame.Encode(await recorder.WriteAsync(d => d.EraseDest()));
            case Op.InsightVote: var iv = f.Read<InsightVote>(); return Frame.Encode(await recorder.WriteAsync(d => d.VoteInsight(iv)));
            case Op.BenchEdit: var be = f.Read<BenchEditRequest>(); return Frame.Encode(await recorder.WriteAsync(d => d.EditBench(be)));
            case Op.GameHintDismiss: var gh = f.Read<GameHintRequest>().AppId; return Frame.Encode(await recorder.WriteAsync(d => d.DismissGameHint(gh)));
            case Op.Settings: return Frame.Encode(recorder.Settings);
            case Op.SaveSettings: return Frame.Encode(await recorder.SaveSettings(f.Read<ServiceSettings>()));
            case Op.AppEdit: return Frame.Encode(await recorder.EditApp(f.Read<AppEditRequest>()));
            case Op.AgentState: recorder.Agent(f.Read<AgentState>()); return Frame.Encode(true);
            case Op.AgentIdentity: recorder.Identify(f.Read<AgentIdentity>()); return Frame.Encode(true);
            case Op.Answer:
                var a = f.Read<AnswerRequest>();
                if (a.Answer is not ("went_black" or "froze" or "outage" or "unknown")) throw new ArgumentException("Resposta desconhecida.");
                return Frame.Encode(await recorder.WriteAsync(d => d.Answer(a.Id, a.Answer, now)));
            case Op.AppPrivate:
                var p = f.Read<AppPrivateRequest>();
                return Frame.Encode(await recorder.MakePrivate(p.Id, p.EraseHistory));
            case Op.Pause: recorder.Pause(f.Read<PauseRequest>().Minutes); return Frame.Encode(true);
            case Op.BackupNow: recorder.AskBackup(); return Frame.Encode(true);
            case Op.ThermalLive: return Frame.Encode(recorder.ThermalLive(f.Body.Length == 0 || f.Read<bool>()));
            case Op.ThermalInventory: return Frame.Encode(recorder.Thermal.Now.Inv);
            case Op.ThermalSeries: return Frame.Encode(db.ThermalSeries(f.Read<ThermalSeriesRequest>(), now));
            case Op.ThermalStats: var st = f.Read<ThermalStatsRequest>(); return st.ToUtcMs > st.FromUtcMs ? Frame.Encode(db.ThermalStats(st.Ids, st.FromUtcMs, st.ToUtcMs, now)) : throw new ArgumentException("Intervalo vazio.");
            case Op.ThermalEvents: return Frame.Encode(db.ThermalEvents(Range(f)));
            case Op.ThermalStorage: return Frame.Encode(recorder.ThermalStorage());
            case Op.ThermalPreview: var pv = f.Read<QuotaPolicy>(); return pv.Valid ? Frame.Encode(await recorder.WriteAsync(d => d.ThermalPreview(pv, now))) : throw new ArgumentException("Limite fora do permitido.");
            case Op.ThermalPolicy: var po = f.Read<QuotaPolicy>(); return Frame.Encode(await recorder.WriteAsync(d => d.SetThermalPolicy(po, now)));
            case Op.ThermalPolicyCancel: return Frame.Encode(await recorder.WriteAsync(d => { d.CancelThermalPolicy(); return true; }));
            case Op.ThermalKeep: var ke = Range(f); return Frame.Encode(await recorder.WriteAsync(d => d.ThermalKeep(ke.FromUtcMs, ke.ToUtcMs, now)));
            case Op.SensorEdit: var se = f.Read<SensorEditRequest>(); return Frame.Encode(await recorder.WriteAsync(d => d.EditSensor(se)));
            case Op.ProfileList: return Frame.Encode(db.Profiles(recorder.Thermal.Now.Profile));
            case Op.ProfileGet: var pr = f.Read<RevisionRequest>().Revision; return Frame.Encode((await recorder.WriteAsync(d => d.LoadProfile(pr)) ?? throw new ArgumentException("Perfil não encontrado.")).ToJson());
            case Op.ProfileCheck: return Frame.Encode(recorder.CheckProfile(Profile(f.Read<string>())));
            case Op.ProfileSave: var ps = f.Read<ProfileSave>(); return Frame.Encode(await recorder.SaveProfile(Profile(ps.Json), ps.Origin));
            case Op.ProfileActivate: return Frame.Encode(await recorder.ActivateProfile(f.Read<RevisionRequest>().Revision));
            case Op.ProfileSelect: return Frame.Encode(await recorder.ActivateProfile(f.Read<RevisionRequest>().Revision, approvedOnly: true));
            case Op.ProfileDelete: return Frame.Encode(await recorder.DeleteProfile(f.Read<RevisionRequest>().Revision));
            case Op.ControlManual: var cm = f.Read<ManualRequest>(); return Frame.Encode(await recorder.Thermal.Manual(cm.Control, cm.Pct));
            case Op.ControlRelease: return Frame.Encode(await recorder.ReleaseControl(f.Read<ReleaseRequest>().Control));
            case Op.Calibrate: return Frame.Encode(await recorder.Thermal.Calibrate(f.Read<CalibrateRequest>() is var cq ? cq.Control : "", cq.Rpm));
            case Op.CalibrateCancel: return Frame.Encode(await recorder.Thermal.CancelCalibration());
            case Op.PairDetect: return Frame.Encode(await recorder.Thermal.Pair(f.Read<PairRequest>().Control));
            case Op.ThermalRefresh: return Frame.Encode(await recorder.Thermal.Refresh());
            case Op.CalibrationNow: recorder.Thermal.Watched(); return Frame.Encode(new CalibrationNow(recorder.Thermal.Calibration));
            case Op.Calibrations: return Frame.Encode(recorder.Thermal.Calibrations());
            case Op.AlertRules: return Frame.Encode(recorder.Rules);
            case Op.SaveAlertRules: return Frame.Encode(await recorder.SaveRules(f.Read<AlertRule[]>()));
            case Op.SilenceAlert: var sa = f.Read<SilenceRequest>(); return Frame.Encode(await recorder.Thermal.Silence(sa.Rule, sa.Minutes));
            case Op.Quit: if (quit is null) return Frame.Encode(false); quit(); return Frame.Encode(true);
            default: throw new ArgumentException("Comando desconhecido.");
        }
    }

    public void Dispose() => _stop.Cancel();
    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetNamedPipeClientProcessId(nint h, out int pid);
}
