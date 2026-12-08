using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>
/// Read-only view of the corporate cards database. That database is owned elsewhere: this context has no
/// migrations and nothing is ever saved through it.
/// </summary>
public class CorporateDbContext(DbContextOptions<CorporateDbContext> options) : DbContext(options)
{
    public DbSet<CorporateCustomer> Customers => Set<CorporateCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<CorporateCustomer>(customer =>
        {
            customer.ToTable("Customers", "dbo");
            customer.Property(c => c.Name).HasMaxLength(250).IsUnicode(false);
            customer.Property(c => c.Rfc).HasColumnName("RFC").HasMaxLength(20).IsUnicode(false);
        });
}

/// <summary>Only the columns of the corporate <c>Customers</c> table that this service reads.</summary>
public class CorporateCustomer
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public string? Rfc { get; init; }

    public bool Active { get; init; }
}