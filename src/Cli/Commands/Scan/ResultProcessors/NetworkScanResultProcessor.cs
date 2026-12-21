using Drift.Cli.Commands.Scan.Models;
using Drift.Domain;
using Drift.Domain.Device;
using Drift.Domain.Device.Declared;
using Drift.Domain.Device.Discovered;
using Drift.Domain.Scan;

namespace Drift.Cli.Commands.Scan.ResultProcessors;

internal static class NetworkScanResultProcessor {
  internal static List<ScanGroup> Process( NetworkScanResult scanResult, Network? network ) {
    var declaredDevices = GetEnabledDeclaredDevices( network );
    var groups = CreateScannedGroups( scanResult, declaredDevices );

    AddDeclaredSubnetGroups( groups, network );
    AddNotFoundGroup( groups, scanResult, declaredDevices );

    return groups;
  }

  private static List<DeclaredDevice> GetEnabledDeclaredDevices( Network? network ) {
    return network?.Devices.Where( device => device.IsEnabled() ).ToList() ?? [];
  }

  private static List<ScanGroup> CreateScannedGroups(
    NetworkScanResult scanResult,
    List<DeclaredDevice> declaredDevices
  ) {
    var groups = new List<ScanGroup>();
    foreach ( var subnet in scanResult.Subnets ) {
      groups.Add( new SubnetGroup {
        Cidr = subnet.CidrBlock,
        Devices = SubnetScanResultProcessor.ProcessFound( subnet, declaredDevices )
      } );
    }

    return groups;
  }

  private static void AddDeclaredSubnetGroups( List<ScanGroup> groups, Network? network ) {
    foreach ( var declaredSubnet in network?.Subnets ?? [] ) {
      AddDeclaredSubnetGroup( groups, declaredSubnet );
    }
  }

  private static void AddDeclaredSubnetGroup( List<ScanGroup> groups, DeclaredSubnet declaredSubnet ) {
    var cidr = new CidrBlock( declaredSubnet.Address );
    var matchingGroups = groups
      .OfType<SubnetGroup>()
      .Where( group => group.Cidr == cidr )
      .ToList();

    if ( matchingGroups.Count == 0 ) {
      groups.Add( new SubnetGroup { Cidr = cidr, Id = declaredSubnet.Id, Devices = [] } );
      return;
    }

    if ( string.IsNullOrWhiteSpace( declaredSubnet.Id ) ) {
      return;
    }

    foreach ( var group in matchingGroups.Where( group => string.IsNullOrWhiteSpace( group.Id ) ) ) {
      group.Id = declaredSubnet.Id;
    }
  }

  private static void AddNotFoundGroup(
    List<ScanGroup> groups,
    NetworkScanResult scanResult,
    List<DeclaredDevice> declaredDevices
  ) {
    var discoveredDevices = scanResult.Subnets.SelectMany( subnet => subnet.DiscoveredDevices ).ToList();
    var notFoundDevices = declaredDevices
      .Where( declaredDevice => !WasDiscovered( declaredDevice, discoveredDevices ) )
      .ToList();

    if ( notFoundDevices.Count == 0 ) {
      return;
    }

    var discoveryAttempts = scanResult.Subnets.SelectMany( subnet => subnet.DiscoveryAttempts ).ToHashSet();
    groups.Add( new NotFoundGroup {
      Devices = SubnetScanResultProcessor.ProcessNotFound( notFoundDevices, discoveryAttempts )
    } );
  }

  private static bool WasDiscovered( DeclaredDevice declaredDevice, List<DiscoveredDevice> discoveredDevices ) {
    var declaredDeviceId = ( (IAddressableDevice) declaredDevice ).GetDeviceId();
    return discoveredDevices.Any( discoveredDevice =>
      declaredDeviceId.Equals( ( (IAddressableDevice) discoveredDevice ).GetDeviceId() )
    );
  }
}
