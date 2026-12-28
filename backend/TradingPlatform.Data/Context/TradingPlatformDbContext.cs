using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Entities;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Context;

public sealed class TradingPlatformDbContext(DbContextOptions<TradingPlatformDbContext> options) : DbContext(options)
{
    public DbSet<MarketAssetEntity> MarketAssets => Set<MarketAssetEntity>();
    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<AdminEntity> Admins => Set<AdminEntity>();
    public DbSet<AccountEntity> Accounts => Set<AccountEntity>();
    public DbSet<InstrumentEntity> Instruments => Set<InstrumentEntity>();
    public DbSet<PositionEntity> Positions => Set<PositionEntity>();
    public DbSet<CryptoTransactionEntity> CryptoTransactions => Set<CryptoTransactionEntity>();
    public DbSet<AccountActivityEntity> AccountActivities => Set<AccountActivityEntity>();
    public DbSet<CfdInstrumentSpecificationEntity> CfdInstrumentSpecifications => Set<CfdInstrumentSpecificationEntity>();
    public DbSet<CfdPositionEntity> CfdPositions => Set<CfdPositionEntity>();
    public DbSet<CfdTransactionEntity> CfdTransactions => Set<CfdTransactionEntity>();
    public DbSet<AccountTransferEntity> AccountTransfers => Set<AccountTransferEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();
    public DbSet<AdminInvitationEntity> AdminInvitations => Set<AdminInvitationEntity>();
    public DbSet<AdminAuditLogEntity> AdminAuditLogs => Set<AdminAuditLogEntity>();
    public DbSet<AdminRequestEntity> AdminRequests => Set<AdminRequestEntity>();
    public DbSet<AdminRequestCommentEntity> AdminRequestComments => Set<AdminRequestCommentEntity>();
    public DbSet<RegistrationLogEntity> RegistrationLogs => Set<RegistrationLogEntity>();
    public DbSet<Core.Entities.ExchangeRateEntity> ExchangeRates => Set<Core.Entities.ExchangeRateEntity>();
    public DbSet<CandleEntity> Candles => Set<CandleEntity>();
    public DbSet<AssetMappingEntity> AssetMappings => Set<AssetMappingEntity>();
    public DbSet<CfdChartViewEntity> CfdChartViews => Set<CfdChartViewEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TradingPlatformDbContext).Assembly);

        modelBuilder.Entity<CandleEntity>(entity =>
        {
            entity.HasIndex(c => new { c.Symbol, c.Source, c.IntervalMinutes, c.OpenTime })
                .IsUnique()
                .HasDatabaseName("IX_Candles_Symbol_Source_Interval_OpenTime");
        });

        modelBuilder.Entity<AssetMappingEntity>(entity =>
        {
            entity.HasIndex(a => new { a.Symbol, a.CoingeckoId })
                .IsUnique()
                .HasDatabaseName("IX_AssetMappings_Symbol_CoingeckoId");
        });
    }
}
