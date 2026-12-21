using System.Collections.Concurrent;
using Drift.Domain;
using Drift.Domain.Scan;
using Drift.Scanning.Scanners.Factories;

namespace Drift.Coordinator.Host.Tests.Utils;

internal sealed class TestSubnetScannerFactory : ISubnetScannerFactory {
  public ConcurrentDictionary<CidrBlock, uint> ScanRates {
    get;
  } = new();

  public ISubnetScanner Get( CidrBlock cidr ) => new TestSubnetScanner( ScanRates );
}

internal sealed class TestSubnetScanner( ConcurrentDictionary<CidrBlock, uint> scanRates ) : ISubnetScanner {
  public event EventHandler<SubnetScanResult>? ResultUpdated;

  public Task<SubnetScanResult> ScanAsync(
    SubnetScanOptions options,
    Microsoft.Extensions.Logging.ILogger logger,
    CancellationToken cancellationToken = default
  ) {
    scanRates[options.Cidr] = options.PingsPerSecond;
    var result = new SubnetScanResult {
      CidrBlock = options.Cidr,
      Metadata = new Metadata { StartedAt = DateTime.UtcNow, EndedAt = DateTime.UtcNow },
      Status = ScanResultStatus.Success,
      Progress = Percentage.Hundred
    };
    ResultUpdated?.Invoke( this, result );
    return Task.FromResult( result );
  }
}