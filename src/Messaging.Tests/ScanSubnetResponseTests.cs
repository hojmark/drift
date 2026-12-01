using System.Collections.Immutable;
using System.Text.Json;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;
using Drift.Domain.Scan;
using Drift.Messaging.Protocol.Agent.Scan;

namespace Drift.Messaging.Tests;

internal sealed class ScanSubnetResponseTests {
  [Test]
  public void Json_RoundTripsImmutableSubnetCollections() {
    var ip = new IpV4Address( "192.0.2.1" );
    var response = new ScanSubnetResponse {
      Result = new SubnetScanResult {
        CidrBlock = new CidrBlock( "192.0.2.0/24" ),
        Metadata = new Metadata { StartedAt = DateTime.UnixEpoch },
        Status = ScanResultStatus.Success,
        DiscoveryAttempts = ImmutableHashSet.Create( ip ),
        DiscoveredDevices = [new DiscoveredDevice { Addresses = [ip] }]
      }
    };

    var json = JsonSerializer.Serialize( response, ScanSubnetResponse.JsonInfo );
    var restored = (ScanSubnetResponse) JsonSerializer.Deserialize( json, ScanSubnetResponse.JsonInfo )!;

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( json, Does.Contain( "\"discoveryAttempts\":[\"192.0.2.1\"]" ) );
      Assert.That( restored.Result.DiscoveryAttempts, Is.EquivalentTo( [ip] ) );
      Assert.That( restored.Result.DiscoveredDevices.Single().Addresses.Single().Value, Is.EqualTo( ip.Value ) );
    }
  }
}