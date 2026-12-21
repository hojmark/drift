using System.Net;
using Drift.Domain.Device.Addresses;
using Drift.Scanning.Arp;

namespace Drift.Scanning.Scanners;

/// <summary>Retains MAC addresses observed during one scan, even if they leave the ARP cache.</summary>
/// <remarks>Not thread-safe; callers must synchronize access with their scan state.</remarks>
internal sealed class ObservedMacAddresses( IReadOnlyDictionary<IPAddress, MacAddress> localMacs ) {
  private readonly Dictionary<IPAddress, MacAddress> _observedMacs = [];

  public void Observe( IPAddress ip, ArpTable arpTable ) {
    if ( arpTable.TryGetValue( ip, out var mac ) || localMacs.TryGetValue( ip, out mac ) ) {
      _observedMacs[ip] = mac;
    }
  }

  public MacAddress? Get( IPAddress ip ) =>
    _observedMacs.TryGetValue( ip, out var mac ) ? mac : null;
}