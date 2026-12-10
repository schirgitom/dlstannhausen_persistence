using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using SoWeiT.Optimizer.Persistence.History.Data;
using SoWeiT.Optimizer.Persistence.History.Persistence;

namespace SoWeiT.Optimizer.Tests;

public sealed class OptimizerFieldDataTests
{
    [Theory]
    [InlineData("CustomerMeter", "12345")]
    [InlineData("PvYield", null)]
    [InlineData("StationConsumption", null)]
    [InlineData("DirectLinePower", null)]
    [InlineData("DirectLineTotalConsumptionWatt", "12345")]
    [InlineData("HouseTotalConsumptionWatt", "12345")]
    public void FieldDataMessage_DeserializesAllTypes(string type, string? customer)
    {
        var json = JsonSerializer.Serialize(new
        {
            Station = "Station01",
            Variable = "Power",
            Value = 22.4,
            Type = type,
            Timestamp = "2026-10-11T12:00:00+02:00",
            Customer = customer
        });

        var data = JsonSerializer.Deserialize<OptimizerFieldData>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(data);
        Assert.Equal(type, data.Type);
        Assert.Equal(customer, data.Customer);
        Assert.Equal(22.4, data.Value);
        Assert.Equal(new DateTimeOffset(2026, 10, 11, 10, 0, 0, TimeSpan.Zero), data.Timestamp?.ToUniversalTime());
        Assert.Null(data.Valid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FieldDataMessage_DeserializesAvailabilityWithoutValue(bool valid)
    {
        var json = $$"""
                     {"Station":"Station01","Variable":"RequiredPowerWatt","Type":"CustomerMeter","Customer":"12345","Timestamp":"2026-10-11T12:00:00+02:00","Valid":{{valid.ToString().ToLowerInvariant()}}}
                     """;

        var data = JsonSerializer.Deserialize<OptimizerFieldData>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(data);
        Assert.Null(data.Value);
        Assert.Equal(valid, data.Valid);
    }

    [Theory]
    [InlineData("Schaltzustand", true, 1d)]
    [InlineData("Schaltzustand", false, 0d)]
    [InlineData("CustomerMeter", false, 0d)]
    public void SwitchStateMessage_DeserializesBooleanValue(string type, bool switchedOn, double expected)
    {
        var json = $$"""
                     {"station":"Kunde_1","variable":"Schaltzustand","type":"{{type}}","customer":"12345","timestamp":"2026-10-23T10:04:30+02:00","value":{{switchedOn.ToString().ToLowerInvariant()}},"valid":true}
                     """;

        var data = OptimizerFieldData.Deserialize(System.Text.Encoding.UTF8.GetBytes(json),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(expected, data.Value);
        Assert.True(data.Valid);
        Assert.Equal("12345", data.Customer);
    }

    [Fact]
    public void NonSwitchMessage_RejectsBooleanValue()
    {
        const string json = """{"Station":"Station01","Variable":"PowerWatt","Type":"PvYield","Timestamp":"2026-10-23T10:04:30Z","Value":false}""";

        Assert.Throws<JsonException>(() => OptimizerFieldData.Deserialize(
            System.Text.Encoding.UTF8.GetBytes(json), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Theory]
    [InlineData(null, "Power", 1.0, "PvYield", "2026-10-11T12:00:00Z", null)]
    [InlineData("Station01", null, 1.0, "PvYield", "2026-10-11T12:00:00Z", null)]
    [InlineData("Station01", "Power", null, "PvYield", "2026-10-11T12:00:00Z", null)]
    [InlineData("Station01", "Power", double.NaN, "PvYield", "2026-10-11T12:00:00Z", null)]
    [InlineData("Station01", "Power", 1.0, "Unknown", "2026-10-11T12:00:00Z", null)]
    [InlineData("Station01", "Power", 1.0, "PvYield", null, null)]
    [InlineData("Station01", "Power", 1.0, "CustomerMeter", "2026-10-11T12:00:00Z", null)]
    [InlineData("Station01", "Power", 1.0, "PvYield", "2026-10-11T12:00:00Z", "12345")]
    [InlineData("Station01", "TotalConsumptionWatt", 1.0, "DirectLineTotalConsumptionWatt", "2026-10-11T12:00:00Z", null)]
    [InlineData("Station01", "TotalConsumptionWatt", 1.0, "HouseTotalConsumptionWatt", "2026-10-11T12:00:00Z", null)]
    [InlineData("Station01", "PowerWatt", 1.0, "DirectLineTotalConsumptionWatt", "2026-10-11T12:00:00Z", "12345")]
    [InlineData("Station01", "PowerWatt", 1.0, "HouseTotalConsumptionWatt", "2026-10-11T12:00:00Z", "12345")]
    [InlineData("Station01", "TotalConsumptionWatt", null, "HouseTotalConsumptionWatt", "2026-10-11T12:00:00Z", "12345")]
    [InlineData("Station01", "TotalConsumptionWatt", double.PositiveInfinity, "DirectLineTotalConsumptionWatt", "2026-10-11T12:00:00Z", "12345")]
    public void Append_RejectsInvalidMeasurements(
        string? station, string? variable, double? value, string type, string? timestamp, string? customer)
    {
        var store = new EfCoreOptimizerFieldDataStore(new UnusedDbContextFactory(),
            NullLogger<EfCoreOptimizerFieldDataStore>.Instance);
        var data = new OptimizerFieldData(
            station, variable, value, type,
            timestamp is null ? null : DateTimeOffset.Parse(timestamp), customer);

        Assert.Throws<ArgumentException>(() => store.Append(data));
    }

    [Theory]
    [InlineData("PvYield", "PowerWatt", null)]
    [InlineData("StationConsumption", "PowerWatt", null)]
    [InlineData("DirectLinePower", "PowerWatt", null)]
    [InlineData("CustomerMeter", "Leistung", "12345")]
    public void Append_IgnoresValidForOtherMeasurements(string type, string variable, string? customer)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);

        store.Append(new OptimizerFieldData("Station01", variable, 42, type,
            DateTimeOffset.Parse("2026-10-23T10:00:00Z"), customer, true));
        store.Append(new OptimizerFieldData("Station01", variable, 43, type,
            DateTimeOffset.Parse("2026-10-23T10:00:01Z"), customer, false));

        using var db = factory.CreateDbContext();
        Assert.Equal(new[] { 42d, 43d }, db.FieldData.ToArray().OrderBy(x => x.Timestamp).Select(x => x.Value));
        Assert.Empty(db.CustomerAvailability);
    }

    [Fact]
    public void Append_RequiresValueEvenWhenOtherMeasurementHasValidFalse()
    {
        var store = new EfCoreOptimizerFieldDataStore(new UnusedDbContextFactory(),
            NullLogger<EfCoreOptimizerFieldDataStore>.Instance);

        Assert.Throws<ArgumentException>(() => store.Append(
            new OptimizerFieldData("Station01", "PowerWatt", null, "PvYield",
                DateTimeOffset.UtcNow, Valid: false)));
    }

    [Fact]
    public void Append_StoresTransitionsAndExtendsLastObservationWithoutInvalidMeasurements()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);
        var start = new DateTimeOffset(2026, 10, 11, 12, 0, 0, TimeSpan.FromHours(2));

        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", null,
            "CustomerMeter", start, "12345", false));
        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", null,
            "CustomerMeter", start.AddMinutes(1), "12345", false));
        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", 42,
            "CustomerMeter", start.AddMinutes(2), "12345", true));
        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", 45,
            "CustomerMeter", start.AddMinutes(3), "12345", true));

        using var db = factory.CreateDbContext();
        var states = db.CustomerAvailability.ToArray().OrderBy(x => x.StartedAtUtc).ToArray();
        Assert.Equal(2, states.Length);
        Assert.Equal(1, states[0].CustomerId);
        Assert.False(states[0].IsOnline);
        Assert.Equal(start.ToUniversalTime(), states[0].StartedAtUtc);
        Assert.Equal(start.AddMinutes(1).ToUniversalTime(), states[0].LastObservedAtUtc);
        Assert.Equal(start.AddMinutes(2).ToUniversalTime(), states[0].EndedAtUtc);
        Assert.True(states[1].IsOnline);
        Assert.Equal(start.AddMinutes(3).ToUniversalTime(), states[1].LastObservedAtUtc);
        Assert.Null(states[1].EndedAtUtc);
        Assert.Equal(new[] { 42d, 45d }, db.FieldData.ToArray().OrderBy(x => x.Timestamp).Select(x => x.Value).ToArray());
    }

    [Fact]
    public void Append_HandlesRepeatedAndOutOfOrderObservationsWithoutChangingCurrentState()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);
        var timestamp = DateTimeOffset.Parse("2026-10-11T12:00:00Z");

        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", null,
            "CustomerMeter", timestamp, "12345", false));
        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", null,
            "CustomerMeter", timestamp, "12345", false));
        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", null,
            "CustomerMeter", timestamp.AddSeconds(-1), "12345", true));
        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", null,
            "CustomerMeter", timestamp, "12345", true));

        using var db = factory.CreateDbContext();
        var state = Assert.Single(db.CustomerAvailability);
        Assert.False(state.IsOnline);
        Assert.Equal(timestamp, state.LastObservedAtUtc);
    }

    [Fact]
    public void Append_StillStoresLegacyMeasurementsWithoutAvailability()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);

        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", 50,
            "CustomerMeter", DateTimeOffset.UtcNow, "12345"));

        using var db = factory.CreateDbContext();
        Assert.Single(db.FieldData);
        Assert.Empty(db.CustomerAvailability);
    }

    [Fact]
    public void Append_StoresOnlineStatusWithoutValueAndDiscardsOfflineValue()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);
        var timestamp = DateTimeOffset.Parse("2026-10-11T12:00:00Z");

        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", null,
            "CustomerMeter", timestamp, "12345", true));
        store.Append(new OptimizerFieldData("Station01", "RequiredPowerWatt", 45,
            "CustomerMeter", timestamp.AddMinutes(1), "12345", false));

        using var db = factory.CreateDbContext();
        Assert.Equal(2, db.CustomerAvailability.Count());
        Assert.Empty(db.FieldData);
        var current = Assert.Single(db.CustomerAvailability.Where(x => x.EndedAtUtc == null));
        Assert.False(current.IsOnline);
    }

    [Fact]
    public void Append_RejectsUnknownCustomerEvenWhenValueIsAbsent()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);

        Assert.Throws<InvalidOperationException>(() => store.Append(
            new OptimizerFieldData("Station01", "RequiredPowerWatt", null,
                "CustomerMeter", DateTimeOffset.UtcNow, "unknown", false)));

        using var db = factory.CreateDbContext();
        Assert.Empty(db.CustomerAvailability);
    }

    [Theory]
    [InlineData("DirectLineTotalConsumptionWatt", 1306.75)]
    [InlineData("HouseTotalConsumptionWatt", 2412.5)]
    public void Append_StoresCustomerTotalConsumptionFromRabbitMq(string type, double value)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);
        var json = JsonSerializer.Serialize(new
        {
            Station = "Kunde_1",
            Variable = "TotalConsumptionWatt",
            Type = type,
            Customer = "12345",
            Value = value,
            Timestamp = "2026-12-10T12:48:15+01:00",
            Valid = false
        });

        var data = OptimizerFieldData.Deserialize(System.Text.Encoding.UTF8.GetBytes(json),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        store.Append(data);

        using var db = factory.CreateDbContext();
        var entry = Assert.Single(db.FieldData);
        Assert.Equal("TotalConsumptionWatt", entry.Variable);
        Assert.Equal(type, entry.Type);
        Assert.Equal("Kunde_1", entry.Station);
        Assert.Equal(value, entry.Value);
        Assert.Equal(1, entry.CustomerId);
        Assert.Equal(DateTimeOffset.Parse("2026-12-10T11:48:15Z"), entry.Timestamp);
        Assert.Empty(db.CustomerAvailability);
    }

    [Theory]
    [InlineData("DirectLineTotalConsumptionWatt")]
    [InlineData("HouseTotalConsumptionWatt")]
    public void Append_RejectsUnknownCustomerForTotalConsumption(string type)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);

        Assert.Throws<InvalidOperationException>(() => store.Append(
            new OptimizerFieldData("Kunde_99", "TotalConsumptionWatt", 120, type,
                DateTimeOffset.UtcNow, "unknown")));

        using var db = factory.CreateDbContext();
        Assert.Empty(db.FieldData);
    }

    [Fact]
    public void Append_StoresSwitchStateAsCustomerFieldDataWithoutChangingAvailability()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var factory = CreateFactory(connection);
        var store = new EfCoreOptimizerFieldDataStore(factory, NullLogger<EfCoreOptimizerFieldDataStore>.Instance);
        var timestamp = DateTimeOffset.Parse("2026-10-23T10:04:30+02:00");

        const string firstMessage = """
                                    {"station":"Kunde_1","variable":"Schaltzustand","type":"Schaltzustand","customer":"12345","timestamp":"2026-10-23T10:04:30+02:00","value":false,"valid":true}
                                    """;
        store.Append(OptimizerFieldData.Deserialize(System.Text.Encoding.UTF8.GetBytes(firstMessage),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        store.Append(new OptimizerFieldData("Kunde_1", "Schaltzustand", 1,
            "Schaltzustand", timestamp.AddSeconds(5), "12345", true));
        store.Append(new OptimizerFieldData("Kunde_1", "Schaltzustand", 0,
            "Schaltzustand", timestamp.AddSeconds(10), "12345", false));

        using var db = factory.CreateDbContext();
        var measurements = db.FieldData.ToArray().OrderBy(x => x.Timestamp).ToArray();
        Assert.Equal(new[] { 0d, 1d, 0d }, measurements.Select(x => x.Value));
        Assert.All(measurements, entry =>
        {
            Assert.Equal("Schaltzustand", entry.Type);
            Assert.Equal("Schaltzustand", entry.Variable);
            Assert.Equal(1, entry.CustomerId);
        });
        Assert.Equal(timestamp.ToUniversalTime(), measurements[0].Timestamp);
        Assert.Empty(db.CustomerAvailability);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    [InlineData(0.5)]
    public void Append_RejectsNonBooleanSwitchValue(double value)
    {
        var store = new EfCoreOptimizerFieldDataStore(new UnusedDbContextFactory(),
            NullLogger<EfCoreOptimizerFieldDataStore>.Instance);

        Assert.Throws<ArgumentException>(() => store.Append(
            new OptimizerFieldData("Kunde_1", "Schaltzustand", value,
                "Schaltzustand", DateTimeOffset.UtcNow, "12345")));
    }

    [Fact]
    public void FieldDataEntity_HasOptionalCustomerRelationship()
    {
        using var context = new OptimizerHistoryDbContext(
            new DbContextOptionsBuilder<OptimizerHistoryDbContext>()
                .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused")
                .Options);
        var entity = context.Model.FindEntityType(typeof(OptimizerFieldDataEntry));
        Assert.NotNull(entity);
        Assert.Equal("optimizer_field_data", entity.GetTableName());
        var foreignKey = Assert.Single(entity.GetForeignKeys());
        Assert.False(foreignKey.IsRequired);
        Assert.Equal(typeof(CustomerEntry), foreignKey.PrincipalEntityType.ClrType);
    }

    private sealed class UnusedDbContextFactory : IDbContextFactory<OptimizerHistoryDbContext>
    {
        public OptimizerHistoryDbContext CreateDbContext() => throw new InvalidOperationException("Unexpected database access.");
    }

    private static IDbContextFactory<OptimizerHistoryDbContext> CreateFactory(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<OptimizerHistoryDbContext>()
            .UseSqlite(connection)
            .Options;
        var factory = new TestDbContextFactory(options);
        using var db = factory.CreateDbContext();
        db.Database.EnsureCreated();
        db.Customers.Add(new CustomerEntry
        {
            CustomerNumber = "12345",
            Name = "Test",
            CreatedAtUtc = DateTime.UtcNow
        });
        db.SaveChanges();
        return factory;
    }

    private sealed class TestDbContextFactory(DbContextOptions<OptimizerHistoryDbContext> options)
        : IDbContextFactory<OptimizerHistoryDbContext>
    {
        public OptimizerHistoryDbContext CreateDbContext() => new(options);
    }
}
