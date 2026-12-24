using Lastro.Contracts;

namespace Lastro.Storage.Tests;

public sealed class OpTests
{
    [Fact]
    public void Cada_comando_do_pipe_tem_numero_proprio()
    {
        var values = Enum.GetValues<Op>().Select(o => (ushort)o).ToArray();
        Assert.Equal(values.Length, values.Distinct().Count());
    }
}
