using System.Net;
using Drift.Domain.Device.Addresses;
using Drift.Scanning.Arp;
using Drift.Scanning.Scanners;

namespace Drift.Scanning.Tests;

internal sealed class ObservedMacAddressesTests {
  private static readonly IPAddress Ip = IPAddress.Parse( "192.0.2.1" );
  private static readonly MacAddress FirstMac = new("10:10:10:10:10:10");
  private static readonly MacAddress SecondMac = new("20:20:20:20:20:20");

  [Test]
  public void Observe_RetainsMacWhenArpEntryDisappearsAndUpdatesWhenItChanges() {
    var addresses = new ObservedMacAddresses( new Dictionary<IPAddress, MacAddress>() );

    Assert.That( addresses.Get( Ip ), Is.Null );
    addresses.Observe( Ip, TableWith( FirstMac ) );
    addresses.Observe( Ip, ArpTable.Empty );
    Assert.That( addresses.Get( Ip ), Is.EqualTo( FirstMac ) );

    addresses.Observe( Ip, TableWith( SecondMac ) );
    Assert.That( addresses.Get( Ip ), Is.EqualTo( SecondMac ) );
  }

  [Test]
  public void Observe_PrefersArpEntryAndFallsBackToLocalMac() {
    var addresses = new ObservedMacAddresses( new Dictionary<IPAddress, MacAddress> { [Ip] = FirstMac } );

    addresses.Observe( Ip, ArpTable.Empty );
    Assert.That( addresses.Get( Ip ), Is.EqualTo( FirstMac ) );

    addresses.Observe( Ip, TableWith( SecondMac ) );
    Assert.That( addresses.Get( Ip ), Is.EqualTo( SecondMac ) );

    addresses.Observe( Ip, ArpTable.Empty );
    Assert.That( addresses.Get( Ip ), Is.EqualTo( FirstMac ) );
  }

  private static ArpTable TableWith( MacAddress mac ) => new(new Dictionary<IPAddress, MacAddress> { [Ip] = mac });
}