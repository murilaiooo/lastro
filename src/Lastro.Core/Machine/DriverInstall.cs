using System.Globalization;

namespace Lastro.Core.Machine;

/// <param name="Percent">Dito pelo Windows. Nulo quando ele ainda não disse.</param>
public sealed record DriverStep(int Index, string Text, int? Percent, bool Final, bool Ok, bool Restart, double Share);

/// <summary>
/// Instala vários drivers do Windows Update com um único pedido de administrador. O roteiro é fixo, só recebe identificadores conferidos,
/// e conta o andamento em linhas curtas: índice, etapa e número. Quem lê nunca manda nada de volta.
/// </summary>
public static class DriverInstall
{
    public static string Script(IReadOnlyList<Guid> ids, Guid pipe, bool restore) => $$"""
        $ErrorActionPreference='Stop'; $w=$null
        try { $p=New-Object IO.Pipes.NamedPipeClientStream('.','{{Name(pipe)}}','Out','None','Anonymous'); $p.Connect(10000); $w=New-Object IO.StreamWriter($p); $w.AutoFlush=$true } catch { $w=$null }
        function Say($t) { if ($w) { try { $w.WriteLine($t) } catch { } } }
        function Wait-Job2($j,$n,$e) { $was=-1; while (-not $j.IsCompleted) { try { $c=[int]$j.GetProgress().PercentComplete; if ($c -ne $was) { $was=$c; Say "$n $e $c" } } catch { }; Start-Sleep -Milliseconds 400 } }
        $ids=@({{string.Join(",", ids.Select(i => $"'{i:D}'"))}})
        {{(restore ? "Say '0 R'; try { Checkpoint-Computer -Description 'Lastro: antes de atualizar drivers' -RestorePointType DEVICE_DRIVER_INSTALL -WarningAction SilentlyContinue } catch { }" : "")}}
        for ($n=0; $n -lt $ids.Count; $n++) {
          try {
            Say "$n P"
            $s=New-Object -ComObject Microsoft.Update.Session; $s.ClientApplicationID='Lastro'
            $f=$s.CreateUpdateSearcher().Search("UpdateID='$($ids[$n])' and Type='Driver' and IsInstalled=0").Updates
            if ($f.Count -ne 1) { Say "$n F 11"; continue }
            $u=$f.Item(0); if (-not $u.EulaAccepted) { $u.AcceptEula() }
            $c=New-Object -ComObject Microsoft.Update.UpdateColl; [void]$c.Add($u)
            $none=New-Object -ComObject Scripting.Dictionary
            if (-not $u.IsDownloaded) {
              Say "$n B"
              $b=$s.CreateUpdateDownloader(); $b.Updates=$c; $j=$null
              try { $j=$b.BeginDownload($none,$none,$null) } catch { $j=$null }
              if ($j) { Wait-Job2 $j $n 'B'; $r=$b.EndDownload($j) } else { $r=$b.Download() }
              if ($r.ResultCode -ne 2) { Say ("$n F 12 {0:X8}" -f $r.GetUpdateResult(0).HResult); continue }
            }
            $i=$s.CreateUpdateInstaller(); $i.Updates=$c
            if ($i.RebootRequiredBeforeInstallation) { Say "$n F 15"; continue }
            if ($i.IsBusy) { Say "$n F 16"; continue }
            Say "$n I"; $j=$null
            try { $j=$i.BeginInstall($none,$none,$null) } catch { $j=$null }
            if ($j) { Wait-Job2 $j $n 'I'; $r=$i.EndInstall($j) } else { $r=$i.Install() }
            if ($r.ResultCode -ne 2) { Say ("$n F 13 {0:X8}" -f $r.GetUpdateResult(0).HResult) } elseif ($r.RebootRequired) { Say "$n F 10" } else { Say "$n F 0" }
          } catch { Say ("$n F 14 {0:X8}" -f $_.Exception.GetBaseException().HResult) }
        }
        if ($w) { try { $w.Dispose() } catch { } }
        """;

    public static string Name(Guid pipe) => "Lastro.drivers." + pipe.ToString("N");

    /// <summary>Nulo para qualquer linha fora do combinado.</summary>
    public static DriverStep? Read(string? line, int count)
    {
        var p = (line ?? "").Split(' ');
        if (p.Length is < 2 or > 4 || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n >= count) return null;
        int? pct = p.Length == 3 && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v <= 100 ? v : null;
        DriverStep Going(string text, double from, double size, bool show = false) => new(n, show && pct is > 0 ? $"{text}, {pct} %" : text, show && pct is > 0 ? pct : null, false, false, false, from + size * (pct ?? 0) / 100);
        switch (p[1])
        {
            case "R" when p.Length == 2: return Going("Criando um ponto de restauração", 0, 0);
            case "P" when p.Length == 2: return Going("Preparando", 0, 0);
            case "B": return Going("Baixando", .05, .45, true);
            case "I": return Going("Instalando", .5, .5, true);
            case "F" when p.Length >= 3 && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var code):
                var why = p.Length == 4 && p[3].Length == 8 && p[3].All(char.IsAsciiHexDigit) && p[3] != "00000000" ? p[3].ToUpperInvariant() : null;
                var (ok, text) = End(code, why);
                return new(n, text, null, true, ok, code == 10, 1);
            default: return null;
        }
    }

    private static (bool Ok, string Text) End(int code, string? why) => (code, why) switch
    {
        (0, _) => (true, "Atualizado"), (10, _) => (true, "Atualizado. Reinicie o PC para terminar"),
        (11, _) => (false, "O Windows Update não oferece mais este driver"),
        (12, null) => (false, "Não deu para baixar. Nada mudou"), (12, _) => (false, $"Não deu para baixar. Nada mudou. Código {why}"),
        (13, "80070103") => (false, "O Windows já tem um driver igual ou melhor e manteve o seu"),
        (13, null) => (false, "O Windows não conseguiu instalar"), (13, _) => (false, $"O Windows não conseguiu instalar. Código {why}"),
        (15, _) => (false, "Reinicie o PC e tente de novo. O Windows ainda está terminando outra instalação"),
        (16, _) => (false, "O Windows está instalando outra coisa. Espere terminar e tente de novo"),
        (_, null) => (false, "Não atualizou"), _ => (false, $"Não atualizou. Código {why}"),
    };
}
