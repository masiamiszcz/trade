using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Configurations;

public sealed class AdminRequestCommentEntityConfiguration
    : IEntityTypeConfiguration<AdminRequestCommentEntity>
{
    public void Configure(EntityTypeBuilder<AdminRequestCommentEntity> builder)
    {
        builder.ToTable("AdminRequestComments");
        builder.HasKey(comment => comment.Id);

        builder.Property(comment => comment.Id)
            .ValueGeneratedNever();

        builder.Property(comment => comment.Text)
            .HasMaxLength(2000)
            .IsRequired();

        builder.Property(comment => comment.Kind)
            .HasMaxLength(20)
            .HasConversion<string>()
            .IsRequired();

        builder.Property(comment => comment.CreatedAtUtc)
            .IsRequired()
            .HasDefaultValueSql("SYSDATETIMEOFFSET()");

        builder.HasOne(comment => comment.Request)
            .WithMany(request => request.Comments)
            .HasForeignKey(comment => comment.AdminRequestId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(comment => comment.AuthorAdmin)
            .WithMany()
            .HasForeignKey(comment => comment.AuthorAdminId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(comment => new { comment.AdminRequestId, comment.CreatedAtUtc, comment.Id })
            .HasDatabaseName("IX_AdminRequestComments_Request_CreatedAt_Id");

        builder.HasIndex(comment => comment.AuthorAdminId)
            .HasDatabaseName("IX_AdminRequestComments_AuthorAdminId");
    }
}
