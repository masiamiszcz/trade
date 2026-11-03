using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Configurations;

public sealed class CfdInstrumentSpecificationEntityConfiguration
    : IEntityTypeConfiguration<CfdInstrumentSpecificationEntity>
{
    public void Configure(EntityTypeBuilder<CfdInstrumentSpecificationEntity> builder)
    {
        builder.ToTable("CfdInstrumentSpecifications", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint(
                "CK_CfdInstrumentSpecifications_ContractSize_Positive",
                "[ContractSize] > 0");
            tableBuilder.HasCheckConstraint(
                "CK_CfdInstrumentSpecifications_Leverage_Range",
                "[MinimumLeverage] >= 1 AND [MaximumLeverage] >= [MinimumLeverage]");
        });

        builder.HasKey(x => x.InstrumentId);

        builder.Property(x => x.ContractSize).HasColumnType("decimal(18,8)");
        builder.Property(x => x.MinimumLeverage).HasColumnType("decimal(9,2)");
        builder.Property(x => x.MaximumLeverage).HasColumnType("decimal(9,2)");

        builder.HasOne(x => x.Instrument)
            .WithOne(x => x.CfdSpecification)
            .HasForeignKey<CfdInstrumentSpecificationEntity>(x => x.InstrumentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
