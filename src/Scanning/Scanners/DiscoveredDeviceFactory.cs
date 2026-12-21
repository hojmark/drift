using System.Net;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;

namespace Drift.Scanning.Scanners;

internal static class DiscoveredDeviceFactory {
  public static DiscoveredDevice Create( IPAddress ip, MacAddress? mac, string? hostname ) {
    HostnameAddress? name = string.IsNullOrWhiteSpace( hostname ) ? null : new HostnameAddress( hostname );
    return new DiscoveredDevice { Addresses = new DeviceAddressSet( new IpV4Address( ip ), mac, name ).ToAddresses() };
  }
}