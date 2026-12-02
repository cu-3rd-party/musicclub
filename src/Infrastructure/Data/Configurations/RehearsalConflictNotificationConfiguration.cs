using CuMusicClub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CuMusicClub.Infrastructure.Data.Configurations;

public class RehearsalConflictNotificationConfiguration : IEntityTypeConfiguration<RehearsalConflictNotification>
{
    public void Configure(EntityTypeBuilder<RehearsalConflictNotification> builder)
    {
        builder.ToTable("rehearsal_conflict_notification");

        builder.HasKey(n => n.Id);

        builder.Property(n => n.Id)
            .HasColumnType("uuid")
            .ValueGeneratedOnAdd();

        builder.Property(n => n.BookingId)
            .HasColumnType("uuid");

        builder.Property(n => n.NotifiedAt)
            .HasColumnType("timestamptz");

        // Гарантия «максимум одно уведомление на бронь»
        builder.HasIndex(n => n.BookingId)
            .IsUnique()
            .HasDatabaseName("rehearsal_conflict_notification_booking_unique");

        builder.HasOne(n => n.Booking)
            .WithMany()
            .HasForeignKey(n => n.BookingId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
