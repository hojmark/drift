using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Drift.Common;
using Drift.Domain;
using Drift.Domain.Scan;
using Drift.Scanning.Arp;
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

    if ( ipRange.Count == 0 ) {
      return new SubnetScanResult {
        Metadata = new Metadata { StartedAt = startedAt, EndedAt = startedAt },
        Status = ScanResultStatus.Error,
        ErrorMessage = "The subnet has no usable IP addresses to scan.",
        CidrBlock = options.Cidr
      };
    }

    var stopwatch = new Stopwatch();
    stopwatch.Start();

    var pingInterval = 1000 / options.PingsPerSecond;

    var arpTables = new LinuxArpTableProvider();
    var state = new FpingScanState(
      LocalMacAddresses.Get(),
      ip => HostnameResolver.GetHostNameAsync( ip )
    );
    var pingTool = new ToolWrapper( "fping" );
    pingTool.OutputDataReceived += line => {
      if ( IPAddress.TryParse( line, out var ip ) && ip.AddressFamily == AddressFamily.InterNetwork ) {
        state.Record( ip, arpTables.Cached );
      }
    };

    Percentage EstimateProgress() {
      var percentage = stopwatch.Elapsed.TotalSeconds * options.PingsPerSecond / ipRange.Count * 100;
      return new Percentage( (byte) Math.Min( 99, Math.Ceiling( percentage ) ) );
    }

    void PublishProgress() {
      var snapshot = state.RefreshAndCapture( arpTables.Cached );
      var update = FpingScanResultMapper.CreateProgress( options.Cidr, snapshot, startedAt, EstimateProgress() );
      ResultUpdated?.Invoke( this, update );
    }

    using var progressCancellation = new CancellationTokenSource();
    var progressTask = PublishProgressAsync( PublishProgress, progressCancellation.Token );
    ToolResult fping;
    try {
      fping = await pingTool.ExecuteAsync(
        $"--alive --interval={pingInterval} --generate {options.Cidr}",
        logger,
        cancellationToken
      );
    }
    finally {
      await progressCancellation.CancelAsync();
      await progressTask;
    }

    var endedAt = DateTime.Now;
    await state.WaitForHostnamesAsync();
    var result = FpingScanResultMapper.Create(
      options.Cidr,
      ipRange,
      state.RefreshAndCapture( arpTables.Fresh ).Devices,
      fping,
      startedAt,
      endedAt,
      EstimateProgress()
    );
    ResultUpdated?.Invoke( this, result );

    if ( result.Status == ScanResultStatus.Error ) {
      logger.LogError( "{ErrorMessage}", result.ErrorMessage );
    }

    return result;
  }

  private static async Task PublishProgressAsync( Action publish, CancellationToken cancellationToken ) {
    using var timer = new PeriodicTimer( TimeSpan.FromMilliseconds( 250 ) );
    try {
      while ( await timer.WaitForNextTickAsync( cancellationToken ) ) {
        publish();
      }
    }
    catch ( OperationCanceledException ) when ( cancellationToken.IsCancellationRequested ) {
      // The fping process has completed or stopped.
    }
  }
}