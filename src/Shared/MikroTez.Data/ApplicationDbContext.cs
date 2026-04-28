using Microsoft.EntityFrameworkCore;
using MikroTez.Data.Entities;

namespace MikroTez.Data;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

    public DbSet<GecisKayit> GecisKayitlari => Set<GecisKayit>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GecisKayit>(e =>
        {
            e.ToTable("GecisKayit");
            e.HasKey(g => g.SiraNo);
            e.Property(g => g.SiraNo).ValueGeneratedNever();
            e.Property(g => g.GecisTip).HasMaxLength(50);
            e.Property(g => g.Saat).HasMaxLength(10);
            e.Property(g => g.CardID).HasMaxLength(50);
            e.Property(g => g.TcNo).HasMaxLength(50);
        });
    }
}
