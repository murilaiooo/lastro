using Lastro.Core.Frames;

namespace Lastro.Core.Tests;

public class HistogramIntegrityTests
{
    [Fact]
    public void Deslocamento_maior_que_uint_nao_pode_virar_faixa_zero()
    {
        Assert.Throws<FormatException>(() => FrameHistogram.Decode([1, 128, 128, 128, 128, 16, 1]));
    }

    [Fact]
    public void Contagem_acima_de_64_bits_nao_pode_virar_um_quadro()
    {
        Assert.Throws<FormatException>(() => FrameHistogram.Decode([1, 0, 129, 128, 128, 128, 128, 128, 128, 128, 128, 2]));
    }
}
