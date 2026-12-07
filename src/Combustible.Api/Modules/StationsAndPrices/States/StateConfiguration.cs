using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.StationsAndPrices.States;

public class StateConfiguration : IEntityTypeConfiguration<State>
{
    public void Configure(EntityTypeBuilder<State> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.CveEnt).IsRequired().HasMaxLength(2).IsFixedLength();
        builder.Property(s => s.Name).IsRequired().HasMaxLength(60);

        builder.HasIndex(s => s.CveEnt).IsUnique();

        builder.HasData(StateSeed.All);
    }
}