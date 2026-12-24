using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>
/// Read-only view of the corporate cards database. That database is owned elsewhere: this context has no
/// migrations and nothing is ever saved through it.
/// </summary>
public class CorporateDbContext(DbContextOptions<CorporateDbContext> options) : DbContext(options)
{
    public DbSet<CorporateCustomer> Customers => Set<CorporateCustomer>();

    public DbSet<CorporateNationality> Nationalities => Set<CorporateNationality>();

    public DbSet<CorporateUserRow> Users => Set<CorporateUserRow>();

    public DbSet<CorporateCardRow> Cards => Set<CorporateCardRow>();

    public DbSet<CorporateAssignedCardRow> AssignedCards => Set<CorporateAssignedCardRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CorporateCustomer>(customer =>
        {
            customer.ToTable("Customers", "dbo");
            customer.Property(c => c.Name).HasMaxLength(250).IsUnicode(false);
            customer.Property(c => c.Rfc).HasColumnName("RFC").HasMaxLength(20).IsUnicode(false);
        });
        modelBuilder.Entity<CorporateNationality>(nationality =>
        {
            nationality.ToTable("CatNationalities", "dbo");
            nationality.Property(n => n.CountryCode).HasMaxLength(10).IsUnicode(false);
        });
        modelBuilder.Entity<CorporateUserRow>(user =>
        {
            user.ToTable("Users", "dbo");
            user.Property(u => u.Name).HasMaxLength(250).IsUnicode(false);
            user.Property(u => u.Email).HasMaxLength(250).IsUnicode(false);
        });
        modelBuilder.Entity<CorporateCardRow>(card =>
        {
            card.ToTable("Cards", "dbo");
            card.Property(c => c.CardNumber).HasMaxLength(16).IsUnicode(false);
        });
        modelBuilder.Entity<CorporateAssignedCardRow>().ToTable("AssignedCards", "dbo");
    }
}

/// <summary>Only the columns of the corporate <c>Customers</c> table that this service reads.</summary>
public class CorporateCustomer
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public string? Rfc { get; init; }

    public bool Active { get; init; }

    public Guid? IdNationality { get; init; }
}

/// <summary>Only the columns of the corporate <c>CatNationalities</c> table that this service reads.</summary>
public class CorporateNationality
{
    public Guid Id { get; init; }

    public string? CountryCode { get; init; }
}

/// <summary>Only the columns of the corporate <c>Users</c> table that this service reads.</summary>
public class CorporateUserRow
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public string? Email { get; init; }

    public bool Active { get; init; }

    public Guid IdRol { get; init; }

    public Guid? IdCustomer { get; init; }
}

/// <summary>Only the columns of the corporate <c>Cards</c> table that this service reads. <c>CardNumber</c> is the QR number.</summary>
public class CorporateCardRow
{
    public Guid Id { get; init; }

    public required string CardNumber { get; init; }

    public bool Active { get; init; }

    public Guid IdCardUse { get; init; }
}

/// <summary>Only the columns of the corporate <c>AssignedCards</c> table that this service reads.</summary>
public class CorporateAssignedCardRow
{
    public Guid Id { get; init; }

    public Guid IdCard { get; init; }

    public Guid? IdUser { get; init; }

    public bool Active { get; init; }
}