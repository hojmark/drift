using System.Net;
using Drift.Common;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Scan;
using Drift.Scanning.Arp;
using Drift.Scanning.Scanners;
using Microsoft.Extensions.Logging.Abstractions;

namespace Drift.Scanning.Tests;

internal sealed class FpingScanProgressTests {
  [Test]
  [Explicit( "Requires fping on Linux and access to loopback ICMP." )]
  public async Task FpingScanner_ScansLoopbackAndCompletes() {
    if ( !OperatingSystem.IsLinux() ) {
      Assert.Ignore( "Linux only" );
      return;
    }

    var scanner = new LinuxFpingSubnetScanner();
    var updates = new List<SubnetScanResult>();
    scanner.ResultUpdated += ( _, update ) => updates.Add( update );
    var result = await scanner.ScanAsync(
      new SubnetScanOptions { Cidr = new CidrBlock( "127.0.0.0/30" ), PingsPerSecond = 2 },
      NullLogger.Instance
    );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( result.Status, Is.EqualTo( ScanResultStatus.Success ), result.ErrorMessage );
      Assert.That( result.Progress, Is.EqualTo( Percentage.Hundred ) );
      Assert.That( result.DiscoveryAttempts, Has.Count.EqualTo( 2 ) );
      Assert.That(
        result.DiscoveredDevices.SelectMany( device => device.Addresses.OfType<IpV4Address>() ),
        Does.Contain( new IpV4Address( "127.0.0.1" ) )
      );
      Assert.That( updates, Has.Count.GreaterThan( 1 ) );
      Assert.That( updates[^1], Is.SameAs( result ) );
      Assert.That(
        updates.SkipLast( 1 ).Select( update => update.Status ), Is.All.EqualTo( ScanResultStatus.InProgress )
      );
    }
  }

  [Test]
  public async Task RespondingDevices_KeepMacsAndHostnamesAndCompleteAtHundredPercent() {
    var ip = IPAddress.Parse( "192.0.2.1" );
    var localIp = IPAddress.Parse( "192.0.2.2" );
    var remoteIp = IPAddress.Parse( "192.0.2.3" );
    var mac = new MacAddress( "02:00:00:00:00:01" );
    var localMac = new MacAddress( "10:10:10:10:10:10" );
    var arp = new TestArpTableProvider { Table = new ArpTable( new Dictionary<IPAddress, MacAddress> { [ip] = mac } ) };
    var hostname = new TaskCompletionSource<string?>( TaskCreationOptions.RunContinuationsAsynchronously );
    var state = new FpingScanState(
      new Dictionary<IPAddress, MacAddress> { [localIp] = localMac },
      address => address.Equals( ip ) ? hostname.Task : Task.FromResult<string?>( null )
    );

    state.Record( ip, arp.Cached );
    state.Record( localIp, arp.Cached );
    state.Record( remoteIp, arp.Cached );
    state.Record( ip, arp.Cached ); // duplicate replies are ignored
    arp.Table = ArpTable.Empty;
    var progress = FpingScanResultMapper.CreateProgress(
      new CidrBlock( "192.0.2.0/29" ), state.RefreshAndCapture( arp.Cached ), DateTime.UnixEpoch, new Percentage( 25 )
    );
    hostname.SetResult( "device.example" );
    await state.WaitForHostnamesAsync();
    var result = FpingScanResultMapper.Create(
      new CidrBlock( "192.0.2.0/29" ),
      [ip, localIp, remoteIp, IPAddress.Parse( "192.0.2.4" )],
      state.RefreshAndCapture( arp.Fresh ).Devices,
      new ToolResult( string.Empty, string.Empty, 1, false ),
      DateTime.UnixEpoch,
      DateTime.UtcNow
    );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( progress.Progress, Is.EqualTo( new Percentage( 25 ) ) );
      Assert.That( progress.DiscoveryAttempts, Has.Count.EqualTo( 3 ) );
      Assert.That( result.Progress, Is.EqualTo( Percentage.Hundred ) );
      Assert.That( result.DiscoveryAttempts, Has.Count.EqualTo( 4 ) );
      Assert.That( result.DiscoveredDevices, Has.Length.EqualTo( 3 ) );
      Assert.That( result.DiscoveredDevices[0].Addresses.OfType<MacAddress>(), Does.Contain( mac ) );
      Assert.That(
        result.DiscoveredDevices[0].Addresses.OfType<HostnameAddress>().Single().Value,
        Is.EqualTo( "device.example" )
      );
      Assert.That( result.DiscoveredDevices[1].Addresses.OfType<MacAddress>(), Does.Contain( localMac ) );
      Assert.That( result.DiscoveredDevices[2].Addresses.OfType<MacAddress>(), Is.Empty );
    }
  }

  [Test]
  public void ProgressCanBeCreatedWithoutRespondingDevices() {
    var state = new FpingScanState(
      new Dictionary<IPAddress, MacAddress>(),
      _ => Task.FromResult<string?>( null )
    );
    var progress = FpingScanResultMapper.CreateProgress(
      new CidrBlock( "192.0.2.0/30" ),
      state.RefreshAndCapture( ArpTable.Empty ),
      DateTime.UnixEpoch,
      new Percentage( 50 )
    );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( progress.Progress, Is.EqualTo( new Percentage( 50 ) ) );
      Assert.That( progress.DiscoveryAttempts, Is.Empty );
      Assert.That( progress.DiscoveredDevices, Is.Empty );
    }
  }

  [Test]
  public async Task Capture_DoesNotWaitForSynchronousHostnameLookup() {
    var ip = IPAddress.Parse( "192.0.2.1" );
    using var lookupStarted = new ManualResetEventSlim();
    using var releaseLookup = new ManualResetEventSlim();
    var state = new FpingScanState( new Dictionary<IPAddress, MacAddress>(), _ => {
      lookupStarted.Set();
      releaseLookup.Wait();
      return Task.FromResult<string?>( "device.example" );
    } );

    var record = Task.Run( () => state.Record( ip, ArpTable.Empty ) );
    try {
      Assert.That( lookupStarted.Wait( TimeSpan.FromSeconds( 5 ) ), Is.True );
      var snapshot = await Task.Run( () => state.RefreshAndCapture( ArpTable.Empty ) )
        .WaitAsync( TimeSpan.FromSeconds( 5 ) );
      Assert.That( snapshot.DiscoveryAttempts, Does.Contain( new IpV4Address( ip ) ) );
      Assert.That( snapshot.Devices.Single().Addresses.OfType<HostnameAddress>(), Is.Empty );
    }
    finally {
      releaseLookup.Set();
      await record;
    }

    await state.WaitForHostnamesAsync();
    Assert.That(
      state.RefreshAndCapture( ArpTable.Empty ).Devices.Single().Addresses.OfType<HostnameAddress>().Single().Value,
      Is.EqualTo( "device.example" )
    );
  }

  [Test]
  public async Task Record_ConcurrentDuplicatesResolveOnlyOnce() {
    var ip = IPAddress.Parse( "192.0.2.1" );
    var lookupCount = 0;
    var state = new FpingScanState( new Dictionary<IPAddress, MacAddress>(), _ => {
      Interlocked.Increment( ref lookupCount );
      return Task.FromResult<string?>( null );
    } );

    await Task.WhenAll( Enumerable.Range( 0, 20 ).Select( _ => Task.Run( () => state.Record( ip, ArpTable.Empty ) ) ) );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( lookupCount, Is.EqualTo( 1 ) );
      Assert.That( state.RefreshAndCapture( ArpTable.Empty ).Devices, Has.Length.EqualTo( 1 ) );
    }
  }

  [Test]
  public void Capture_ReturnsStableSnapshots() {
    var firstIp = IPAddress.Parse( "192.0.2.1" );
    var secondIp = IPAddress.Parse( "192.0.2.2" );
    var state = new FpingScanState( new Dictionary<IPAddress, MacAddress>(), _ => Task.FromResult<string?>( null ) );

    state.Record( firstIp, ArpTable.Empty );
    var first = state.RefreshAndCapture( ArpTable.Empty );
    state.Record( secondIp, ArpTable.Empty );
    var second = state.RefreshAndCapture( ArpTable.Empty );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( first.Devices, Has.Length.EqualTo( 1 ) );
      Assert.That( first.DiscoveryAttempts, Is.EquivalentTo( [new IpV4Address( firstIp )] ) );
      Assert.That( second.Devices, Has.Length.EqualTo( 2 ) );
      Assert.That(
        second.DiscoveryAttempts,
        Is.EquivalentTo( [new IpV4Address( firstIp ), new IpV4Address( secondIp )] )
      );
    }
  }

  [Test]
  public void Capture_ObservesMacAddedAfterResponseAndRetainsIt() {
    var ip = IPAddress.Parse( "192.0.2.1" );
    var mac = new MacAddress( "02:00:00:00:00:01" );
    var state = new FpingScanState( new Dictionary<IPAddress, MacAddress>(), _ => Task.FromResult<string?>( null ) );

    state.Record( ip, ArpTable.Empty );
    var first = state.RefreshAndCapture( ArpTable.Empty );
    var second = state.RefreshAndCapture( new ArpTable( new Dictionary<IPAddress, MacAddress> { [ip] = mac } ) );
    var third = state.RefreshAndCapture( ArpTable.Empty );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( first.Devices.Single().Addresses.OfType<MacAddress>(), Is.Empty );
      Assert.That( second.Devices.Single().Addresses.OfType<MacAddress>(), Does.Contain( mac ) );
      Assert.That( third.Devices.Single().Addresses.OfType<MacAddress>(), Does.Contain( mac ) );
    }
  }

  private sealed class TestArpTableProvider : IArpTableProvider {
    public ArpTable Table {
      get;
      set;
    } = ArpTable.Empty;

    public ArpTable Cached => Table;
    public ArpTable Fresh => Table;
  }
}