using Lastro.Core.Thermal;

namespace Lastro.Core.Tests;

public class ThermalBufferTests
{
    [Theory]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(513)]
    [InlineData(1027)]
    public void Troca_de_buffer_preserva_lacunas_e_causas(int n)
    {
        var t = Enumerable.Range(0, n).Select(i => 5000L * i).ToArray();
        var all = t.Select(x => (long?)(x % 37)).ToArray();
        var mixed = all.Select((v, i) => i % 2 == 0 ? v : null).ToArray();
        var why = mixed.Select((v, i) => (byte)(v.HasValue ? 0 : i % 4 + 1)).ToArray();
        var block = new Block(0, 1, t, [all, mixed], [new byte[n], why]);
        foreach (bool compress in new[] { false, true })
        {
            var result = BlockCodec.Decode(BlockCodec.Encode(block, compress));
            Assert.Equal(t, result.T);
            Assert.Equal(all, result.Cols[0]);
            Assert.Equal(mixed, result.Cols[1]);
            Assert.Equal(why, result.Why![1]);
        }
    }
}
