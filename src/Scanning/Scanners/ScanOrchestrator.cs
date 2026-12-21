using System.Globalization;
using Drift.Domain;
using Drift.Domain.Scan;
using Drift.Scanning.Scanners.Factories;
using Microsoft.Extensions.Logging;

namespace Drift.Scanning.Scanners;

internal sealed class ScanOrchestrator( ISubnetScannerFactory subnetScannerFactory ) : IScanOrchestrator {
  public event EventHandler<NetworkScanResult>? ResultUpdated;

  public async Task<NetworkScanResult> ScanAsync(
    NetworkScanOptions options,
    ILogger logger,
    CancellationToken cancellationToken
  ) {
    var startedAt = DateTime.Now;

    logger.LogDebug( "Starting network scan at {StartedAt}", startedAt.ToString( CultureInfo.InvariantCulture ) );

    var subnetScanners = CreateScanners( options ); // TODO create scan tasks that encapsulate this logic better
    var subnetIntermediateResults = new Dictionary<CidrBlock, SubnetScanResult>();
    var progressLock = new Lock();
    var subnetScanTasks = new List<Task<SubnetScanResult>>();

    foreach ( var (cidr, subnetScanner) in subnetScanners ) {
      var task = RunScanAsync(
        cidr,
        subnetScanner,
        options.GetPingsPerSecond( cidr ),
        result => {
          lock ( progressLock ) {
            subnetIntermediateResults[cidr] = result;
            UpdateProgress( startedAt, subnetIntermediateResults.Values );
          }
        },
        logger,
        cancellationToken
      );

      subnetScanTasks.Add( task );
    }

    var subnetResults = await Task.WhenAll( subnetScanTasks );

    var finishedAt = DateTime.Now;
    var elapsed =
      finishedAt - startedAt; // TODO .Humanize( 2, CultureInfo.InvariantCulture, minUnit: TimeUnit.Second )

    var status = GetStatus( subnetResults, cancellationToken );

    var result = new NetworkScanResult {
      Metadata = new Metadata { StartedAt = startedAt, EndedAt = finishedAt },
      Status = status,
      Progress = GetProgress( subnetResults, status ),
      Subnets = subnetResults
    };

    ResultUpdated?.Invoke( this, result );

    logger.LogDebug(
      "Finished network scan at {StartedAt} in {Elapsed}",
      finishedAt.ToString( CultureInfo.InvariantCulture ),
      elapsed
    );

    return result;
  }

  private static ScanResultStatus GetStatus( SubnetScanResult[] subnetResults, CancellationToken cancellationToken ) {
    if ( cancellationToken.IsCancellationRequested ||
         subnetResults.Any( subnet => subnet.Status == ScanResultStatus.Canceled ) ) {
      return ScanResultStatus.Canceled;
    }

    if ( subnetResults.Any( subnet => subnet.Status != ScanResultStatus.Success ) ) {
      return ScanResultStatus.Error;
    }

    return ScanResultStatus.Success;
  }

  private static Percentage GetProgress( SubnetScanResult[] subnetResults, ScanResultStatus status ) {
    if ( status == ScanResultStatus.Success ) {
      return Percentage.Hundred;
    }

    if ( subnetResults.Length == 0 ) {
      return Percentage.Zero;
    }

    return new Percentage( (byte) subnetResults.Average( subnet => subnet.Progress.Value ) );
  }

  private static async Task<SubnetScanResult> RunScanAsync(
    CidrBlock cidr,
    ISubnetScanner subnetScanner,
    uint pingsPerSecond,
    Action<SubnetScanResult> onProgress,
    ILogger logger,
    CancellationToken cancellationToken
  ) {
    void Handler( object? sender, SubnetScanResult result ) => onProgress( result );
    subnetScanner.ResultUpdated += Handler;

    try {
      return await subnetScanner.ScanAsync(
        new SubnetScanOptions {
          Cidr = cidr,
          // TODO not the right value
          PingsPerSecond = pingsPerSecond
        },
        logger,
        cancellationToken
      );
    }
    finally {
      subnetScanner.ResultUpdated -= Handler;
    }
  }

  private void UpdateProgress(
    DateTime startedAt,
    ICollection<SubnetScanResult> subnetResults
  ) {
    if ( ResultUpdated == null || !subnetResults.Any() ) {
      return;
    }

    var aggregated = new Percentage( (byte) subnetResults.Average( r => r.Progress.Value ) );

    var inProgressResult = new NetworkScanResult {
      Metadata = new Metadata { StartedAt = startedAt },
      Status = ScanResultStatus.InProgress,
      Progress = aggregated,
      Subnets = subnetResults.ToList()
    };

    ResultUpdated?.Invoke( this, inProgressResult );
  }

  private List<(CidrBlock Cidr, ISubnetScanner Scanner)> CreateScanners( NetworkScanOptions options ) {
    return options.Cidrs
      .Select( cidr => ( Cidr: cidr, Scanner: subnetScannerFactory.Get( cidr ) ) )
      .ToList();
  }
}