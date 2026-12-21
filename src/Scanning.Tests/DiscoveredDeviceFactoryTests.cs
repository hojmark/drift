using System.Net;
using Drift.Domain.Device.Addresses;
using Drift.Scanning.Scanners;

namespace Drift.Scanning.Tests;

internal sealed class DiscoveredDeviceFactoryTests {
  [Test]
  public void Create_IncludesAvailableAddresses() {
    var ip = IPAddress.Parse( "192.0.2.1" );
    var mac = new MacAddress( "10:10:10:10:10:10" );

    var device = DiscoveredDeviceFactory.Create( ip, mac, "device.example" );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( device.Addresses.OfType<IpV4Address>(), Is.EquivalentTo( [new IpV4Address( ip )] ) );
      Assert.That( device.Addresses.OfType<MacAddress>(), Is.EquivalentTo( [mac] ) );
      Assert.That( device.Addresses.OfType<HostnameAddress>().Single().Value, Is.EqualTo( "device.example" ) );
    }
  }

  [TestCase( null )]
  [TestCase( "  " )]
  public void Create_OmitsUnavailableOptionalAddresses( string? hostname ) {
    var device = DiscoveredDeviceFactory.Create( IPAddress.Parse( "192.0.2.1" ), null, hostname );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( device.Addresses.OfType<IpV4Address>().Count(), Is.EqualTo( 1 ) );
      Assert.That( device.Addresses.OfType<MacAddress>(), Is.Empty );
      Assert.That( device.Addresses.OfType<HostnameAddress>(), Is.Empty );
    }
  }
}