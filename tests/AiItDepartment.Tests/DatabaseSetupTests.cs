using AiItDepartment.Api.Platform;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace AiItDepartment.Tests;

public class DatabaseSetupTests
{
    [Fact]
    public void FromUrl_ReadsRenderStyleAddress()
    {
        var b = new NpgsqlConnectionStringBuilder(DatabaseSetup.FromUrl("postgres://vault:p%40ss@db.example.com:6543/vaultline?sslmode=require"));
        Assert.Equal("db.example.com", b.Host);
        Assert.Equal(6543, b.Port);
        Assert.Equal("vaultline", b.Database);
        Assert.Equal("vault", b.Username);
        Assert.Equal("p@ss", b.Password);
        Assert.Equal(SslMode.Require, b.SslMode);
    }

    [Fact]
    public void FromUrl_DefaultsPortAndRejectsOtherSchemes()
    {
        Assert.Equal(5432, new NpgsqlConnectionStringBuilder(DatabaseSetup.FromUrl("postgresql://u:p@host/db")).Port);
        Assert.Throws<InvalidOperationException>(() => DatabaseSetup.FromUrl("mysql://u:p@host/db"));
    }

    [Fact]
    public void NoPostgresSettings_KeepsSqlite() =>
        Assert.Null(DatabaseSetup.PostgresConnection(new ConfigurationBuilder().Build()));
}
