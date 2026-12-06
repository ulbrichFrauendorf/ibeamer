namespace Invensys.Bmw.Domain;

public readonly record struct ResponseTiming(TimeSpan P2, TimeSpan P2Extended)
{
    public static ResponseTiming Default { get; } = new(TimeSpan.FromMilliseconds(750), TimeSpan.FromSeconds(5));
}

public interface IDiagnosticTransport : IAsyncDisposable
{
    bool IsConnected { get; }

    // The transport owns the exchange until a final response arrives or the connection is invalidated.
    Task<byte[]> ExchangeAsync(byte target, ReadOnlyMemory<byte> request, ResponseTiming timing,
        Func<ReadOnlyMemory<byte>, bool> isPending, CancellationToken cancellationToken);
}

[Flags]
public enum DtcStatus : byte
{
    TestFailed = 1,
    TestFailedThisCycle = 2,
    Pending = 4,
    Confirmed = 8,
    TestNotCompletedSinceClear = 16,
    TestFailedSinceClear = 32,
    TestNotCompletedThisCycle = 64,
    WarningIndicatorRequested = 128
}
