using System.Text.Json;

namespace SoWeiT.Optimizer.Persistence.History.Persistence;

public sealed record OptimizerFieldData(
    string? Station,
    string? Variable,
    double? Value,
    string? Type,
    DateTimeOffset? Timestamp,
    string? Customer = null,
    bool? Valid = null)
{
    public static OptimizerFieldData Deserialize(ReadOnlySpan<byte> json, JsonSerializerOptions options)
    {
        var message = JsonSerializer.Deserialize<FieldDataMessage>(json, options)
            ?? throw new JsonException("Could not deserialize field data message.");
        var isSwitchState = message.Variable == "Schaltzustand" &&
                            message.Type is "Schaltzustand" or "CustomerMeter";
        double? value = message.Value.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => null,
            JsonValueKind.Number => message.Value.GetDouble(),
            JsonValueKind.True when isSwitchState => 1,
            JsonValueKind.False when isSwitchState => 0,
            _ => throw new JsonException("Value must be numeric, or boolean for a customer switch state.")
        };
        return new OptimizerFieldData(message.Station, message.Variable, value, message.Type,
            message.Timestamp, message.Customer, message.Valid);
    }

    private sealed record FieldDataMessage(
        string? Station,
        string? Variable,
        JsonElement Value,
        string? Type,
        DateTimeOffset? Timestamp,
        string? Customer,
        bool? Valid);
}

public interface IOptimizerFieldDataStore
{
    void Append(OptimizerFieldData data);
}
