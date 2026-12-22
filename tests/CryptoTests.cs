using System.Security.Cryptography;
using System.Text;

namespace AlvisHome.Tests;

static class CryptoTests
{
    static Task MesmoSegredoDosDoisLados()
    {
        for (int i = 0; i < 40; i++)
        {
            using var a = new Identity(); using var b = new Identity();
            Check.Same(44, a.Public.Length, "tamanho da chave");
            Check.That(a.Secret(b.Public).AsSpan().SequenceEqual(b.Secret(a.Public)), "segredo igual");
            using var again = new Identity(a.Export());
            Check.Same(a.Public, again.Public, "chave guardada");
        }
        foreach (var bad in new[] { "", "abc", new string('A', 44), Identity.Encode([5, .. new byte[32]]), Identity.Encode([2, .. Enumerable.Repeat((byte)255, 32)]) }) Check.That(!Identity.Valid(bad), "recusa " + bad);
        return Task.CompletedTask;
    }

    /// <summary>Vetor gerado com as funções de `CloudLink.java`, do app Android.</summary>
    static Task IgualAoAndroid()
    {
        using var pc = new Identity(Convert.FromBase64String("MEECAQAwEwYHKoZIzj0CAQYIKoZIzj0DAQcEJzAlAgEBBCC1RFiGtrIzgzu40EDuncYuSgfcgliZHKXr30p8MoL1UQ=="));
        Check.Same("A2jEpgjTt3towZLEIAqtmogyI0KbUJPJdXUgywuER1Y8", pc.Public, "chave pública");
        var secret = pc.Secret("A-ynBoRtAncbmIuJCHcS1YwyxOQSnJjDWcOeWLrkAnr9");
        const string salt = "opus-v1/a1a1a1a1-0000-4000-8000-000000000001/c3c3c3c3-0000-4000-8000-000000000003/d4d4d4d4-0000-4000-8000-000000000004";
        Check.Same("4d1c1dbb2829a4b4c8ee912d5f83f02ea70bbbfc1ed9833ec3235d967db664a4", Convert.ToHexStringLower(Identity.Derive(secret, salt, "topic")), "canal");
        Check.Same("116a6ca2c95a9193f9241a6492a633343a513e776637740c623fd22d9ca5cfa6", Convert.ToHexStringLower(Identity.Derive(secret, salt, "reply")), "chave da resposta");
        var plain = Envelope.Open(Identity.Derive(secret, salt, "request"), Identity.Decode("RFx6axDipAPcJdc2lhjDSzERanTm6pWqqg0ZKexuHlO9JsFroaiRzy91Y7uF-H4t0DHV7w=="), "");
        Check.Same("{\"ok\":\"tela do celular\"}", Encoding.UTF8.GetString(plain), "mensagem do celular");
        return Task.CompletedTask;
    }

    static async Task RegistroAlteradoOuForaDeOrdem()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        using var send = new Sealer(key); using var open = new Sealer(key); using var late = new Sealer(key);
        var one = send.Seal(7, "um"u8); var two = send.Seal(7, "dois"u8);
        var plain = open.Open(one);
        Check.That(plain[0] == 7 && plain.AsSpan(1).SequenceEqual("um"u8), "conteúdo");
        await Check.Fails<CryptographicException>(() => { late.Open(two); return Task.CompletedTask; }, "fora de ordem");
        two[3] ^= 1;
        await Check.Fails<CryptographicException>(() => { open.Open(two); return Task.CompletedTask; }, "alterado");
    }
}
