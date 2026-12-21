using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Drift.Domain.Device.Addresses;

namespace Drift.Scanning.Scanners;

internal static class LocalMacAddresses {
  public static Dictionary<IPAddress, MacAddress> Get() {
    var map = new Dictionary<IPAddress, MacAddress>();
    foreach ( var iface in NetworkInterface.GetAllNetworkInterfaces() ) {
      var addressBytes = iface.GetPhysicalAddress().GetAddressBytes();
      if ( addressBytes.Length == 0 ) {
        continue;
      }

      var mac = new MacAddress( string.Join( "-", addressBytes.Select( b => b.ToString( "X2" ) ) ) );
      foreach ( var address in iface.GetIPProperties().UnicastAddresses.Select( unicast => unicast.Address ) ) {
        if ( address.AddressFamily == AddressFamily.InterNetwork ) {
          map[address] = mac;
        }
      }
    }

    return map;
  }
}
