using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Tenants.Domain;

namespace Platform.Modules.Tenants.Persistence;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("tenants");
        builder.HasKey(t => t.Id).HasName("pk_tenants");
        builder.HasIndex(t => t.Key).IsUnique().HasDatabaseName("ix_tenants_key");

        builder.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(t => t.Key).HasColumnName("key").HasMaxLength(Tenant.KeyMaxLength);
        builder.Property(t => t.Name).HasColumnName("name").HasMaxLength(Tenant.NameMaxLength);

        // An unknown stored value reads as suspended: fail closed.
        builder.Property(t => t.Status)
            .HasColumnName("status")
            .HasMaxLength(20)
            .HasConversion(
                status => status == TenantStatus.Active ? "active" : "suspended",
                value => value == "active" ? TenantStatus.Active : TenantStatus.Suspended);

        builder.Property(t => t.Locale).HasColumnName("locale").HasMaxLength(Tenant.LocaleMaxLength);
        builder.Property(t => t.TimeZone).HasColumnName("time_zone").HasMaxLength(Tenant.TimeZoneMaxLength);
        builder.Property(t => t.LocalCurrency)
            .HasColumnName("local_currency")
            .HasMaxLength(Tenant.CurrencyLength)
            .IsFixedLength();
        builder.Property(t => t.ReferenceCurrency)
            .HasColumnName("reference_currency")
            .HasMaxLength(Tenant.CurrencyLength)
            .IsFixedLength();
        builder.Property(t => t.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
