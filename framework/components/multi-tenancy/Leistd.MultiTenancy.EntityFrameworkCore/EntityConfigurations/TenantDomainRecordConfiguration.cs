using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Leistd.MultiTenancy.EntityFrameworkCore.Entities;
using Leistd.MultiTenancy.Stores;

namespace Leistd.MultiTenancy.EntityFrameworkCore.EntityConfigurations;

/// <summary>租户域名的 EF Core 配置。</summary>
/// <remarks>站点域名全平台唯一（按种类过滤的唯一索引），登录邮箱域名可被多个租户共用；同一租户同种同名只有一行。</remarks>
public class TenantDomainRecordConfiguration : IEntityTypeConfiguration<TenantDomainRecord>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<TenantDomainRecord> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(TenantDomainNames.MaxLength);

        // 同列的几条索引必须具名，否则 EF 按列合并成一条
        builder.HasIndex(x => new { x.Kind, x.Name }, "IX_TenantDomainRecord_SiteHost")
            .IsUnique()
            .HasFilter($"\"{nameof(TenantDomainRecord.Kind)}\" = {(int)TenantDomainKind.SiteHost}");

        builder.HasIndex(x => new { x.Kind, x.Name }, "IX_TenantDomainRecord_Lookup");

        builder.HasIndex(x => new { x.TenantId, x.Kind, x.Name }, "IX_TenantDomainRecord_Tenant")
            .IsUnique();

        builder.HasOne<TenantRecord>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
