using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Drift.Domain;
using Drift.Domain.Scan;
using Drift.Scanning.Scanners;
using Drift.Scanning.Scanners.Factories;
using Drift.Scanning.Tests.Utils;
using Drift.TestUtilities.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Drift.Scanning.Tests;

internal sealed class ScanOrchestratorTests {
  [Test]
  [TestCase( "192.168.0.0/24" )]
  [TestCase( "192.168.0.1/24" )] // TODO should fail
  [TestCase( "192.168.123.0/24" )]
  // [TestCase( "2001:db8::/64" )]
  [TestCase( "10.255.255.254/32", "192.168.32.0/20" /* TODO too slow to run in unit test: , "172.19.0.0/16" */ )]
  public async Task BasicTest( params string[] cidrs ) {
    // Arrange
    var subnets = cidrs.Select( cidr => new CidrBlock( cidr ) ).ToList();
    var successfulIps = subnets.SelectMany( cidr => IPNetwork2
      .Parse( cidr.ToString() )
      .ListIPAddress( Filter.Usable )
      .Select( ip => IPAddress.Parse( ip.ToString() ) )
      .Take( 3 )
    ).ToList();

    var pingTool = new PredefinedPingTool( successfulIps );

    PingSubnetScannerBase subnetScanner = RuntimeInformation.IsOSPlatform( OSPlatform.Linux )
      ? new LinuxPingSubnetScanner( pingTool )
      : RuntimeInformation.IsOSPlatform( OSPlatform.Windows )
        ? new WindowsPingSubnetScanner( pingTool )
        : throw new PlatformNotSupportedException();

    var logger = new StringLogger( minimumLogLevel: LogLevel.Debug );

    var scanOrchestrator = new ScanOrchestrator( new PredefinedSubnetScannerFactory( subnetScanner ) );

    // Act
    var result = await scanOrchestrator.ScanAsync(
      new NetworkScanOptions { Cidrs = subnets, PingsPerSecond = int.MaxValue },
      logger,
      CancellationToken.None
    );

    // Assert
    Assert.That( result, Is.Not.Null );
    // The scanner currently considers /31 and /32 subnets to have no usable addresses.
    var expectedStatus = subnets.Any( cidr => cidr.PrefixLength >= 31 )
      ? ScanResultStatus.Error
      : ScanResultStatus.Success;
    Assert.That( result.Status, Is.EqualTo( expectedStatus ) );
    await Verify( logger.ToString() )
      .ScrubLinesWithReplace( line =>
        Regex.Replace(
          Regex.Replace(
            line,
            @"\d{2}/\d{2}/\d{4} \d{2}:\d{2}:\d{2}",
            "<time>"
          ),
          "in .+",
          "in <elapsed>"
        )
      );
  }

  [TestCase( ScanResultStatus.Success, ScanResultStatus.Success )]
  [TestCase( ScanResultStatus.Error, ScanResultStatus.Error )]
  [TestCase( ScanResultStatus.Canceled, ScanResultStatus.Canceled )]
  [TestCase( ScanResultStatus.InProgress, ScanResultStatus.Error )]
  public async Task ScanAsync_AggregatesSubnetStatus( ScanResultStatus subnetStatus, ScanResultStatus expectedStatus ) {
    var scanner = new ResultSubnetScanner( subnetStatus );
    var orchestrator = new ScanOrchestrator( new PredefinedSubnetScannerFactory( scanner ) );

    var result = await orchestrator.ScanAsync(
      new NetworkScanOptions { Cidrs = [new CidrBlock( "192.168.0.0/24" )] },
      NullLogger.Instance,
      CancellationToken.None
    );

    Assert.That( result.Status, Is.EqualTo( expectedStatus ) );
  }

  [Test]
  public async Task ScanAsync_CancellationTakesPrecedenceEvenWhenScannerReturnsSuccess() {
    using var cancellation = new CancellationTokenSource();
    await cancellation.CancelAsync();
    var orchestrator = new ScanOrchestrator(
      new PredefinedSubnetScannerFactory( new ResultSubnetScanner( ScanResultStatus.Success ) )
    );

    var result = await orchestrator.ScanAsync(
      new NetworkScanOptions { Cidrs = [new CidrBlock( "192.168.0.0/24" )] },
      NullLogger.Instance,
      cancellation.Token
    );

    Assert.That( result.Status, Is.EqualTo( ScanResultStatus.Canceled ) );
  }

