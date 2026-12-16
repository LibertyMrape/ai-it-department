using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AiItDepartment.Api.Platform;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityUserContext<ApplicationUser>(options)
{
    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<MonitoredSite> Sites => Set<MonitoredSite>();
    public DbSet<Office> Offices => Set<Office>();
    public DbSet<CheckRun> CheckRuns => Set<CheckRun>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<ComplianceState> Compliance => Set<ComplianceState>();
    public DbSet<FixJob> FixJobs => Set<FixJob>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    public DbSet<HelpRequest> HelpRequests => Set<HelpRequest>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);
        // On PostgreSQL keep every table in a private schema, never "public", which hosts such as Supabase publish through their web API.
        if (Database.IsNpgsql()) builder.HasDefaultSchema(DatabaseSetup.Schema);

        builder.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.FullName).HasMaxLength(120);
            e.HasIndex(u => u.OrganisationId);
        });
        builder.Entity<Organisation>(e =>
        {
            e.Property(o => o.Name).HasMaxLength(120);
            e.Property(o => o.Sector).HasMaxLength(60);
        });
        builder.Entity<MonitoredSite>(e =>
        {
            e.Property(s => s.Domain).HasMaxLength(253);
            e.HasIndex(s => new { s.OrganisationId, s.Domain }).IsUnique();
            e.HasIndex(s => s.NextScanAt);
        });
        builder.Entity<Office>(e =>
        {
            e.Property(o => o.Name).HasMaxLength(80);
            e.Property(o => o.TokenHash).HasMaxLength(64);
            e.HasIndex(o => o.TokenHash).IsUnique();
            e.HasIndex(o => o.OrganisationId);
        });
        builder.Entity<CheckRun>(e =>
        {
            e.HasIndex(c => new { c.OrganisationId, c.Kind, c.CreatedAt });
            e.HasIndex(c => c.SiteId);
            e.HasIndex(c => c.OfficeId);
        });
        builder.Entity<Alert>(e =>
        {
            e.Property(a => a.Key).HasMaxLength(200);
            e.HasIndex(a => new { a.OrganisationId, a.Key, a.ResolvedAt });
        });
        builder.Entity<ComplianceState>(e => e.HasKey(c => new { c.OrganisationId, c.Framework }));
        builder.Entity<FixJob>(e =>
        {
            e.HasIndex(j => new { j.OfficeId, j.Status });
            e.HasIndex(j => j.OrganisationId);
        });
        builder.Entity<Organisation>(e => e.Property(o => o.AllowedNetworks).HasMaxLength(1000));
        builder.Entity<HelpRequest>(e =>
        {
            e.Property(h => h.Message).HasMaxLength(2000);
            e.HasIndex(h => new { h.OrganisationId, h.UserId, h.Topic, h.CreatedAt });
        });
        builder.Entity<AuditEntry>(e =>
        {
            e.Property(a => a.Action).HasMaxLength(80);
            e.HasIndex(a => new { a.OrganisationId, a.CreatedAt });
        });
    }
}
