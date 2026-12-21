using System.Net;
using System.Threading.RateLimiting;
using Drift.Domain.Scan;
using Drift.Scanning.Arp;
using Microsoft.Extensions.Logging;

namespace Drift.Scanning.Scanners;

/// <summary>
/// Basic subnet scanner that uses the platform provided ping-command.
/// Inefficient, but "ping" is usually available on all platforms.
/// </summary>
internal abstract class PingSubnetScannerBase : ISubnetScanner {
  public event EventHandler<SubnetScanResult>? ResultUpdated;

  public async Task<SubnetScanResult> ScanAsync(
    SubnetScanOptions options,
    ILogger logger,
    CancellationToken cancellationToken = default
  ) {
    var cidr = options.Cidr;
    var ipRange = IPNetwork2
      .Parse( cidr.ToString() )
      .ListIPAddress( Filter.Usable )
      .ToList();

    var total = ipRange.Count;
    var errors = 0;
    var startedAt = DateTime.Now;

    if ( total == 0 ) {
      logger.LogWarning( "Skipping ping scan for CIDR block {Cidr} as it has no usable IP addresses", cidr );
      return new SubnetScanResult {
        Metadata = new Metadata { StartedAt = startedAt, EndedAt = startedAt },
        Status = ScanResultStatus.Error,
        ErrorMessage = "The subnet has no usable IP addresses to scan.",
        CidrBlock = cidr
      };
    }

    logger.LogDebug( "Starting ping scan for CIDR block {Cidr} ({Total} addresses)", cidr, total );

    var progress = new PingScanProgress(
      cidr,
      total,
      startedAt,
      ArpTables(),
      LocalMacAddresses.Get(),
      result => ResultUpdated?.Invoke( this, result )
    );

    await using var rateLimiter = new TokenBucketRateLimiter( new TokenBucketRateLimiterOptions {
      AutoReplenishment = true,
      QueueLimit = int.MaxValue,
      QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
      ReplenishmentPeriod = TimeSpan.FromSeconds( 1 ),
      TokenLimit = (int) options.PingsPerSecond,
      TokensPerPeriod = (int) options.PingsPerSecond
    } );

    var pingTasks = ipRange.Select( async ip => {
      try {
        var lease = await rateLimiter.AcquireAsync( 1, cancellationToken );
        if ( !lease.IsAcquired ) {
          throw new Exception( "Could not acquire lease" );
        }

        var success = await PingAsync( ip, logger, cancellationToken );
        string? hostname = string.Empty;
        if ( success ) {
          logger.LogDebug( "Got reply from {Ip}", ip );
          hostname = await HostnameResolver.GetHostNameAsync( ip );
          // Console.WriteLine( hostname );
        }

        progress.Record( ip, success, hostname );
      }
      catch ( OperationCanceledException ) when ( cancellationToken.IsCancellationRequested ) {
        // Graceful shutdown via cancellation
      }
      catch ( Exception e ) {
        Interlocked.Increment( ref errors );
        logger.LogError( e, "Error while pinging {Ip}", ip );
      }
    } ).ToList();

    await Task.WhenAll( pingTasks );

    logger.LogDebug( "Reading ARP cache" );

    var endedAt = DateTime.Now;
    var status = GetStatus( errors, cancellationToken );
    var result = progress.Complete(
      status, errors > 0 ? $"Errors occurred while scanning {errors} address(es)." : null, endedAt
    );

    logger?.LogDebug( "Finished ping scan for CIDR block {Cidr}", cidr );

    return result;
  }

  private static ScanResultStatus GetStatus( int errors, CancellationToken cancellationToken ) {
    if ( cancellationToken.IsCancellationRequested ) {
      return ScanResultStatus.Canceled;
    }

    return errors > 0 ? ScanResultStatus.Error : ScanResultStatus.Success;
  }

  protected abstract Task<bool> PingAsync( IPAddress ip, ILogger logger, CancellationToken cancellationToken );

  protected abstract IArpTableProvider ArpTables();
}
