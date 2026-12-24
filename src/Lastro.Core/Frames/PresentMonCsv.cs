using System.Globalization;

namespace Lastro.Core.Frames;

/// <summary>
/// Lê as linhas do PresentMon 2.x. As colunas são achadas pelo nome do cabeçalho, nunca pela posição,
/// porque mudam com a versão e com as opções.
/// </summary>
public sealed class PresentMonCsv
{
    private readonly int _pid, _start, _frame, _shown, _mode, _app;
    private readonly int _columns;

    private PresentMonCsv(string[] h)
    {
        int Col(params string[] names) { foreach (var n in names) { var i = Array.FindIndex(h, x => x.Equals(n, StringComparison.OrdinalIgnoreCase)); if (i >= 0) return i; } return -1; }
        _columns = h.Length;
        _app = Col("Application");
        _pid = Col("ProcessID");
        _start = Col("CPUStartQPCTime", "CPUStartTime", "TimeInSeconds");
        _frame = Col("MsBetweenPresents", "FrameTime");
        _shown = Col("DisplayedTime", "MsBetweenDisplayChange");
        _mode = Col("PresentMode");
        if (_pid < 0 || _frame < 0 || _start < 0) throw new FormatException("O PresentMon não mandou as colunas de processo e tempo de quadro.");
    }

    /// <summary>Nulo se a linha não é um cabeçalho do PresentMon.</summary>
    public static PresentMonCsv? Header(string line) =>
        line.StartsWith("Application,", StringComparison.Ordinal) ? new(line.Split(',')) : null;

    /// <summary>Quadro e processo da linha. Nulo para linha que não serve (cortada, ou cabeçalho repetido).</summary>
    public (int Pid, Frame Frame)? Parse(string line)
    {
        var c = line.Split(',');
        if (c.Length < _columns || !int.TryParse(c[_pid], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)) return null;
        if (!double.TryParse(c[_frame], NumberStyles.Float, CultureInfo.InvariantCulture, out var frame)) return null;
        if (!double.TryParse(c[_start], NumberStyles.Float, CultureInfo.InvariantCulture, out var start)) return null;
        double? shown = _shown >= 0 && double.TryParse(c[_shown], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
        var mode = _mode >= 0 ? c[_mode] : null;
        return (pid, new Frame(start, frame, shown, mode is "" or "Unknown" ? null : mode));
    }
}
