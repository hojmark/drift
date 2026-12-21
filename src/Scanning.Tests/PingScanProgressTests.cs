using System.Net;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Scan;
using Drift.Scanning.Arp;
using Drift.Scanning.Scanners;

namespace Drift.Scanning.Tests;

internal sealed class PingScanProgressTests {
  [Test]
  public void Snapshots_TrackActualCompletedProbesAndRetainObservedMacs() {
    var ip = IPAddress.Parse( "192.168.0.1" );
    var laterIp = IPAddress.Parse( "192.168.0.2" );
    var mac = new MacAddress( "02:00:00:00:00:01" );
    var arp = new TestArpTableProvider();
    var updates = new List<SubnetScanResult>();
    var progress = new PingScanProgress(
      new CidrBlock( "192.168.0.0/29" ),
      6,
      DateTime.UtcNow,
      arp,
      new Dictionary<IPAddress, MacAddress>(),
      updates.Add,
      publishInterval: TimeSpan.Zero
    );

    // The second address finishes while the first is still pending.
    progress.Record( laterIp, false, null );
    arp.Table = new ArpTable( new Dictionary<IPAddress, MacAddress> { [ip] = mac } );
    progress.Record( ip, true, null );
    // A later cache refresh can omit an earlier ARP entry; it must not erase the scan's observation.
    arp.Table = ArpTable.Empty;
    progress.Record( IPAddress.Parse( "192.168.0.3" ), false, null );
    var final = progress.Complete( ScanResultStatus.Success, null, DateTime.UtcNow );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( updates[0].DiscoveryAttempts, Is.EquivalentTo( new[] { new IpV4Address( laterIp ) } ) );
      Assert.That( updates[0].DiscoveryAttempts, Does.Not.Contain( new IpV4Address( ip ) ) );
      Assert.That( updates[1].DiscoveredDevices.Single().Addresses.OfType<MacAddress>(), Does.Contain( mac ) );
      Assert.That( updates[2].DiscoveredDevices.Single().Addresses.OfType<MacAddress>(), Does.Contain( mac ) );
      Assert.That( final.DiscoveredDevices.Single().Addresses.OfType<MacAddress>(), Does.Contain( mac ) );
    }
  }

  [Test]
  public void Snapshots_ObserveMacAddedAfterProbeAndRetainIt() {
    var ip = IPAddress.Parse( "192.168.0.1" );
    var mac = new MacAddress( "02:00:00:00:00:01" );
    var arp = new TestArpTableProvider();
    var updates = new List<SubnetScanResult>();
    var progress = new PingScanProgress(
      new CidrBlock( "192.168.0.0/29" ),
      6,
      DateTime.UtcNow,
      arp,
      new Dictionary<IPAddress, MacAddress>(),
      updates.Add,
      publishInterval: TimeSpan.Zero
    );

    progress.Record( ip, true, null );
    arp.Table = new ArpTable( new Dictionary<IPAddress, MacAddress> { [ip] = mac } );
    progress.Record( IPAddress.Parse( "192.168.0.2" ), false, null );
    arp.Table = ArpTable.Empty;
    var final = progress.Complete( ScanResultStatus.Success, null, DateTime.UtcNow );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( updates[0].DiscoveredDevices.Single().Addresses.OfType<MacAddress>(), Is.Empty );
      Assert.That( updates[1].DiscoveredDevices.Single().Addresses.OfType<MacAddress>(), Does.Contain( mac ) );
      Assert.That( final.DiscoveredDevices.Single().Addresses.OfType<MacAddress>(), Does.Contain( mac ) );
    }
  }

  [Test]
  public async Task ConcurrentProbes_PublishSnapshotsInOrder() {
    var updates = new List<int>();
    var progress = new PingScanProgress(
      new CidrBlock( "192.168.0.0/24" ),
      40,
      DateTime.UtcNow,
      new TestArpTableProvider(),
      new Dictionary<IPAddress, MacAddress>(),
      result => updates.Add( result.DiscoveryAttempts.Count ),
      publishInterval: TimeSpan.Zero
    );

    await Task.WhenAll( Enumerable.Range( 1, 40 ).Select( number => Task.Run( () =>
      progress.Record( IPAddress.Parse( $"192.168.0.{number}" ), false, null )
    ) ) );

    Assert.That( updates, Is.EqualTo( Enumerable.Range( 1, 40 ) ) );
  }

  [Test]
  public void Snapshots_AreThrottledButRetainAllProbesAndPublishFinalResult() {
    var clock = new ManualTimeProvider();
    var updates = new List<SubnetScanResult>();
    var progress = new PingScanProgress(
      new CidrBlock( "192.168.0.0/29" ),
      6,
      DateTime.UtcNow,
      new TestArpTableProvider(),
      new Dictionary<IPAddress, MacAddress>(),
      updates.Add,
      clock
    );

    progress.Record( IPAddress.Parse( "192.168.0.1" ), false, null );
    progress.Record( IPAddress.Parse( "192.168.0.2" ), false, null );
    Assert.That( updates, Has.Count.EqualTo( 1 ) );

    clock.Advance( TimeSpan.FromMilliseconds( 250 ) );
    progress.Record( IPAddress.Parse( "192.168.0.3" ), false, null );
    progress.Record( IPAddress.Parse( "192.168.0.4" ), false, null );
    var final = progress.Complete( ScanResultStatus.Success, null, DateTime.UtcNow );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( updates, Has.Count.EqualTo( 3 ) );
      Assert.That( updates[1].DiscoveryAttempts, Has.Count.EqualTo( 3 ) );
      Assert.That( final.DiscoveryAttempts, Has.Count.EqualTo( 4 ) );
      Assert.That( updates[2], Is.SameAs( final ) );
    }
  }

  private sealed class ManualTimeProvider : TimeProvider {
    private long _timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _timestamp;
    public void Advance( TimeSpan duration ) => _timestamp += duration.Ticks;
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