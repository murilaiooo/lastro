using Lastro.Core;
using Lastro.Sources;
using Lastro.Storage;

namespace Lastro.Storage.Tests;

/// <summary>O que o Windows de outro PC guardou não pode impedir o gravador de abrir.</summary>
public sealed class EventLogTests
{
    [Theory]
    [InlineData("<a>x\u0001y</a>", "xy")]
    [InlineData("<a>x\uFFFEy</a>", "xy")]
    public void Texto_que_o_XML_proibe_nao_derruba_a_leitura(string raw, string expected) => Assert.Equal(expected, EventLogSource.Xml(raw).Value);

    [Fact]
    public void Metade_de_um_emoji_sai_e_o_inteiro_fica() => Assert.Equal("\uD83D\uDE00", EventLogSource.Xml("<a>\uD83D\uDE00\uD83D</a>").Value);

    [Fact]
    public void Entidade_proibida_tambem_passa() => Assert.Equal(3, EventLogSource.Xml("<a>x&#x1;y</a>").Value.Length);

    [Fact]
    public void Duas_partidas_no_mesmo_instante_sao_uma()
    {
        var folder = Directory.CreateTempSubdirectory("lastro-eventos-").FullName;
        try
        {
            using var s = new Store(Path.Combine(folder, "lastro.db"));
            var none = new Dictionary<string, string>();
            WinEvent Boot(long record, long utc) => new("Microsoft-Windows-Kernel-General", 12, record, utc, "boot", 0, none);
            s.Transaction(() => { s.AddEvents("System", 3, [Boot(1, 1_000_000), Boot(2, 1_000_000), Boot(3, 9_000_000)], null, 0); s.ImportBoots(99_000_000); });
            Assert.False(s.IsEmpty);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }
}
