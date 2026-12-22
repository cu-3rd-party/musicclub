using CuMusicClub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CuMusicClub.Infrastructure.Data.Configurations;

public class RehearsalEventConfiguration : IEntityTypeConfiguration<RehearsalEvent>
{
    public void Configure(EntityTypeBuilder<RehearsalEvent> builder)
    {
        builder.ToTable("rehearsal_event");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedOnAdd();

        builder.Property(e => e.Uid)
            .HasColumnName("uid")
            .IsRequired()
            .HasMaxLength(512);

        builder.HasIndex(e => e.Uid)
            .IsUnique();

        builder.Property(e => e.StartsAt)
            .HasColumnName("starts_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.HasIndex(e => e.StartsAt);

        builder.Property(e => e.EndsAt)
            .HasColumnName("ends_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(e => e.Summary)
            .HasColumnName("summary")
            .IsRequired()
            .HasMaxLength(1024);

        builder.Property(e => e.Title)
            .HasColumnName("title")
            .HasMaxLength(512);

        builder.Property(e => e.Artist)
            .HasColumnName("artist")
            .HasMaxLength(512);

        builder.Property(e => e.SongId)
            .HasColumnName("song_id")
            .HasColumnType("uuid");

        builder.HasIndex(e => e.SongId);

        builder.HasOne(e => e.Song)
            .WithMany()
            .HasForeignKey(e => e.SongId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Property(e => e.IsClubEvent)
            .HasColumnName("is_club_event")
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(e => e.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .HasDefaultValueSql("NOW()");
    }
}
