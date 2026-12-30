using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FakeUps;
using NutClient.Core;

namespace NutClient.Tests;

public class ProtocolTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    [Theory]
    [InlineData("VAR ups a \"b c\"", new[] { "VAR", "ups", "a", "b c" })]
    [InlineData("VAR ups a \"say \\\"hi\\\" \\\\\"", new[] { "VAR", "ups", "a", "say \"hi\" \\" })]
    [InlineData("VAR ups a \"\"", new[] { "VAR", "ups", "a", "" })]
    public void Tokenizer(string line, string[] expected) => Assert.Equal(expected, NutConnection.Tokenize(line));

    [Fact]
    public async Task Reads_and_logs_in()
    {
        using var server = new FakeNutServer();
        await using var c = await NutConnection.ConnectAsync("127.0.0.1", server.Port, TlsMode.Automatic, Timeout);
        Assert.False(c.IsEncrypted);
        Assert.Equal([new NutUps("ups", "Fake UPS")], await c.ListUpsAsync());
        Assert.Equal("Back \"Power\" 1500", (await c.ListVarsAsync("ups"))["ups.model"]);
        await c.LoginAsync("ups", server.User, server.Password);
        Assert.Equal(1, server.Logins);
        Assert.Equal("UNKNOWN-UPS", (await Assert.ThrowsAsync<NutProtocolException>(() => c.ListVarsAsync("x"))).Code);
        server.Error = "DATA-STALE";
        Assert.Equal("DATA-STALE", (await Assert.ThrowsAsync<NutProtocolException>(() => c.ListVarsAsync("ups"))).Code);
        await c.LogoutAsync();
    }

    [Fact]
    public async Task Tls()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var created = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        using var certificate = X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
        using var server = new FakeNutServer { Certificate = certificate };

        await using var c = await NutConnection.ConnectAsync("127.0.0.1", server.Port, TlsMode.Required, Timeout);
        Assert.True(c.IsEncrypted);
        Assert.NotEmpty(await c.ListVarsAsync("ups"));
        await Assert.ThrowsAsync<AuthenticationException>(() =>
            NutConnection.ConnectAsync("127.0.0.1", server.Port, TlsMode.RequiredVerified, Timeout));

        using var plain = new FakeNutServer();
        await Assert.ThrowsAsync<NutProtocolException>(() =>
            NutConnection.ConnectAsync("127.0.0.1", plain.Port, TlsMode.Required, Timeout));
    }

    [Fact]
    public async Task Silent_server_times_out()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        await Assert.ThrowsAsync<TimeoutException>(() => NutConnection.ConnectAsync("127.0.0.1",
            ((IPEndPoint)listener.LocalEndpoint).Port, TlsMode.Automatic, TimeSpan.FromMilliseconds(300)));
    }
}
