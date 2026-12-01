using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;

namespace Drift.Domain.Scan;

public class SubnetScanResult : ScanResultBase {
  public required CidrBlock CidrBlock {
    get;
    init;
  }

  // TODO full subtree should be immutable!
  public ImmutableArray<DiscoveredDevice> DiscoveredDevices {
    get;
    init;
  } = [];

  [JsonIgnore( Condition = JsonIgnoreCondition.WhenWritingNull )]
  public string? ErrorMessage {
    get;
    init;
  }

  public ImmutableHashSet<IpV4Address> DiscoveryAttempts {
    get;
    init;
  } = ImmutableHashSet<IpV4Address>.Empty;
}