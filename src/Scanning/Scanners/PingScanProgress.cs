using System.Collections.Immutable;
using System.Net;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;
using Drift.Domain.Scan;
using Drift.Scanning.Arp;

namespace Drift.Scanning.Scanners;

/// <summary>Collects completed ping probes and publishes consistent, ordered subnet snapshots.</summary>
internal sealed class PingScanProgress(
  CidrBlock cidr,
  int total,
  DateTime startedAt,
  IArpTableProvider arpTables,
  IReadOnlyDictionary<IPAddress, MacAddress> localMacs,
  Action<SubnetScanResult> publish,
  TimeProvider? timeProvider = null,
  TimeSpan? publishInterval = null
) {
  private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
  private readonly TimeSpan _publishInterval = publishInterval ?? TimeSpan.FromMilliseconds( 250 );
  private readonly Lock _lock = new();
  private readonly List<(IPAddress Ip, bool Success, string? Hostname)> _replies = [];
  private readonly ObservedMacAddresses _macAddresses = new(localMacs);
  private long? _lastPublishedAt;

  public void Record( IPAddress ip, bool success, string? hostname ) {
    lock ( _lock ) {
      _replies.Add( ( ip, success, hostname ) );
      if ( success ) {
        _macAddresses.Observe( ip, arpTables.Cached );
      }

      var now = _clock.GetTimestamp();
      if ( _lastPublishedAt is { } lastPublishedAt &&
           _clock.GetElapsedTime( lastPublishedAt, now ) < _publishInterval ) {
        return;
      }

      _lastPublishedAt = now;
      publish( CreateResult( ScanResultStatus.InProgress, arpTables.Cached, null, null ) );
    }
  }

  public SubnetScanResult Complete( ScanResultStatus status, string? errorMessage, DateTime endedAt ) {
    lock ( _lock ) {
      var result = CreateResult( status, arpTables.Fresh, errorMessage, endedAt );
      publish( result );
      return result;
    }
  }

  private SubnetScanResult CreateResult(
    ScanResultStatus status,
    ArpTable arpTable,
    string? errorMessage,
    DateTime? endedAt
  ) {
    var devices = ImmutableArray.CreateBuilder<DiscoveredDevice>();
    foreach ( var reply in _replies.Where( reply => reply.Success ) ) {
      _macAddresses.Observe( reply.Ip, arpTable );
      devices.Add( DiscoveredDeviceFactory.Create( reply.Ip, _macAddresses.Get( reply.Ip ), reply.Hostname ) );
    }

    var percentage = Math.Min( 99, Math.Ceiling( (double) _replies.Count / total * 100 ) );
    return new SubnetScanResult {
      Metadata = new Metadata { StartedAt = startedAt, EndedAt = endedAt },
      Status = status,
      ErrorMessage = errorMessage,
      CidrBlock = cidr,
      DiscoveredDevices = devices.ToImmutable(),
      DiscoveryAttempts = _replies.Select( reply => new IpV4Address( reply.Ip ) ).ToImmutableHashSet(),
      Progress = status is ScanResultStatus.InProgress or ScanResultStatus.Canceled
        ? new Percentage( (byte) percentage )
        : Percentage.Hundred
    };
  }
}