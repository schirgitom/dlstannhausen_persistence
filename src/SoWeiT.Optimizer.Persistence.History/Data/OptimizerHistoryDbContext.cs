using Microsoft.EntityFrameworkCore;

namespace SoWeiT.Optimizer.Persistence.History.Data;

public sealed class OptimizerHistoryDbContext : DbContext
{
    public OptimizerHistoryDbContext(DbContextOptions<OptimizerHistoryDbContext> options)
        : base(options)
    {
    }

    public DbSet<OptimizerSessionEntry> Sessions => Set<OptimizerSessionEntry>();

    public DbSet<OptimizerRequestEntry> Requests => Set<OptimizerRequestEntry>();

    public DbSet<OptimizerRequestUserEntry> RequestUsers => Set<OptimizerRequestUserEntry>();

    public DbSet<CustomerEntry> Customers => Set<CustomerEntry>();

    public DbSet<OptimizerFieldDataEntry> FieldData => Set<OptimizerFieldDataEntry>();

    public DbSet<CustomerAvailabilityEntry> CustomerAvailability => Set<CustomerAvailabilityEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var customers = modelBuilder.Entity<CustomerEntry>();
        customers.ToTable("customers");
        customers.HasKey(x => x.Id);
        customers.Property(x => x.Id).ValueGeneratedOnAdd();
        customers.Property(x => x.Name).HasMaxLength(256).IsRequired();
        customers.Property(x => x.CustomerNumber).HasMaxLength(64);
        customers.Property(x => x.CreatedAtUtc).IsRequired();
        customers.HasIndex(x => x.Name).IsUnique();

        var sessions = modelBuilder.Entity<OptimizerSessionEntry>();
        sessions.ToTable("optimizer_sessions");
        sessions.HasKey(x => x.SessionId);
        sessions.Property(x => x.CreatedAtUtc).IsRequired();
        sessions.Property(x => x.N).IsRequired();
        sessions.Property(x => x.Sperrzeit1).IsRequired();
        sessions.Property(x => x.Sperrzeit2).IsRequired();
        sessions.Property(x => x.UseOrTools).IsRequired();
        sessions.Property(x => x.UseGreedyFallback).IsRequired();
        sessions.HasIndex(x => x.CreatedAtUtc);
        sessions.HasIndex(x => x.EndedAtUtc);

        var requests = modelBuilder.Entity<OptimizerRequestEntry>();
        requests.ToTable("optimizer_requests");
        requests.HasKey(x => x.Id);
        requests.Property(x => x.Id).ValueGeneratedOnAdd();
        requests.Property(x => x.SessionId).IsRequired();
        requests.Property(x => x.RequestType).HasMaxLength(128).IsRequired();
        requests.Property(x => x.RequestTimestamp).IsRequired();
        requests.Property(x => x.CreatedAtUtc).IsRequired();
        requests.Property(x => x.ConsumedPowerWatt);
        requests.Property(x => x.TotalRequiredPowerWatt);
        requests.HasIndex(x => x.SessionId);
        requests.HasIndex(x => x.RequestTimestamp);
        requests.HasOne(x => x.Session)
            .WithMany(x => x.Requests)
            .HasForeignKey(x => x.SessionId)
            .OnDelete(DeleteBehavior.Cascade);

        var users = modelBuilder.Entity<OptimizerRequestUserEntry>();
        users.ToTable("optimizer_request_users");
        users.HasKey(x => x.Id);
        users.Property(x => x.Id).ValueGeneratedOnAdd();
        users.Property(x => x.RequestEntryId).IsRequired();
        users.Property(x => x.UserIndex).IsRequired();
        users.Property(x => x.CustomerId).IsRequired();
        users.Property(x => x.RequiredPowerWatt).IsRequired();
        users.Property(x => x.IsSwitchAllowed).IsRequired();
        users.Property(x => x.FairnessFactor);
        users.Property(x => x.SwitchBudget);
        users.Property(x => x.ShouldSwitch);
        users.HasIndex(x => x.RequestEntryId);
        users.HasIndex(x => x.CustomerId);
        users.HasIndex(x => new { x.RequestEntryId, x.UserIndex }).IsUnique();
        users.HasOne(x => x.Request)
            .WithMany(x => x.Users)
            .HasForeignKey(x => x.RequestEntryId)
            .OnDelete(DeleteBehavior.Cascade);
        users.HasOne(x => x.Customer)
            .WithMany(x => x.RequestUsers)
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        var fieldData = modelBuilder.Entity<OptimizerFieldDataEntry>();
        fieldData.ToTable("optimizer_field_data");
        fieldData.HasKey(x => x.Id);
        fieldData.Property(x => x.Id).ValueGeneratedOnAdd();
        fieldData.Property(x => x.Timestamp).IsRequired();
        fieldData.Property(x => x.Station).HasMaxLength(256).IsRequired();
        fieldData.Property(x => x.Variable).HasMaxLength(256).IsRequired();
        fieldData.Property(x => x.Type).HasMaxLength(32).IsRequired();
        fieldData.Property(x => x.Value).IsRequired();
        fieldData.HasIndex(x => x.Timestamp);
        fieldData.HasIndex(x => new { x.Station, x.Variable, x.Timestamp });
        fieldData.HasIndex(x => new { x.CustomerId, x.Timestamp });
        fieldData.HasOne(x => x.Customer)
            .WithMany(x => x.FieldData)
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        var availability = modelBuilder.Entity<CustomerAvailabilityEntry>();
        availability.ToTable("customer_availability");
        availability.HasKey(x => x.Id);
        availability.Property(x => x.Id).ValueGeneratedOnAdd();
        availability.Property(x => x.CustomerId).IsRequired();
        availability.Property(x => x.Station).HasMaxLength(256).IsRequired();
        availability.Property(x => x.IsOnline).IsRequired();
        availability.Property(x => x.StartedAtUtc).IsRequired();
        availability.Property(x => x.LastObservedAtUtc).IsRequired();
        availability.HasIndex(x => new { x.CustomerId, x.StartedAtUtc });
        availability.HasIndex(x => x.CustomerId).IsUnique().HasFilter("\"EndedAtUtc\" IS NULL");
        availability.HasOne(x => x.Customer)
            .WithMany(x => x.Availability)
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
