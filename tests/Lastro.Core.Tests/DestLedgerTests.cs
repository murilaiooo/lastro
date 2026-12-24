using System.Net;
using Lastro.Core;

namespace Lastro.Core.Tests;

public sealed class DestLedgerTests
{
    private static UInt128 K(string ip) => Domains.Key(IPAddress.Parse(ip));

    [Theory]
    [InlineData("r3---sn-abc.googlevideo.com", "googlevideo.com")]
    [InlineData("www.uol.com.br", "uol.com.br")]
    [InlineData("api.steampowered.com.", "steampowered.com")]
    [InlineData("bbc.co.uk", "bbc.co.uk")]
    [InlineData("NAS.local", "")]
    [InlineData("localhost", "")]
    [InlineData("1.2.3.4", "")]
    [InlineData("4.3.2.1.in-addr.arpa", "")]
    public void Dominio_reduzido(string host, string site) => Assert.Equal(site, Domains.Site(host));

    [Fact]
    public void Resposta_do_DNS_vira_os_mesmos_numeros_do_evento_de_rede()
    {
        var l = Domains.Addresses("2606:4700::6810:84e5;::ffff:104.16.132.229;type:  5 alias.example.com;");
        Assert.Equal([K("2606:4700::6810:84e5"), K("104.16.132.229")], l);
        // IPv4 na ordem da rede, lido como número: o primeiro byte é o baixo, como no evento
        Assert.Equal(104u | 16u << 8 | 132u << 16 | 229u << 24, (uint)K("104.16.132.229"));
    }

    [Fact]
    public void Separa_confirmado_inferido_e_sem_nome_sem_guardar_endereco()
    {
        var d = new DestLedger();
        d.Resolved(10, "cdn.jogo.com", "::ffff:1.1.1.1;", 0);
        d.Resolved(20, "store.loja.com", "::ffff:2.2.2.2;", 0);
        d.Bytes(10, K("192.168.0.5"), K("1.1.1.1"), 100, 10);  // o próprio programa pediu
        d.Bytes(10, K("2.2.2.2"), K("192.168.0.5"), 50, 5);    // outro programa pediu
        d.Bytes(10, K("192.168.0.5"), K("9.9.9.9"), 7, 0);     // ninguém pediu
        var l = d.Take(1000).OrderBy(x => x.Kind).ToList();
        Assert.Equal([("jogo.com", DestKind.Confirmed, 100L), ("loja.com", DestKind.Inferred, 50L), ("", DestKind.Unidentified, 7L)], l.Select(x => (x.Site, x.Kind, x.RxB)));
        Assert.Empty(d.Take(1000));
    }

    [Fact]
    public void Endereco_com_dois_nomes_vira_inferido_e_nome_velho_e_esquecido()
    {
        var d = new DestLedger();
        d.Resolved(10, "a.um.com", "::ffff:3.3.3.3;", 0);
        d.Resolved(10, "b.dois.com", "::ffff:3.3.3.3;", 1);
        d.Bytes(10, K("3.3.3.3"), K("10.0.0.2"), 1, 1);
        Assert.Equal(DestKind.Inferred, Assert.Single(d.Take(2)).Kind);
        d.Take(DestLedger.KeepMs + 10);
        d.Bytes(10, K("3.3.3.3"), K("10.0.0.2"), 1, 1);
        Assert.Equal(DestKind.Unidentified, Assert.Single(d.Take(DestLedger.KeepMs + 20)).Kind);
    }
    [Fact]
    public void Eventos_com_nome_nao_alocam_depois_do_aquecimento()
    {
        var d = new DestLedger();
        var ip = K("1.1.1.1");
        d.Resolved(1, "example.com", "::ffff:1.1.1.1;", 0);
        d.Resolved(2, "example.com", "::ffff:1.1.1.1;", 1);
        for (int i = 0; i < 100; i++) d.Bytes(1, ip, 0, 1, 2);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) d.Bytes(1, ip, 0, 1, 2);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(new DestUse(1, "example.com", DestKind.Confirmed, 200, 400), Assert.Single(d.Take(2)));
    }

    [Fact]
    public void Limite_de_enderecos_preserva_bytes_e_volta_a_aceitar_apos_expirar()
    {
        var d = new DestLedger();
        for (int i = 0; i < 50000; i++)
            d.Resolved(1, "example.com", $"::ffff:10.0.{i / 256}.{i % 256};", 0);
        d.Resolved(1, "example.com", "::ffff:1.1.1.1;", 1);
        d.Bytes(1, K("1.1.1.1"), 0, 7, 3);
        Assert.Equal(new DestUse(1, "", DestKind.Unidentified, 7, 3), Assert.Single(d.Take(DestLedger.KeepMs + 2)));
        d.Resolved(1, "example.com", "::ffff:1.1.1.1;", DestLedger.KeepMs + 3);
        d.Bytes(1, K("1.1.1.1"), 0, 7, 3);
        Assert.Equal(DestKind.Confirmed, Assert.Single(d.Take(DestLedger.KeepMs + 4)).Kind);
    }
}
