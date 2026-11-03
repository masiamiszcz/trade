using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Configurations;

public sealed class CfdPositionEntityConfiguration : IEntityTypeConfiguration<CfdPositionEntity>
{
    public void Configure(EntityTypeBuilder<CfdPositionEntity> builder)
    {
        builder.ToTable("CfdPositions", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_CfdPositions_Quantity_Positive", "[Quantity] > 0");
            tableBuilder.HasCheckConstraint("CK_CfdPositions_ContractSize_Positive", "[ContractSize] > 0");
            tableBuilder.HasCheckConstraint("CK_CfdPositions_Leverage_Positive", "[Leverage] >= 1");
            tableBuilder.HasCheckConstraint("CK_CfdPositions_Prices_Positive", "[EntryPrice] > 0 AND ([ClosePrice] IS NULL OR [ClosePrice] > 0)");
            tableBuilder.HasCheckConstraint(
                "CK_CfdPositions_FinancialValues",
                "[NotionalValue] > 0 AND [InitialMargin] >= 0 AND [ReservedMargin] >= 0 AND [QuoteToAccountRateAtOpen] > 0");
            tableBuilder.HasCheckConstraint(
                "CK_CfdPositions_Closure_Fields",
                "([Status] = 1 AND [ClosedAtUtc] IS NULL AND [ClosePrice] IS NULL AND [RealizedPnl] IS NULL) OR ([Status] = 2 AND [ClosedAtUtc] IS NOT NULL AND [ClosePrice] IS NOT NULL AND [RealizedPnl] IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Symbol).HasMaxLength(30).IsRequired();
        builder.Property(x => x.QuoteCurrency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.AccountCurrency).HasMaxLength(3).IsRequired();
        builder.Property(x => x.Quantity).HasColumnType("decimal(18,8)");
        builder.Property(x => x.ContractSize).HasColumnType("decimal(18,8)");
        builder.Property(x => x.Leverage).HasColumnType("decimal(9,2)");
        builder.Property(x => x.EntryPrice).HasColumnType("decimal(18,8)");
        builder.Property(x => x.NotionalValue).HasColumnType("decimal(18,8)");
        builder.Property(x => x.InitialMargin).HasColumnType("decimal(18,8)");
        builder.Property(x => x.ReservedMargin).HasColumnType("decimal(18,8)");
        builder.Property(x => x.QuoteToAccountRateAtOpen).HasColumnType("decimal(18,8)");
        builder.Property(x => x.ClosePrice).HasColumnType("decimal(18,8)");
        builder.Property(x => x.RealizedPnl).HasColumnType("decimal(18,8)");
        builder.Property(x => x.OpenedAtUtc).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.AccountId, x.Status, x.OpenedAtUtc })
            .HasDatabaseName("IX_CfdPositions_Account_Status_OpenedAtUtc");
        builder.HasIndex(x => new { x.UserId, x.Symbol, x.Status })
            .HasDatabaseName("IX_CfdPositions_User_Symbol_Status");

        builder.HasOne(x => x.Account)
            .WithMany(x => x.CfdPositions)
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Instrument)
            .WithMany(x => x.CfdPositions)
            .HasForeignKey(x => x.InstrumentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.User)
            .WithMany(x => x.CfdPositions)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
