using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading.RateLimiting;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;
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
    var pingReplies = new ConcurrentBag<( IPAddress Ip, bool Success, string? Hostname)>();
    var cidr = options.Cidr;
    var ipRange = IPNetwork2
      .Parse( cidr.ToString() )
      .ListIPAddress( Filter.Usable )
      .ToList();

    var total = ipRange.Count;
    var completed = 0u;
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
          hostname = await GetHostNameAsync( ip, 15 );
          // Console.WriteLine( hostname );
        }

        pingReplies.Add( ( ip, success, hostname ) );

        Interlocked.Increment( ref completed );

        var intermediateResult = new SubnetScanResult {
          Metadata = new Metadata { StartedAt = startedAt },
          Status = ScanResultStatus.InProgress,
          DiscoveredDevices = ToDiscoveredDevices( pingReplies, ArpTables().Cached ),
          DiscoveryAttempts = ToDiscoveryAttempts( ipRange, completed ),
          Progress = GetIncompleteProgress( completed, total ),
          CidrBlock = cidr
        };

        ResultUpdated?.Invoke( this, intermediateResult );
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

    var arpTable = ArpTables().Fresh;

    var endedAt = DateTime.Now;
    var status = GetStatus( errors, cancellationToken );

    var result = new SubnetScanResult {
      Metadata = new Metadata { StartedAt = startedAt, EndedAt = endedAt },
      Status = status,
      ErrorMessage = errors > 0 ? $"Errors occurred while scanning {errors} address(es)." : null,
      DiscoveredDevices = ToDiscoveredDevices( pingReplies, arpTable ),
      DiscoveryAttempts = pingReplies.Select( reply => new IpV4Address( reply.Ip ) ).ToImmutableHashSet(),
      Progress = status == ScanResultStatus.Canceled
        ? GetIncompleteProgress( completed, total )
        : Percentage.Hundred,
      CidrBlock = cidr
    };

    ResultUpdated?.Invoke( this, result );

    logger?.LogDebug( "Finished ping scan for CIDR block {Cidr}", cidr );

    return result;
  }

  private static ScanResultStatus GetStatus( int errors, CancellationToken cancellationToken ) {
    if ( cancellationToken.IsCancellationRequested ) {
      return ScanResultStatus.Canceled;
    }

    return errors > 0 ? ScanResultStatus.Error : ScanResultStatus.Success;
  }

  private static Percentage GetIncompleteProgress( uint completed, int total ) {
    // Intermediate and canceled results should never report 100%.
    var percentage = Math.Ceiling( (double) completed / total * 100 );
    return new Percentage( (byte) Math.Min( 99, percentage ) );
  }

  protected abstract Task<bool> PingAsync( IPAddress ip, ILogger logger, CancellationToken cancellationToken );

  protected abstract IArpTableProvider ArpTables();

  private static ImmutableHashSet<IpV4Address> ToDiscoveryAttempts( List<IPAddress> ipRange, uint completed ) {
    return ipRange.Take( (int) completed ).Select( ip => new IpV4Address( ip ) ).ToImmutableHashSet();
  }

  private static ImmutableArray<DiscoveredDevice> ToDiscoveredDevices(
    ConcurrentBag<( IPAddress Ip, bool Success, string? Hostname)> pingReplies,
    ArpTable arpTable
  ) {
    var localMacs = BuildLocalInterfaceMacTable();

    return pingReplies.Where( r => r.Success ).Select( pingReply =>
      new DiscoveredDevice { Addresses = CreateAddresses( pingReply ) }
    ).ToImmutableArray();

    List<IDeviceAddress> CreateAddresses( (IPAddress Ip, bool Success, string? Hostname) pingReply ) {
      IpV4Address ip = new IpV4Address( pingReply.Ip );

      MacAddress? mac = arpTable.TryGetValue( pingReply.Ip, out var arpMac )
        ? arpMac
        : localMacs.TryGetValue( pingReply.Ip, out var localMac )
          ? localMac
          : null;

      HostnameAddress? hostname = string.IsNullOrWhiteSpace( pingReply.Hostname )
        ? null
        : new HostnameAddress( pingReply.Hostname );

      return new DeviceAddressSet( ip, mac, hostname ).ToAddresses();
    }
  }

  /// <summary>
  /// Builds a map of local [unicast] IPv4 addresses to the MAC address of the
  /// interface that owns them. Useful for resolving the MAC for the scanner's own
  /// IP addresses, which never appear in the ARP cache.
  /// </summary>
  private static Dictionary<IPAddress, MacAddress> BuildLocalInterfaceMacTable() {
    var map = new Dictionary<IPAddress, MacAddress>();

    foreach ( var iface in NetworkInterface.GetAllNetworkInterfaces() ) {
      var physicalAddress = iface.GetPhysicalAddress();
      var addressBytes = physicalAddress.GetAddressBytes();

      if ( addressBytes.Length == 0 ) {
        continue; // loopback, tunnel and other logical interfaces have no MAC
      }

      var macString = string.Join( "-", addressBytes.Select( b => b.ToString( "X2" ) ) );

      foreach ( var unicastAddress in iface.GetIPProperties().UnicastAddresses.Select( u => u.Address ) ) {
        if ( unicastAddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ) {
          map[unicastAddress] = new MacAddress( macString );
        }
      }
    }

    return map;
  }

  private static async Task<string?> GetHostNameAsync( IPAddress ip, int timeoutMs = 1000 ) {
    var task = Dns.GetHostEntryAsync( ip );
    if ( await Task.WhenAny( task, Task.Delay( timeoutMs ) ) != task ) {
      // Timed out
      return null;
    }

    try {
      return task.Result.HostName;
    }
    catch {
      // Reverse DNS failed
      return null;
    }
  }
}