using System.Collections.Immutable;
using System.Diagnostics;
using System.Net;
using System.Runtime.Versioning;
using Drift.Common;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;
using Drift.Domain.Scan;
using Microsoft.Extensions.Logging;

namespace Drift.Scanning.Scanners;

[SupportedOSPlatform( "linux" )]
internal sealed class LinuxFpingSubnetScanner : ISubnetScanner {
  public event EventHandler<SubnetScanResult>? ResultUpdated;

  public async Task<SubnetScanResult> ScanAsync(
    SubnetScanOptions options,
    ILogger logger,
    CancellationToken cancellationToken = default
  ) {
    var ipRange = IPNetwork2
      .Parse( options.Cidr.ToString() )
      .ListIPAddress( Filter.Usable )
      .Select( ip => ip )
      .ToList();

    var startedAt = DateTime.Now;

    var stopwatch = new Stopwatch();
    stopwatch.Start();

    var pingInterval = 1000 / options.PingsPerSecond;

    var discoveredDevices = new List<DiscoveredDevice>();

    var pingTool = new ToolWrapper( "fping" );
    pingTool.OutputDataReceived += data => {
      if ( string.IsNullOrEmpty( data ) ) {
        return;
      }

      discoveredDevices.Add( new DiscoveredDevice {
        Addresses = new DeviceAddressSet( ip: new IpV4Address( data ) ).ToAddresses()
      } );
      var elapsed = stopwatch.Elapsed;
      var estimatedScanned = elapsed.TotalSeconds * options.PingsPerSecond;
      var progress = Math.Min( 99, Math.Ceiling( ( estimatedScanned / ipRange.Count ) * 100 ) );
      ResultUpdated?.Invoke(
        this,
        new SubnetScanResult {
          Metadata = new Metadata { StartedAt = startedAt },
          CidrBlock = options.Cidr,
          Status = ScanResultStatus.InProgress,
          DiscoveredDevices = discoveredDevices.ToImmutableArray(),
          DiscoveryAttempts = discoveredDevices
            .SelectMany( device => device.Addresses.OfType<IpV4Address>() )
            .ToImmutableHashSet(),
          Progress = (Percentage) progress
        } );
    };

    var fping = await pingTool.ExecuteAsync(
      $"--alive --interval={pingInterval} --generate {options.Cidr}",
      logger,
      cancellationToken
    );

    var result =
      FpingScanResultMapper.Create( options.Cidr, ipRange, discoveredDevices, fping, startedAt, DateTime.Now );

    if ( result.Status == ScanResultStatus.Error ) {
      logger.LogError( "{ErrorMessage}", result.ErrorMessage );
    }

    ResultUpdated?.Invoke( this, result );

    return result;
  }
}