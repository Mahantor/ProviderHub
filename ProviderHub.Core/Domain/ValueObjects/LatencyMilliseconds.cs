namespace ProviderHub.Core.Domain.ValueObjects;

public readonly record struct LatencyMilliseconds
{
    public int Value { get; }

    public LatencyMilliseconds(int value)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Latency cannot be negative.");
        Value = value;
    }

    public static implicit operator int(LatencyMilliseconds l) => l.Value;
    public static implicit operator LatencyMilliseconds(int v) => new(v);
    public override string ToString() => $"{Value} ms";
    public TimeSpan ToTimeSpan() => TimeSpan.FromMilliseconds(Value);
}
