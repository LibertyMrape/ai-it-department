using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace AiItDepartment.Api.Platform;

/// <summary>
/// Chooses the database. SQLite in the data directory by default; PostgreSQL when <c>ConnectionStrings:Postgres</c>
/// or <c>DATABASE_URL</c> is set, so accounts and sign-ins survive restarts on hosts with no lasting disk.
/// </summary>
public static class DatabaseSetup
{
    /// <summary>The PostgreSQL schema that holds Vaultline's tables and keys.</summary>
    public const string Schema = "vaultline";

    /// <summary>The Npgsql connection string, or null when PostgreSQL isn't configured.</summary>
    public static string? PostgresConnection(IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var cs = config.GetConnectionString("Postgres");
        if (!string.IsNullOrWhiteSpace(cs)) return cs;
        var url = config["DATABASE_URL"];
        return string.IsNullOrWhiteSpace(url) ? null : FromUrl(url);
    }

    /// <summary>Turns a <c>postgres://user:pass@host:port/db</c> URL (as Render and Supabase give it) into a connection string.</summary>
    public static string FromUrl(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("postgres" or "postgresql"))
        {
            throw new InvalidOperationException("DATABASE_URL must look like postgres://user:password@host:5432/database.");
        }

        var user = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(user[0]),
            Password = user.Length > 1 ? Uri.UnescapeDataString(user[1]) : null,
            SslMode = uri.Query.Contains("sslmode=require", StringComparison.OrdinalIgnoreCase) ? SslMode.Require : SslMode.Prefer,
        };
        return builder.ConnectionString;
    }

    /// <summary>
    /// Brings the schema up to date. SQLite uses the migrations; PostgreSQL creates the tables from the model the first time,
    /// because the migrations were written for SQLite.
    /// </summary>
    public static async Task PrepareAsync(AppDbContext db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!db.Database.IsNpgsql())
        {
            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
            return;
        }

        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(ct).ConfigureAwait(false)) await creator.CreateAsync(ct).ConfigureAwait(false);
        await db.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS {Schema}", ct).ConfigureAwait(false);
        var tables = await db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = {Schema} AND table_name = 'AspNetUsers'")
            .SingleAsync(ct).ConfigureAwait(false);
        if (tables == 0) await creator.CreateTablesAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>Keeps the sign-in encryption keys in PostgreSQL, so people stay signed in across restarts and deploys.</summary>
public sealed class PostgresXmlRepository(string connectionString) : IXmlRepository
{
    private readonly Lazy<bool> ready = new(() =>
    {
        using var c = new NpgsqlConnection(connectionString);
        c.Open();
        using var cmd = new NpgsqlCommand(
            "CREATE SCHEMA IF NOT EXISTS " + DatabaseSetup.Schema + "; CREATE TABLE IF NOT EXISTS " + DatabaseSetup.Schema + ".data_protection_keys (friendly_name text PRIMARY KEY, xml text NOT NULL, created_at timestamptz NOT NULL DEFAULT now())", c);
        cmd.ExecuteNonQuery();
        return true;
    });

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        _ = ready.Value;
        using var c = new NpgsqlConnection(connectionString);
        c.Open();
        using var cmd = new NpgsqlCommand("SELECT xml FROM " + DatabaseSetup.Schema + ".data_protection_keys ORDER BY created_at", c);
        using var reader = cmd.ExecuteReader();
        var list = new List<XElement>();
        while (reader.Read()) list.Add(XElement.Parse(reader.GetString(0)));
        return list;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        _ = ready.Value;
        using var c = new NpgsqlConnection(connectionString);
        c.Open();
        using var cmd = new NpgsqlCommand(
            "INSERT INTO " + DatabaseSetup.Schema + ".data_protection_keys (friendly_name, xml) VALUES (@n, @x) ON CONFLICT (friendly_name) DO UPDATE SET xml = EXCLUDED.xml", c);
        cmd.Parameters.AddWithValue("n", friendlyName);
        cmd.Parameters.AddWithValue("x", element.ToString(SaveOptions.DisableFormatting));
        cmd.ExecuteNonQuery();
    }
}
