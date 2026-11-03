using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Configurations;

public sealed class CfdTransactionEntityConfiguration : IEntityTypeConfiguration<CfdTransactionEntity>
{
    public void Configure(EntityTypeBuilder<CfdTransactionEntity> builder)
    {
        builder.ToTable("CfdTransactions", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_CfdTransactions_Quantity_Positive", "[Quantity] > 0");
            tableBuilder.HasCheckConstraint("CK_CfdTransactions_ExecutionPrice_Positive", "[ExecutionPrice] > 0");
            tableBuilder.HasCheckConstraint("CK_CfdTransactions_Leverage_Positive", "[Leverage] >= 1");
            tableBuilder.HasCheckConstraint(
                "CK_CfdTransactions_FinancialValues_NonNegative",
                "[NotionalValue] >= 0 AND [MarginAmount] >= 0 AND [QuoteToAccountRate] > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Symbol).HasMaxLength(30).IsRequired();
        builder.Property(x => x.QuoteCurrency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        builder.Property(x => x.Quantity).HasColumnType("decimal(18,8)");
        builder.Property(x => x.ExecutionPrice).HasColumnType("decimal(18,8)");
        builder.Property(x => x.Leverage).HasColumnType("decimal(9,2)");
        builder.Property(x => x.NotionalValue).HasColumnType("decimal(18,8)");
        builder.Property(x => x.MarginAmount).HasColumnType("decimal(18,8)");
        builder.Property(x => x.RealizedPnl).HasColumnType("decimal(18,8)");
        builder.Property(x => x.QuoteToAccountRate).HasColumnType("decimal(18,8)");
        builder.Property(x => x.CreatedAtUtc).HasDefaultValueSql("SYSDATETIMEOFFSET()");

        builder.HasIndex(x => new { x.AccountId, x.CreatedAtUtc })
            .HasDatabaseName("IX_CfdTransactions_Account_CreatedAtUtc");
        builder.HasIndex(x => new { x.UserId, x.Symbol, x.CreatedAtUtc })
            .HasDatabaseName("IX_CfdTransactions_User_Symbol_CreatedAtUtc");

        builder.HasOne(x => x.Position)
            .WithMany(x => x.Transactions)
            .HasForeignKey(x => x.PositionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Instrument)
            .WithMany()
            .HasForeignKey(x => x.InstrumentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
