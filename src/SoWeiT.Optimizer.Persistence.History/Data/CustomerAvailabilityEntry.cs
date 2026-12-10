namespace SoWeiT.Optimizer.Persistence.History.Data;

public sealed class CustomerAvailabilityEntry
{
    public long Id { get; set; }

    public long CustomerId { get; set; }

    public CustomerEntry Customer { get; set; } = null!;

    public string Station { get; set; } = string.Empty;

    public bool IsOnline { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    public DateTimeOffset LastObservedAtUtc { get; set; }

    public DateTimeOffset? EndedAtUtc { get; set; }
}
