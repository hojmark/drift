using System.Collections.Immutable;
using System.Net;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;
using Drift.Scanning.Arp;

namespace Drift.Scanning.Scanners;

/// <summary>Retains the responses and observed addresses for one fping scan.</summary>
internal sealed class FpingScanState(
  IReadOnlyDictionary<IPAddress, MacAddress> localMacs,
  Func<IPAddress, Task<string?>> resolveHostname
) {
  private readonly Lock _lock = new();
  private readonly Dictionary<IPAddress, Lazy<Task<string?>>> _responses = [];
  private readonly ObservedMacAddresses _macAddresses = new(localMacs);

  public void Record( IPAddress ip, ArpTable arpTable ) {
    Lazy<Task<string?>> hostname;
    lock ( _lock ) {
      if ( !_responses.TryGetValue( ip, out hostname! ) ) {
        hostname = new Lazy<Task<string?>>( () => resolveHostname( ip ) );
        _responses.Add( ip, hostname );
      }

      _macAddresses.Observe( ip, arpTable );
    }

    // Starting a lookup may run synchronous code; don't do that under the state lock.
    _ = hostname.Value;
  }

  public FpingScanSnapshot RefreshAndCapture( ArpTable arpTable ) {
    lock ( _lock ) {
      var devices = ImmutableArray.CreateBuilder<DiscoveredDevice>( _responses.Count );
      foreach ( var response in _responses ) {
        var hostname = response.Value;
        var name = hostname.IsValueCreated && hostname.Value.IsCompletedSuccessfully ? hostname.Value.Result : null;
        _macAddresses.Observe( response.Key, arpTable );
        devices.Add( DiscoveredDeviceFactory.Create( response.Key, _macAddresses.Get( response.Key ), name ) );
      }

      return new FpingScanSnapshot(
        devices.ToImmutable(),
        _responses.Keys.Select( ip => new IpV4Address( ip ) ).ToImmutableHashSet()
      );
    }
  }

  // Call after the process output has been fully consumed, so no more responses can be recorded.
  public async Task WaitForHostnamesAsync() {
    Lazy<Task<string?>>[] hostnames;
    lock ( _lock ) {
      hostnames = _responses.Values.ToArray();
    }

    await Task.WhenAll( hostnames.Select( hostname => hostname.Value ) );
  }
}

internal sealed record FpingScanSnapshot(
  ImmutableArray<DiscoveredDevice> Devices,
  ImmutableHashSet<IpV4Address> DiscoveryAttempts
);
