using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

public class ClientConfiguration : IEntityTypeConfiguration<Client>
{
    public void Configure(EntityTypeBuilder<Client> builder)
    {
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.ExternalId).IsRequired().HasMaxLength(100);
        builder.Property(c => c.Name).IsRequired().HasMaxLength(200);
        builder.Property(c => c.CountryCode).IsRequired().HasMaxLength(2).IsUnicode(false);
        builder.Property(c => c.ActivatedBy).IsRequired().HasMaxLength(100);

        builder.HasIndex(c => c.ExternalId).IsUnique();
    }
}