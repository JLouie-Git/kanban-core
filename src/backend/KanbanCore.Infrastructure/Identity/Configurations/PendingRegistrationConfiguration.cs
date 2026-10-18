using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Identity.Configurations;

public sealed class PendingRegistrationConfiguration : IEntityTypeConfiguration<PendingRegistration>
{
    public void Configure(EntityTypeBuilder<PendingRegistration> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Email).HasMaxLength(254).IsRequired();
        builder.Property(x => x.NormalizedEmail).HasMaxLength(256).IsRequired();
        builder.Property(x => x.SessionHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.OtpHash).HasMaxLength(64);
        builder.Property(registration => registration.VerificationRequestIds)
            .HasDefaultValue(Array.Empty<Guid>());
        builder.Property(registration => registration.Version)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();
        builder.HasIndex(x => x.NormalizedEmail);
        builder.HasIndex(x => x.ExpiresAt);
    }
}

public sealed class RegistrationEmailThrottleConfiguration : IEntityTypeConfiguration<RegistrationEmailThrottle>
{
    public void Configure(EntityTypeBuilder<RegistrationEmailThrottle> builder)
    {
        builder.HasKey(x => x.NormalizedEmail);
        builder.Property(x => x.NormalizedEmail).HasMaxLength(256);
        builder.HasIndex(x => x.LastSentAt);
    }
}
