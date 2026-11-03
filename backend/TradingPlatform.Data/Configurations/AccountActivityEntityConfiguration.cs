using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Configurations;

public sealed class AccountActivityEntityConfiguration : IEntityTypeConfiguration<AccountActivityEntity>
{
    public void Configure(EntityTypeBuilder<AccountActivityEntity> builder)
    {
        builder.ToTable("AccountActivities", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_AccountActivities_Balance_NonNegative", "[BalanceAfter] >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.ActivityType).HasMaxLength(40).IsRequired();
        builder.Property(x => x.InstrumentSymbol).HasMaxLength(30);
        builder.Property(x => x.Description).HasMaxLength(300).IsRequired();
        builder.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        builder.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        builder.Property(x => x.BalanceAfter).HasColumnType("decimal(18,2)");
        builder.Property(x => x.ReferenceType).HasMaxLength(40).IsRequired();
        builder.Property(x => x.CreatedAtUtc).HasDefaultValueSql("SYSDATETIMEOFFSET()");

        builder.HasIndex(x => new { x.UserId, x.CreatedAtUtc })
            .HasDatabaseName("IX_AccountActivities_User_CreatedAtUtc");
        builder.HasIndex(x => new { x.AccountId, x.CreatedAtUtc })
            .HasDatabaseName("IX_AccountActivities_Account_CreatedAtUtc");
        builder.HasIndex(x => new { x.ReferenceType, x.ReferenceId, x.AccountId, x.ActivityType })
            .IsUnique()
            .HasDatabaseName("IX_AccountActivities_Reference_Account_Type");

        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
