using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SoWeiT.Optimizer.Persistence.History.Data;

namespace SoWeiT.Optimizer.Persistence.History.Persistence;

public sealed class EfCoreOptimizerFieldDataStore : IOptimizerFieldDataStore
{
    private readonly IDbContextFactory<OptimizerHistoryDbContext> _dbContextFactory;
    private readonly ILogger<EfCoreOptimizerFieldDataStore> _logger;

    public EfCoreOptimizerFieldDataStore(
        IDbContextFactory<OptimizerHistoryDbContext> dbContextFactory,
        ILogger<EfCoreOptimizerFieldDataStore> logger)
    {
        _dbContextFactory = dbContextFactory;
        _logger = logger;
    }

    public void Append(OptimizerFieldData data)
    {
        if (string.IsNullOrWhiteSpace(data.Station) || string.IsNullOrWhiteSpace(data.Variable))
        {
            throw new ArgumentException("Station and Variable are required.");
        }

        if (data.Timestamp is not { } timestamp)
        {
            throw new ArgumentException("Timestamp is required.");
        }

        if (data.Type is not ("CustomerMeter" or "PvYield" or "StationConsumption" or "DirectLinePower" or
            "Schaltzustand" or "DirectLineTotalConsumptionWatt" or "HouseTotalConsumptionWatt"))
        {
            throw new ArgumentException($"Unsupported field data type '{data.Type}'.");
        }

        var customerNumber = data.Customer?.Trim();
        var isCustomerData = data.Type is "CustomerMeter" or "Schaltzustand" or
            "DirectLineTotalConsumptionWatt" or "HouseTotalConsumptionWatt";
        if (isCustomerData && string.IsNullOrEmpty(customerNumber))
        {
            throw new ArgumentException("Customer data requires a customer number.");
        }

        if (!isCustomerData && !string.IsNullOrEmpty(customerNumber))
        {
            throw new ArgumentException("Customer is only valid for customer data.");
        }

        var isSwitchState = data.Variable.Trim() == "Schaltzustand" && isCustomerData;
        if (data.Type == "Schaltzustand" && !isSwitchState)
        {
            throw new ArgumentException("Schaltzustand requires Variable = Schaltzustand.");
        }

        if (data.Type is "DirectLineTotalConsumptionWatt" or "HouseTotalConsumptionWatt" &&
            data.Variable.Trim() != "TotalConsumptionWatt")
        {
            throw new ArgumentException($"{data.Type} requires Variable = TotalConsumptionWatt.");
        }

        var isAvailability = data.Type == "CustomerMeter" && data.Variable.Trim() == "RequiredPowerWatt";
        if (data.Value is { } suppliedValue && !double.IsFinite(suppliedValue))
        {
            throw new ArgumentException("Value must be a finite number.");
        }

        if (isSwitchState && data.Value is { } switchValue && switchValue is not (0 or 1))
        {
            throw new ArgumentException("Schaltzustand Value must be 0 or 1.");
        }

        if (data.Value is null && !(isAvailability && data.Valid.HasValue))
        {
            throw new ArgumentException("Value must be a finite number.");
        }

        using var dbContext = _dbContextFactory.CreateDbContext();
        CustomerEntry? customer = null;
        if (isCustomerData)
        {
            customer = dbContext.Customers.SingleOrDefault(x => x.CustomerNumber == customerNumber)
                ?? throw new InvalidOperationException($"Customer with customer number '{customerNumber}' was not found.");
        }

        var observedAt = timestamp.ToUniversalTime();
        if (isAvailability && data.Valid is { } isOnline)
        {
            var availabilityCustomer = customer
                ?? throw new InvalidOperationException("Availability requires a customer.");
            using var transaction = dbContext.Database.BeginTransaction();
            if (dbContext.Database.IsNpgsql())
            {
                dbContext.Database.ExecuteSqlInterpolated($"SELECT pg_advisory_xact_lock({-availabilityCustomer.Id})");
            }

            var current = dbContext.CustomerAvailability.SingleOrDefault(x =>
                x.CustomerId == availabilityCustomer.Id && x.EndedAtUtc == null);
            if (current is not null && observedAt <= current.LastObservedAtUtc)
            {
                _logger.LogWarning(
                    "Ignoring duplicate or out-of-order availability observation for customer {CustomerNumber} at {Timestamp}; latest is {LastObservedAt}",
                    customerNumber, observedAt, current.LastObservedAtUtc);
            }
            else if (current is not null && current.IsOnline == isOnline)
            {
                current.LastObservedAtUtc = observedAt;
            }
            else
            {
                if (current is not null)
                {
                    current.EndedAtUtc = observedAt;
                    dbContext.SaveChanges();
                }

                dbContext.CustomerAvailability.Add(new CustomerAvailabilityEntry
                {
                    Customer = availabilityCustomer,
                    Station = data.Station.Trim(),
                    IsOnline = isOnline,
                    StartedAtUtc = observedAt,
                    LastObservedAtUtc = observedAt
                });
            }

            AppendMeasurement();
            dbContext.SaveChanges();
            transaction.Commit();
            return;
        }

        AppendMeasurement();
        dbContext.SaveChanges();

        void AppendMeasurement()
        {
            if ((isAvailability && data.Valid == false) || data.Value is null)
            {
                return;
            }

            dbContext.FieldData.Add(new OptimizerFieldDataEntry
            {
                Timestamp = observedAt,
                Station = data.Station.Trim(),
                Variable = data.Variable.Trim(),
                Value = data.Value!.Value,
                Type = data.Type!,
                Customer = customer
            });
        }
    }
}
