using CuMusicClub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CuMusicClub.Infrastructure.Data.Configurations;

public class RoomBusySlotConfiguration : IEntityTypeConfiguration<RoomBusySlot>
{
    public void Configure(EntityTypeBuilder<RoomBusySlot> builder)
    {
        builder.ToTable("room_busy_slot");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Id)
            .HasColumnType("uuid")
            .ValueGeneratedOnAdd();

        builder.Property(s => s.StartAt)
            .HasColumnType("timestamptz");

        builder.Property(s => s.EndAt)
            .HasColumnType("timestamptz");

        builder.Property(s => s.Title)
            .IsRequired()
            .HasMaxLength(512);

        builder.Property(s => s.FetchedAt)
            .HasColumnType("timestamptz");

        // Основной lookup — пересечения по времени
        builder.HasIndex(s => new { s.StartAt, s.EndAt })
            .HasDatabaseName("idx_room_busy_slot_range");
    }
}