  [Test]
  public async Task ScanAsync_PingExceptionReportsErrorAndOnlyCompletedAttempts() {
    PingSubnetScannerBase scanner = RuntimeInformation.IsOSPlatform( OSPlatform.Linux )
      ? new LinuxPingSubnetScanner( new FaultingPingTool() )
      : RuntimeInformation.IsOSPlatform( OSPlatform.Windows )
        ? new WindowsPingSubnetScanner( new FaultingPingTool() )
        : throw new PlatformNotSupportedException();
    var orchestrator = new ScanOrchestrator( new PredefinedSubnetScannerFactory( scanner ) );

    var result = await orchestrator.ScanAsync(
      new NetworkScanOptions { Cidrs = [new CidrBlock( "192.168.10.0/30" )], PingsPerSecond = 100 },
      NullLogger.Instance,
      CancellationToken.None
    );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( result.Status, Is.EqualTo( ScanResultStatus.Error ) );
      Assert.That( result.Subnets.Single().Status, Is.EqualTo( ScanResultStatus.Error ) );
      Assert.That( result.Subnets.Single().ErrorMessage, Does.Contain( "Errors occurred" ) );
      Assert.That( result.Subnets.Single().DiscoveryAttempts, Has.Count.EqualTo( 1 ) );
    }
  }

  [Test]
  public async Task ScanAsync_ConcurrentSubnets_PublishSnapshotsInOrder() {
    var orchestrator = new ScanOrchestrator( new ConcurrentScannerFactory() );
    var updates = new List<NetworkScanResult>();
    orchestrator.ResultUpdated += ( _, update ) => updates.Add( update );

    await orchestrator.ScanAsync(
      new NetworkScanOptions { Cidrs = [new CidrBlock( "192.168.0.0/24" ), new CidrBlock( "10.0.0.0/24" )] },
      NullLogger.Instance,
      CancellationToken.None
    );

    foreach ( var cidr in new[] { new CidrBlock( "192.168.0.0/24" ), new CidrBlock( "10.0.0.0/24" ) } ) {
      var progress = updates.SelectMany( update => update.Subnets )
        .Where( subnet => subnet.CidrBlock == cidr )
        .Select( subnet => subnet.Progress.Value )
        .ToArray();
      Assert.That( progress, Is.Not.Empty );
      Assert.That( progress, Is.Ordered );
    }
  }

  [Test]
  public async Task ScanAsync_UsesPerSubnetRateAndDefault() {
    var factory = new RateRecordingScannerFactory();
    var orchestrator = new ScanOrchestrator( factory );
    var fast = new CidrBlock( "198.18.0.0/16" );
    var normal = new CidrBlock( "192.168.0.0/24" );

    await orchestrator.ScanAsync(
      new NetworkScanOptions {
        Cidrs = [fast, normal], SubnetPingsPerSecond = new Dictionary<CidrBlock, uint> { [fast] = 500 }
      },
      NullLogger.Instance,
      CancellationToken.None
    );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( factory.Rates[fast], Is.EqualTo( 500 ) );
      Assert.That( factory.Rates[normal], Is.EqualTo( 50 ) );
    }
  }

  private sealed class FaultingPingTool : IPingTool {
    public Task<PingResult> PingAsync( IPAddress ip, ILogger logger, CancellationToken cancellationToken = default ) {
      return ip.ToString() == "192.168.10.1"
        ? Task.FromException<PingResult>( new IOException( "Test ping failure" ) )
        : Task.FromResult( new PingResult( false ) );
    }
  }

  private sealed class ConcurrentScannerFactory : ISubnetScannerFactory {
    public ISubnetScanner Get( CidrBlock cidr ) => new ConcurrentSubnetScanner();
  }

  private sealed class RateRecordingScannerFactory : ISubnetScannerFactory {
    public Dictionary<CidrBlock, uint> Rates {
      get;
    } = [];

    public ISubnetScanner Get( CidrBlock cidr ) => new RateRecordingScanner( Rates );
  }

  private sealed class RateRecordingScanner( Dictionary<CidrBlock, uint> rates ) : ISubnetScanner {
    public event EventHandler<SubnetScanResult>? ResultUpdated;

    public Task<SubnetScanResult> ScanAsync(
      SubnetScanOptions options,
      ILogger logger,
      CancellationToken cancellationToken = default
    ) {
      rates[options.Cidr] = options.PingsPerSecond;
      var result = new SubnetScanResult {
        CidrBlock = options.Cidr,
        Metadata = new Metadata { StartedAt = DateTime.UtcNow },
        Status = ScanResultStatus.Success,
        Progress = Percentage.Hundred
      };
      ResultUpdated?.Invoke( this, result );
      return Task.FromResult( result );
    }
  }

  private sealed class ConcurrentSubnetScanner : ISubnetScanner {
    public event EventHandler<SubnetScanResult>? ResultUpdated;

    public async Task<SubnetScanResult> ScanAsync(
      SubnetScanOptions options,
      ILogger logger,
      CancellationToken cancellationToken = default
    ) {
      return await Task.Run(
        () => {
          for ( byte percentage = 1; percentage < 100; percentage++ ) {
            ResultUpdated?.Invoke(
              this,
              new SubnetScanResult {
                CidrBlock = options.Cidr,
                Metadata = new Metadata { StartedAt = DateTime.UtcNow },
                Status = ScanResultStatus.InProgress,
                Progress = new Percentage( percentage )
              }
            );
          }

          return new SubnetScanResult {
            CidrBlock = options.Cidr,
            Metadata = new Metadata { StartedAt = DateTime.UtcNow },
            Status = ScanResultStatus.Success,
            Progress = Percentage.Hundred
          };
        },
        cancellationToken
      );
    }
  }

  private sealed class ResultSubnetScanner( ScanResultStatus status ) : ISubnetScanner {
    public event EventHandler<SubnetScanResult>? ResultUpdated;

    public Task<SubnetScanResult> ScanAsync(
      SubnetScanOptions options,
      ILogger logger,
      CancellationToken cancellationToken = default
    ) {
      var result = new SubnetScanResult {
        CidrBlock = options.Cidr, Metadata = new Metadata { StartedAt = DateTime.UtcNow }, Status = status
      };
      ResultUpdated?.Invoke( this, result );
      return Task.FromResult( result );
    }
  }
}
